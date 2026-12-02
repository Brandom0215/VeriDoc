using Microsoft.AspNetCore.Http;
using Veridoc.API.DTOs;

namespace Veridoc.API.Forensics;

/// <summary>
/// Contrato del motor de análisis forense en memoria (RAM) para archivos PDF e imágenes (Fase 2 v2.0).
/// </summary>
public interface IFileForensicsService
{
    /// <summary>
    /// Tamaño máximo permitido por archivo adjunto (<c>10 MB</c>).
    /// </summary>
    public const long MaxFileSizeBytes = 10_485_760;

    /// <summary>
    /// Analiza uno o dos archivos adjuntos (anverso y reverso opcional) completamente en memoria RAM,
    /// verificando Magic Bytes, <c>SHA-256</c>, metadatos EXIF/XMP/PDF y similitud perceptual (<c>pHash</c>).
    /// </summary>
    /// <param name="documentType">Tipo documental normalizado.</param>
    /// <param name="primaryFile">Archivo principal o anverso.</param>
    /// <param name="backFile">Archivo opcional de reverso (para cédula de identidad).</param>
    /// <param name="cancellationToken">Token de cancelación.</param>
    /// <returns>Resultado estructurado del análisis forense o rechazo de protocolo (<c>400</c>/<c>413</c>/<c>415</c>).</returns>
    Task<FileForensicsAnalysisResult> AnalyzeFilesAsync(
        string documentType,
        IFormFile primaryFile,
        IFormFile? backFile,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Resultado completo del análisis forense en RAM antes de ejecutar o consolidar las reglas de negocio.
/// </summary>
public sealed class FileForensicsAnalysisResult
{
    /// <summary>
    /// Código de estado HTTP si el archivo debe rechazarse a nivel de protocolo (<c>400</c>, <c>413</c>, <c>415</c>).
    /// Es <c>null</c> cuando los archivos son estructuralmente válidos para continuar.
    /// </summary>
    public int? RejectionStatusCode { get; init; }

    /// <summary>
    /// Código estandarizado de error de protocolo cuando <see cref="RejectionStatusCode"/> tiene valor.
    /// </summary>
    public string? RejectionErrorCode { get; init; }

    /// <summary>
    /// Mensaje descriptivo seguro para el cliente cuando el archivo fue rechazado en recepción.
    /// </summary>
    public string? RejectionMessage { get; init; }

    /// <summary>
    /// Diagnóstico forense técnico para incluir en la respuesta de la API.
    /// </summary>
    public ForensicsReportDto Report { get; init; } = new();

    /// <summary>
    /// Errores duros detectados en la capa forense (por ejemplo, duplicado exacto SHA-256 o duplicado visual pHash).
    /// </summary>
    public List<ValidationErrorDto> Errors { get; init; } = new();

    /// <summary>
    /// Alertas forenses de software de edición o anomalías de metadatos que elevan el riesgo.
    /// </summary>
    public List<ValidationWarningDto> Warnings { get; init; } = new();

    /// <summary>
    /// Puntaje de riesgo calculado (<c>0</c> a <c>100</c>).
    /// </summary>
    public int RiskScore { get; init; }

    /// <summary>
    /// Nivel cualitativo de riesgo (<c>Low</c>, <c>Medium</c>, <c>High</c>).
    /// </summary>
    public string RiskLevel { get; init; } = "Low";

    /// <summary>
    /// Huellas candidatas (<c>FILE_SHA256</c>, <c>IMAGE_PHASH</c>) listas para persistir si la validación global resulta válida.
    /// </summary>
    public List<PendingFileFingerprint> PendingFingerprints { get; init; } = new();

    /// <summary>
    /// Indica si algún archivo fue bloqueado por seguridad (malware o contenido activo en PDF).
    /// </summary>
    public bool HasSecurityBlock { get; init; }

    /// <summary>
    /// Buffer en RAM del archivo principal validado para reutilizar en extracción QR/MRZ sin releer el stream.
    /// </summary>
    public ValidatedFileBuffer? PrimaryBuffer { get; init; }

    /// <summary>
    /// Buffer en RAM del archivo de reverso validado (opcional en cédula).
    /// </summary>
    public ValidatedFileBuffer? BackBuffer { get; init; }
}

/// <summary>
/// Bytes en memoria de un archivo que ya superó Magic Bytes, malware, dimensiones y análisis de PDF activo.
/// </summary>
/// <param name="Bytes">Contenido binario en RAM (descartable al finalizar la solicitud).</param>
/// <param name="MimeType">Tipo MIME real detectado por firma binaria.</param>
/// <param name="FieldName">Nombre del campo de origen (<c>file</c> o <c>backFile</c>).</param>
public sealed record ValidatedFileBuffer(
    byte[] Bytes,
    string MimeType,
    string FieldName);

/// <summary>
/// Huella criptográfica o perceptual generada durante el análisis de archivos en RAM.
/// </summary>
/// <param name="TipoHuella">Tipo de huella (<c>FILE_SHA256</c> o <c>IMAGE_PHASH</c>).</param>
/// <param name="ValorHash">Hash hexadecimal irreversible.</param>
/// <param name="ValorPHashBits">Valor de 64 bits para distancia de Hamming en <c>IMAGE_PHASH</c>.</param>
public sealed record PendingFileFingerprint(
    string TipoHuella,
    string ValorHash,
    long? ValorPHashBits);
