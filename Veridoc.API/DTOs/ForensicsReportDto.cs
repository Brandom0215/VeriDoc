using System.Text.Json.Serialization;

namespace Veridoc.API.DTOs;

/// <summary>
/// Resumen técnico del análisis forense ejecutado 100 % en memoria sobre el archivo adjunto (PDF o imagen).
/// </summary>
public class ForensicsReportDto
{
    /// <summary>
    /// Hash criptográfico <c>SHA-256</c> hexadecimal (64 caracteres) del archivo principal/anverso.
    /// </summary>
    public string FileSha256 { get; set; } = string.Empty;

    /// <summary>
    /// Hash criptográfico <c>SHA-256</c> hexadecimal del archivo de reverso (cuando se adjunta doble cara en cédula).
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? BackFileSha256 { get; set; }

    /// <summary>
    /// Hash perceptual (<c>pHash</c>) de 64 bits en formato hexadecimal (16 caracteres) cuando el archivo es una imagen.
    /// </summary>
    public string? PerceptualHash { get; set; }

    /// <summary>
    /// Tipo MIME real determinado por inspección binaria de Magic Bytes (<c>application/pdf</c>, <c>image/jpeg</c>, <c>image/png</c>).
    /// </summary>
    public string? DetectedMimeType { get; set; }

    /// <summary>
    /// Tamaño total en bytes del archivo principal analizado en RAM.
    /// </summary>
    public long? FileSizeBytes { get; set; }

    /// <summary>
    /// Software creador/editor detectado en metadatos EXIF, XMP o diccionario PDF (por ejemplo, <c>Adobe Photoshop</c> o <c>iLovePDF</c>).
    /// </summary>
    public string? DetectedSoftware { get; set; }

    /// <summary>
    /// Indica si se decodificó un código QR en el archivo (habilitado en Fase 3).
    /// </summary>
    public bool QrDecoded { get; set; }

    /// <summary>
    /// Indica si se decodificó una zona MRZ TD1 en el reverso (habilitado en Fase 3).
    /// </summary>
    public bool MrzDecoded { get; set; }

    /// <summary>
    /// Resultado del cruce entre los datos declarados y el código QR/MRZ (<c>null</c> si no aplica o aún no decodificado).
    /// </summary>
    public bool? CrossCheckMatched { get; set; }

    /// <summary>
    /// Estado del escaneo de malware en RAM (<c>Clean</c>, <c>Malicious</c>, <c>Skipped</c>), si se ejecutó.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? MalwareScanStatus { get; set; }

    /// <summary>
    /// Proveedor utilizado para el escaneo de malware (por ejemplo, <c>EicarDemo (Simulated)</c> o <c>ClamAV</c>).
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? MalwareScanProvider { get; set; }

    /// <summary>
    /// Indica si los datos estructurados del documento se extrajeron automáticamente desde el archivo adjunto.
    /// </summary>
    public bool AutoExtracted { get; set; }

    /// <summary>
    /// Fuente empleada para la extracción automática (por ejemplo, <c>LocalPdfTextExtractor</c> o proveedor OCR).
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ExtractionSource { get; set; }
}
