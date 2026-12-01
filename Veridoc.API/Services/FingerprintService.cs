using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Veridoc.API.Services;

/// <summary>
/// Implementación criptográfica de <see cref="IFingerprintService"/> usando <see cref="HMACSHA256"/>
/// con clave secreta de servidor (<c>Security:FingerprintHmacKey</c>) para prevenir ataques de diccionario
/// o tablas arcoíris sobre cédulas y RUCs panameños (ADR-009 / Ley 81 de 2019).
/// </summary>
public class FingerprintService : IFingerprintService
{
    /// <summary>
    /// Clave de respaldo empleada únicamente cuando no existe configuración explícita (p. ej. pruebas unitarias locales).
    /// En entornos reales debe definirse <c>Security:FingerprintHmacKey</c> vía variables de entorno o secretos locales.
    /// </summary>
    private const string FallbackDevHmacKey = "veridoc-local-dev-hmac-key-2026-change-in-production";

    private readonly byte[] _hmacKeyBytes;

    /// <summary>
    /// Inicializa una nueva instancia de <see cref="FingerprintService"/>.
    /// </summary>
    /// <param name="configuration">Configuración de la aplicación donde reside <c>Security:FingerprintHmacKey</c>.</param>
    public FingerprintService(IConfiguration? configuration = null)
    {
        string? configuredKey = configuration?["Security:FingerprintHmacKey"];
        string effectiveKey = string.IsNullOrWhiteSpace(configuredKey)
            ? FallbackDevHmacKey
            : configuredKey.Trim();

        _hmacKeyBytes = Encoding.UTF8.GetBytes(effectiveKey);
    }

    /// <inheritdoc />
    public string ComputeIdentityHmac(string normalizedCedula)
    {
        string payload = $"cedula_identidad|{normalizedCedula.Trim().ToUpperInvariant()}";
        return ComputeHmacHex(payload);
    }

    /// <inheritdoc />
    public string ComputeInvoiceCompositeHmac(
        string normalizedBaseRuc,
        string numeroFactura,
        string fechaEmisionIso,
        decimal total)
    {
        string rucPart = normalizedBaseRuc.Trim().ToUpperInvariant();
        string invoicePart = numeroFactura.Trim().ToUpperInvariant();
        string datePart = fechaEmisionIso.Trim();
        string totalPart = Math.Round(total, 2, MidpointRounding.AwayFromZero)
            .ToString("F2", CultureInfo.InvariantCulture);

        string payload = $"factura_comercial|{rucPart}|{invoicePart}|{datePart}|{totalPart}";
        return ComputeHmacHex(payload);
    }

    /// <inheritdoc />
    public string ComputeSha256Hex(ReadOnlySpan<byte> data)
    {
        byte[] hash = SHA256.HashData(data);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private string ComputeHmacHex(string canonicalPayload)
    {
        byte[] payloadBytes = Encoding.UTF8.GetBytes(canonicalPayload);
        byte[] hashBytes = HMACSHA256.HashData(_hmacKeyBytes, payloadBytes);
        return Convert.ToHexString(hashBytes).ToLowerInvariant();
    }
}
