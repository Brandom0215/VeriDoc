using System.Text.RegularExpressions;

namespace Veridoc.API.Validators;

/// <summary>
/// Validador de estructura oficial del CUFE (Código Único de Factura Electrónica)
/// y de la URL del código QR del Sistema de Facturación Electrónica de Panamá (SFEP / DGI).
/// </summary>
public static partial class PanamaCufeValidator
{
    /// <summary>
    /// Host oficial del portal de consultas de Factura Electrónica de la DGI de Panamá.
    /// </summary>
    public const string OfficialDgiHost = "dgi-fep.mef.gob.pa";

    /// <summary>
    /// Patrón oficial de un CUFE panameño: prefijo <c>FE</c> + tipo de documento (2 dígitos)
    /// + 62 caracteres alfanuméricos en mayúscula (longitud total exacta: 66 caracteres).
    /// </summary>
    [GeneratedRegex(@"^FE\d{2}[0-9A-Z]{62}$", RegexOptions.CultureInvariant)]
    private static partial Regex CufeFormatRegex();

    /// <summary>
    /// Comprueba si la cadena cumple la estructura oficial de 66 caracteres de un CUFE de la DGI.
    /// </summary>
    public static bool IsValidCufe(string? rawCufe)
    {
        if (string.IsNullOrWhiteSpace(rawCufe))
        {
            return false;
        }

        string normalized = rawCufe.Trim().ToUpperInvariant();
        return normalized.Length == 66 && CufeFormatRegex().IsMatch(normalized);
    }

    /// <summary>
    /// Comprueba si una URL de código QR apunta de forma segura (HTTPS) al dominio oficial de la DGI de Panamá.
    /// Previene redirecciones maliciosas o códigos QR falsificados (phishing).
    /// </summary>
    /// <param name="rawQrUrl">URL decodificada del código QR o enviada en el campo <c>qrUrl</c>.</param>
    /// <param name="extractedChFe">Valor del parámetro <c>chFE</c> (CUFE) si está presente en la query string.</param>
    /// <returns><c>true</c> si la URL es HTTPS y pertenece estrictamente a <c>dgi-fep.mef.gob.pa</c>.</returns>
    public static bool IsValidOfficialDgiQrUrl(string? rawQrUrl, out string? extractedChFe)
    {
        extractedChFe = null;

        if (string.IsNullOrWhiteSpace(rawQrUrl))
        {
            return false;
        }

        if (!Uri.TryCreate(rawQrUrl.Trim(), UriKind.Absolute, out Uri? uri))
        {
            return false;
        }

        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!string.Equals(uri.Host, OfficialDgiHost, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        extractedChFe = ExtractQueryParam(uri.Query, "chFE");
        return true;
    }

    private static string? ExtractQueryParam(string query, string key)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return null;
        }

        string trimmed = query.TrimStart('?');
        foreach (string pair in trimmed.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            int idx = pair.IndexOf('=');
            if (idx <= 0)
            {
                continue;
            }

            string paramName = Uri.UnescapeDataString(pair[..idx]);
            if (string.Equals(paramName, key, StringComparison.OrdinalIgnoreCase))
            {
                return Uri.UnescapeDataString(pair[(idx + 1)..]).Trim();
            }
        }

        return null;
    }
}
