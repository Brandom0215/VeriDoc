using System.Text.Json;
using Veridoc.API.Forensics;

namespace Veridoc.API.Extraction;

/// <summary>
/// Servicio encargado de decodificar códigos QR y zonas MRZ TD1 completamente en memoria RAM
/// reutilizando los archivos ya validados por la capa forense.
/// </summary>
public interface IQrAndMrzExtractorService
{
    /// <summary>
    /// Extrae datos de QR (Factura SFEP / reverso de Cédula) y/o zona MRZ TD1 desde los buffers en RAM
    /// o desde un campo <c>mrz</c> opcional en el JSON declarado.
    /// </summary>
    Task<DocumentExtractionResult> ExtractAsync(
        string documentType,
        ValidatedFileBuffer? primaryBuffer,
        ValidatedFileBuffer? backBuffer,
        JsonElement? declaredDocument,
        CancellationToken cancellationToken = default);
}
