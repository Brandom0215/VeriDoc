using System.Text.Json;
using Veridoc.API.Forensics;

namespace Veridoc.API.Extraction;

/// <summary>
/// Extractor local de texto seleccionable para facturas electrónicas PDF nativas (CAFE / SFEP)
/// ejecutado 100 % en memoria RAM mediante <c>PdfPig</c>.
/// </summary>
public interface ILocalPdfTextExtractor
{
    /// <summary>
    /// Extrae los campos estructurados de una factura comercial desde un PDF nativo validado.
    /// </summary>
    PdfTextExtractionResult ExtractInvoiceFields(ValidatedFileBuffer pdfBuffer);
}

/// <summary>
/// Resultado de la extracción local de campos desde un PDF nativo.
/// </summary>
public sealed class PdfTextExtractionResult
{
    /// <summary>Indica si el PDF contenía texto seleccionable legible.</summary>
    public bool HasSelectableText { get; init; }

    /// <summary>Indica si se logró extraer al menos un conjunto útil de campos de factura.</summary>
    public bool Success { get; init; }

    /// <summary>Diccionario con los campos extraídos para autocompletado en respuesta HTTP.</summary>
    public Dictionary<string, object?> Fields { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Objeto JSON construido a partir de los campos extraídos para el motor de reglas.</summary>
    public JsonElement? DocumentElement { get; init; }
}
