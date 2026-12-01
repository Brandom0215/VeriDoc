namespace Veridoc.API.Models;

/// <summary>
/// Entidad de persistencia que registra el diagnóstico forense técnico de un archivo procesado en RAM
/// sin almacenar el binario ni datos personales (Ley 81 de 2019).
/// </summary>
public class ReporteForense
{
    /// <summary>
    /// Clave primaria autoincremental del reporte forense.
    /// </summary>
    public int Id { get; set; }

    /// <summary>
    /// Clave foránea única hacia la ejecución de <see cref="Validacion"/> correspondiente.
    /// </summary>
    public int ValidacionId { get; set; }

    /// <summary>
    /// Tipo MIME real verificado por Magic Bytes (<c>application/pdf</c>, <c>image/jpeg</c>, <c>image/png</c>).
    /// </summary>
    public string TipoMimeReal { get; set; } = string.Empty;

    /// <summary>
    /// Tamaño del archivo analizado en memoria, expresado en bytes.
    /// </summary>
    public long TamanoBytes { get; set; }

    /// <summary>
    /// Nombre del software de edición o procesamiento extraído de metadatos EXIF/XMP/PDF, si se detectó alguno.
    /// </summary>
    public string? SoftwareDetectado { get; set; }

    /// <summary>
    /// Indica si se logró decodificar un código QR en el documento.
    /// </summary>
    public bool QrDecodificado { get; set; }

    /// <summary>
    /// Indica si se logró decodificar una zona MRZ TD1 en el reverso del documento.
    /// </summary>
    public bool MrzDecodificado { get; set; }

    /// <summary>
    /// Resultado del cruce automático entre los datos declarados y los códigos QR/MRZ (<c>null</c> cuando no aplica).
    /// </summary>
    public bool? CruceCoincidente { get; set; }

    /// <summary>
    /// Propiedad de navegación hacia el registro padre de validación.
    /// </summary>
    public Validacion? Validacion { get; set; }
}
