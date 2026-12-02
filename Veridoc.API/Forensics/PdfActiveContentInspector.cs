using UglyToad.PdfPig;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Tokens;

namespace Veridoc.API.Forensics;

/// <summary>
/// Inspector estático en memoria para detectar contenido activo o acciones ejecutables embebidas
/// en la estructura de objetos de un PDF (<c>/JavaScript</c>, <c>/JS</c>, <c>/Launch</c>,
/// <c>/OpenAction</c>, <c>/AA</c>, <c>/EmbeddedFile</c>, <c>/RichMedia</c>), sin generar falsos
/// positivos sobre texto visible normal del documento.
/// </summary>
public static class PdfActiveContentInspector
{
    private const int MaxVisitedNodes = 5_000;

    private static readonly HashSet<string> DangerousDictionaryKeys = new(StringComparer.Ordinal)
    {
        "JavaScript",
        "JS",
        "Launch",
        "OpenAction",
        "AA",
        "EmbeddedFile",
        "EmbeddedFiles",
        "RichMedia"
    };

    private static readonly HashSet<string> DangerousActionValues = new(StringComparer.Ordinal)
    {
        "JavaScript",
        "Launch",
        "EmbeddedFile",
        "RichMedia"
    };

    private static readonly HashSet<string> ActionTypeKeys = new(StringComparer.Ordinal)
    {
        "S",
        "Subtype",
        "Type"
    };

    /// <summary>
    /// Recorre de forma acotada el catálogo y páginas de un <see cref="PdfDocument"/> abierto en memoria
    /// para identificar indicadores estructurales de contenido activo riesgoso.
    /// </summary>
    /// <param name="document">Documento PDF abierto con PdfPig.</param>
    /// <returns>Lista ordenada de etiquetas de riesgo detectadas (vacía si el PDF es estructuralmente pasivo).</returns>
    public static IReadOnlyList<string> Inspect(PdfDocument document)
    {
        var detected = new SortedSet<string>(StringComparer.Ordinal);
        var visitedRefs = new HashSet<IndirectReference>();
        var queue = new Queue<IToken>();
        int visitedCount = 0;

        if (document.Structure.Catalog?.CatalogDictionary is { } catalogDict)
        {
            queue.Enqueue(catalogDict);
        }

        while (queue.Count > 0 && visitedCount < MaxVisitedNodes)
        {
            IToken token = queue.Dequeue();
            visitedCount++;

            switch (token)
            {
                case IndirectReferenceToken refToken:
                    if (visitedRefs.Add(refToken.Data))
                    {
                        ObjectToken? resolved = document.Structure.GetObject(refToken.Data);
                        if (resolved?.Data is not null)
                        {
                            queue.Enqueue(resolved.Data);
                        }
                    }
                    break;

                case DictionaryToken dict:
                    foreach (KeyValuePair<string, IToken> entry in dict.Data)
                    {
                        string keyName = entry.Key;

                        if (DangerousDictionaryKeys.Contains(keyName))
                        {
                            detected.Add($"/{keyName}");
                        }

                        if (ActionTypeKeys.Contains(keyName) &&
                            entry.Value is NameToken nameValue &&
                            DangerousActionValues.Contains(nameValue.Data))
                        {
                            detected.Add($"/{nameValue.Data}");
                        }

                        queue.Enqueue(entry.Value);
                    }
                    break;

                case ArrayToken array:
                    foreach (IToken item in array.Data)
                    {
                        queue.Enqueue(item);
                    }
                    break;

                case StreamToken streamToken when streamToken.StreamDictionary is not null:
                    queue.Enqueue(streamToken.StreamDictionary);
                    break;
            }
        }

        return detected.ToList();
    }
}
