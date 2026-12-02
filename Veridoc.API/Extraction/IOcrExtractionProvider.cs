using System.Text.Json;
using Veridoc.API.Forensics;

namespace Veridoc.API.Extraction;

/// <summary>
/// Puerto desacoplado para conectar un proveedor de OCR en la nube
/// (por ejemplo, Azure Document Intelligence o AWS Textract) en documentos escaneados sin texto seleccionable.
/// </summary>
public interface IOcrExtractionProvider
{
    /// <summary>Indica si existe un proveedor OCR externo configurado y habilitado.</summary>
    bool IsConfigured { get; }

    /// <summary>Nombre descriptivo del proveedor activo.</summary>
    string ProviderName { get; }

    /// <summary>
    /// Extrae campos estructurados desde un archivo en memoria RAM previamente validado.
    /// </summary>
    Task<OcrExtractionResult> ExtractFieldsAsync(
        string documentType,
        ValidatedFileBuffer fileBuffer,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Resultado normalizado de extracción desde un proveedor OCR externo.
/// </summary>
public sealed class OcrExtractionResult
{
    /// <summary>Indica si el proveedor logró extraer campos útiles.</summary>
    public bool Success { get; init; }

    /// <summary>Nombre del proveedor que ejecutó la extracción.</summary>
    public string ProviderName { get; init; } = "None";

    /// <summary>Campos extraídos listos para autocompletar en la respuesta HTTP (no persistir en BD).</summary>
    public Dictionary<string, object?> Fields { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Objeto JSON equivalente listo para entrar al motor de reglas.</summary>
    public JsonElement? DocumentElement { get; init; }

    /// <summary>Mensaje informativo opcional cuando la extracción no se realizó.</summary>
    public string? Message { get; init; }

    /// <summary>Crea un resultado de proveedor no configurado.</summary>
    public static OcrExtractionResult NotConfigured(string providerName = "None") =>
        new()
        {
            Success = false,
            ProviderName = providerName,
            Message = "No hay un proveedor OCR externo configurado."
        };
}

/// <summary>
/// Implementación segura por defecto cuando no hay OCR Cloud configurado (cero llamadas externas).
/// </summary>
public sealed class NullOcrExtractionProvider : IOcrExtractionProvider
{
    /// <inheritdoc />
    public bool IsConfigured => false;

    /// <inheritdoc />
    public string ProviderName => "None";

    /// <inheritdoc />
    public Task<OcrExtractionResult> ExtractFieldsAsync(
        string documentType,
        ValidatedFileBuffer fileBuffer,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(OcrExtractionResult.NotConfigured(ProviderName));
}
