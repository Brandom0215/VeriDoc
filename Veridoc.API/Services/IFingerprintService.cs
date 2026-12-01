namespace Veridoc.API.Services;

/// <summary>
/// Contrato del servicio encargado de generar huellas criptográficas irreversibles (<c>HMAC-SHA256</c> y <c>SHA-256</c>)
/// para control de duplicidad documental sin almacenar datos personales en texto plano (Ley 81 de 2019).
/// </summary>
public interface IFingerprintService
{
    /// <summary>
    /// Calcula una huella <c>HMAC-SHA256</c> hexadecimal de 64 caracteres para una cédula panameña ya normalizada.
    /// </summary>
    string ComputeIdentityHmac(string normalizedCedula);

    /// <summary>
    /// Calcula una huella <c>HMAC-SHA256</c> hexadecimal de 64 caracteres para la llave compuesta de una factura comercial
    /// (<c>rucNormalizado|numeroFactura|fechaEmision|total</c>).
    /// </summary>
    string ComputeInvoiceCompositeHmac(
        string normalizedBaseRuc,
        string numeroFactura,
        string fechaEmisionIso,
        decimal total);

    /// <summary>
    /// Calcula el hash <c>SHA-256</c> hexadecimal de 64 caracteres de un bloque binario (preparado para Fase 2).
    /// </summary>
    string ComputeSha256Hex(ReadOnlySpan<byte> data);
}
