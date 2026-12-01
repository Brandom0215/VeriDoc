namespace Veridoc.API.Models;

/// <summary>
/// Entidad de persistencia que almacena huellas criptográficas y perceptuales irreversibles
/// (<c>IDENTITY_HMAC</c>, <c>INVOICE_COMPOSITE_HMAC</c>, <c>FILE_SHA256</c>, <c>IMAGE_PHASH</c>)
/// para detección de duplicados respetando estrictamente la minimización de datos (Ley 81 de 2019).
/// </summary>
public class HuellaDocumental
{
    /// <summary>
    /// Clave primaria autoincremental de la huella documental.
    /// </summary>
    public int Id { get; set; }

    /// <summary>
    /// Clave foránea que referencia a la ejecución de <see cref="Validacion"/> que originó la huella.
    /// </summary>
    public int ValidacionId { get; set; }

    /// <summary>
    /// Código técnico del tipo documental (<c>cedula_identidad</c> o <c>factura_comercial</c>).
    /// </summary>
    public string CodigoTipoDocumento { get; set; } = string.Empty;

    /// <summary>
    /// Clasificación de la huella (<c>IDENTITY_HMAC</c>, <c>INVOICE_COMPOSITE_HMAC</c>, <c>FILE_SHA256</c>, <c>IMAGE_PHASH</c>).
    /// </summary>
    public string TipoHuella { get; set; } = string.Empty;

    /// <summary>
    /// Valor hash hexadecimal irreversible (64 caracteres para SHA-256/HMAC-SHA256 o 16 caracteres para pHash).
    /// </summary>
    public string ValorHash { get; set; } = string.Empty;

    /// <summary>
    /// Representación entera de 64 bits opcional para cálculo rápido de distancia de Hamming en huellas <c>IMAGE_PHASH</c>.
    /// </summary>
    public long? ValorPHashBits { get; set; }

    /// <summary>
    /// Fecha y hora UTC exacta en que se registró la huella.
    /// </summary>
    public DateTime FechaRegistroUtc { get; set; } = DateTime.UtcNow;

    /// <summary>
    /// Propiedad de navegación hacia el registro padre de validación.
    /// </summary>
    public Validacion? Validacion { get; set; }
}
