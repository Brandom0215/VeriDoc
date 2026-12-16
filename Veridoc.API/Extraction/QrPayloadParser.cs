using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Veridoc.API.Validators;

namespace Veridoc.API.Extraction;

/// <summary>
/// Parsers deterministas para payloads de códigos QR de Factura SFEP (DGI Panamá)
/// y reverso de Cédula de Identidad panameña.
/// </summary>
public static partial class QrPayloadParser
{
    private const int MaxPayloadLength = 4096;

    [GeneratedRegex(@"^(?:(?:[1-9]|1[0-3])(?:-(?:AV|PI))?-\d{1,5}-\d{1,6}|(?:PE|E|N)-\d{1,5}-\d{1,6})$", RegexOptions.CultureInvariant)]
    private static partial Regex CedulaPanamenaRegex();

    [GeneratedRegex(@"^\d{8}$", RegexOptions.CultureInvariant)]
    private static partial Regex EightDigitsRegex();

    [GeneratedRegex(@"^\d{10}$", RegexOptions.CultureInvariant)]
    private static partial Regex TenDigitsRegex();

    /// <summary>
    /// Parsea un payload QR de factura electrónica (URL DGI SFEP + CUFE <c>chFE</c>).
    /// Nunca realiza llamadas HTTP externas (anti-SSRF).
    /// </summary>
    public static bool TryParseInvoiceQr(string? rawPayload, out InvoiceQrData? data)
    {
        data = null;

        if (string.IsNullOrWhiteSpace(rawPayload))
        {
            return false;
        }

        string trimmed = rawPayload.Trim();
        if (trimmed.Length > MaxPayloadLength)
        {
            return false;
        }

        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out Uri? uri) ||
            (!string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) &&
             !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        bool isOfficialDomain = PanamaCufeValidator.IsValidOfficialDgiQrUrl(trimmed, out string? chFe);
        Dictionary<string, string> queryParams = ParseQueryParams(uri.Query);

        string? validCufe = !string.IsNullOrWhiteSpace(chFe) && PanamaCufeValidator.IsValidCufe(chFe)
            ? chFe.Trim().ToUpperInvariant()
            : null;

        string? rucCompact = null;
        string? dv = null;
        DateOnly? issueDate = null;
        string? invoiceDigits = null;

        // Extraer segmentos posicionales oficiales del CUFE SFEP (66 chars)
        if (validCufe is not null)
        {
            ExtractFieldsFromCufe(validCufe, out rucCompact, out dv, out issueDate, out invoiceDigits);
        }

        // Complementar con parámetros explícitos de la query string si vienen incluidos en el QR
        if (TryGetFirstParam(queryParams, out string? rawRuc, "dRuc", "ruc", "rucEmisor"))
        {
            string compact = NormalizeCompactAlphanumeric(rawRuc);
            if (!string.IsNullOrEmpty(compact))
            {
                rucCompact = compact;
            }
        }

        if (TryGetFirstParam(queryParams, out string? rawDv, "dDV", "dv") && rawDv.Length is >= 1 and <= 2 && rawDv.All(char.IsDigit))
        {
            dv = rawDv.PadLeft(2, '0');
        }

        if (TryGetFirstParam(queryParams, out string? rawDate, "dFechaEm", "fechaEmision", "fecha") &&
            TryParseFlexibleDate(rawDate, out DateOnly parsedQueryDate))
        {
            issueDate = parsedQueryDate;
        }

        if (TryGetFirstParam(queryParams, out string? rawInvoice, "dNroDF", "nroDF", "numeroFactura"))
        {
            string digits = ExtractSignificantDigits(rawInvoice);
            if (!string.IsNullOrEmpty(digits))
            {
                invoiceDigits = digits;
            }
        }

        decimal? totalAmount = null;
        if (TryGetFirstParam(queryParams, out string? rawTotal, "dVTot", "dTotNeto", "total", "monto") &&
            decimal.TryParse(rawTotal, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal parsedTotal) &&
            parsedTotal > 0m)
        {
            totalAmount = Math.Round(parsedTotal, 2, MidpointRounding.AwayFromZero);
        }

        data = new InvoiceQrData(
            IsOfficialDgiDomain: isOfficialDomain,
            Cufe: validCufe,
            IssuerRucCompact: rucCompact,
            IssuerDv: dv,
            IssueDate: issueDate,
            InvoiceNumberDigits: invoiceDigits,
            TotalAmount: totalAmount);

        return true;
    }

    /// <summary>
    /// Parsea un payload QR del reverso de una cédula panameña (MRZ embebido, formato pipe '|', clave=valor o JSON).
    /// </summary>
    public static bool TryParseIdentityQr(string? rawPayload, out IdentityBackData? data)
    {
        data = null;

        if (string.IsNullOrWhiteSpace(rawPayload))
        {
            return false;
        }

        string trimmed = rawPayload.Trim();
        if (trimmed.Length > MaxPayloadLength)
        {
            return false;
        }

        // 1. Verificar si el QR contiene un bloque MRZ TD1 (y fusionar campos extra de cabecera clave=valor si coexisten)
        if (MrzTd1Parser.TryParse(trimmed, out MrzTd1Data? mrzData) && mrzData is not null)
        {
            IdentityBackData fromMrz = BuildIdentityFromMrz(mrzData, source: "QR+MRZ");
            IdentityBackData? kvExtra = trimmed.Contains('=') && TryParseIdentityKeyValue(trimmed, out IdentityBackData? parsedKv)
                ? parsedKv
                : null;
            data = MergeIdentityData(fromMrz, kvExtra);
            return true;
        }

        // 2. Formato JSON compacto (ej. integraciones o QR estructurado)
        if (trimmed.StartsWith('{') && trimmed.EndsWith('}') && TryParseIdentityJson(trimmed, out data))
        {
            return true;
        }

        // 3. Formato clave=valor separado por ';', '&' o salto de línea
        if (trimmed.Contains('=') && TryParseIdentityKeyValue(trimmed, out data))
        {
            return true;
        }

        // 4. Formato delimitado por pipes '|' (estructura típica de QR/PDF417 de cédula panameña)
        if (trimmed.Contains('|') && TryParseIdentityPipeDelimited(trimmed, out data))
        {
            return true;
        }

        return false;
    }

    /// <summary>
    /// Convierte un resultado <see cref="MrzTd1Data"/> en <see cref="IdentityBackData"/> normalizando cédula y nacionalidad.
    /// </summary>
    public static IdentityBackData BuildIdentityFromMrz(MrzTd1Data mrz, string source = "MRZ")
    {
        string? cedula = TryNormalizePossibleCedula(mrz.DocumentNumber)
            ?? TryNormalizePossibleCedula(mrz.OptionalData1)
            ?? (!string.IsNullOrWhiteSpace(mrz.DocumentNumber) ? PanamanianCedulaNormalizer.Normalize(mrz.DocumentNumber) : null);

        return new IdentityBackData(
            Source: source,
            CedulaNormalized: cedula,
            FullName: string.IsNullOrWhiteSpace(mrz.FullName) ? null : mrz.FullName,
            BirthDate: mrz.BirthDate,
            ExpiryDate: mrz.ExpiryDate,
            MrzData: mrz,
            Nationality: MapNationality(mrz.Nationality));
    }

    internal static IdentityBackData MergeIdentityData(IdentityBackData primary, IdentityBackData? secondary) =>
        secondary is null
            ? primary
            : primary with
            {
                CedulaNormalized = primary.CedulaNormalized ?? secondary.CedulaNormalized,
                FullName = !string.IsNullOrWhiteSpace(secondary.FullName) && secondary.FullName.Length >= (primary.FullName?.Length ?? 0)
                    ? secondary.FullName
                    : (primary.FullName ?? secondary.FullName),
                BirthDate = primary.BirthDate ?? secondary.BirthDate,
                ExpiryDate = primary.ExpiryDate ?? secondary.ExpiryDate,
                Nationality = primary.Nationality ?? secondary.Nationality,
                IssueDate = primary.IssueDate ?? secondary.IssueDate
            };

    internal static string? MapNationality(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        string cleaned = raw.Trim();
        return cleaned.ToUpperInvariant() switch
        {
            "PAN" or "PANAMENA" or "PANAMEÑA" or "PANAMENO" or "PANAMEÑO" or "PANAMA" or "PANAMÁ" => "Panameña",
            _ when cleaned.Length >= 3 => cleaned.Length > JsonElementHelper.MaxTextFieldLength
                ? cleaned[..JsonElementHelper.MaxTextFieldLength].TrimEnd()
                : cleaned,
            _ => null
        };
    }

    /// <summary>
    /// Normaliza un RUC quitando guiones, sufijo DV y ceros a la izquierda para compararlo contra el CUFE SFEP.
    /// </summary>
    public static string NormalizeCompactAlphanumeric(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        string basePart = PanamaRucDvValidator.TryExtractRucAndDv(value, out string normalizedBase, out _)
            ? normalizedBase
            : value.Trim().ToUpperInvariant();

        Span<char> buffer = stackalloc char[Math.Min(basePart.Length, 64)];
        int count = 0;
        foreach (char c in basePart)
        {
            if (char.IsLetterOrDigit(c) && count < buffer.Length)
            {
                buffer[count++] = char.ToUpperInvariant(c);
            }
        }

        string compact = new string(buffer[..count]).TrimStart('0');
        return compact.Length == 0 && count > 0 ? "0" : compact;
    }

    /// <summary>
    /// Extrae los dígitos significativos de un número de factura (ej. FAC-0001 -> "1", 0000000001 -> "1").
    /// </summary>
    public static string ExtractSignificantDigits(string? invoiceNumber)
    {
        if (string.IsNullOrWhiteSpace(invoiceNumber))
        {
            return string.Empty;
        }

        Span<char> buffer = stackalloc char[Math.Min(invoiceNumber.Length, 32)];
        int count = 0;
        foreach (char c in invoiceNumber)
        {
            if (char.IsDigit(c) && count < buffer.Length)
            {
                buffer[count++] = c;
            }
        }

        if (count == 0)
        {
            return string.Empty;
        }

        string trimmed = new string(buffer[..count]).TrimStart('0');
        return trimmed.Length == 0 ? "0" : trimmed;
    }

    private static void ExtractFieldsFromCufe(
        string cufe,
        out string? rucCompact,
        out string? dv,
        out DateOnly? issueDate,
        out string? invoiceDigits)
    {
        rucCompact = null;
        dv = null;
        issueDate = null;
        invoiceDigits = null;

        // Estructura oficial SFEP (66 chars):
        // [0..2] FE | [2..4] iDoc | [4..5] tipoRuc | [5..25] dRuc(20) | [25..27] dDV(2)
        // [27..31] dSucEm(4) | [31..39] dFechaEm(8 YYYYMMDD) | [39..49] dNroDF(10)
        string rawRucSlice = cufe[5..25].TrimStart('0');
        if (rawRucSlice.Length >= 5)
        {
            rucCompact = rawRucSlice;
        }

        string rawDvSlice = cufe[25..27];
        if (rawDvSlice.All(char.IsDigit))
        {
            dv = rawDvSlice;
        }

        string rawDateSlice = cufe[31..39];
        if (EightDigitsRegex().IsMatch(rawDateSlice) &&
            DateOnly.TryParseExact(rawDateSlice, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly parsedDate) &&
            parsedDate.Year is >= 2000 and <= 2100)
        {
            issueDate = parsedDate;
        }

        string rawInvoiceSlice = cufe[39..49];
        if (TenDigitsRegex().IsMatch(rawInvoiceSlice))
        {
            string trimmedDigits = rawInvoiceSlice.TrimStart('0');
            if (trimmedDigits.Length > 0)
            {
                invoiceDigits = trimmedDigits;
            }
        }
    }

    private static bool TryParseIdentityJson(string json, out IdentityBackData? data)
    {
        data = null;

        try
        {
            using JsonDocument doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 8 });
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            JsonElement root = doc.RootElement;
            string? rawCedula = GetStringProp(root, "numeroCedula", "cedula", "id");
            string? fullName = GetStringProp(root, "nombreCompleto", "nombre");

            if (string.IsNullOrWhiteSpace(fullName))
            {
                string? nombres = GetStringProp(root, "nombres");
                string? apellidos = GetStringProp(root, "apellidos");
                string combined = $"{nombres} {apellidos}".Trim();
                if (!string.IsNullOrWhiteSpace(combined))
                {
                    fullName = combined;
                }
            }

            DateOnly? birthDate = TryParseDateProp(root, "fechaNacimiento", "nacimiento");
            DateOnly? issueDate = TryParseDateProp(root, "fechaExpedicion", "expedicion", "emision");
            DateOnly? expiryDate = TryParseDateProp(root, "fechaExpiracion", "expiracion");
            string? nationality = MapNationality(GetStringProp(root, "nacionalidad", "pais"));
            string? normalizedCedula = !string.IsNullOrWhiteSpace(rawCedula)
                ? PanamanianCedulaNormalizer.Normalize(rawCedula)
                : null;

            if (normalizedCedula is null && fullName is null && birthDate is null)
            {
                return false;
            }

            data = new IdentityBackData("QR", normalizedCedula, fullName, birthDate, expiryDate, null, nationality, issueDate);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool TryParseIdentityKeyValue(string raw, out IdentityBackData? data)
    {
        data = null;
        string[] pairs = raw.Split([';', '&', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries);
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (string pair in pairs)
        {
            int idx = pair.IndexOf('=');
            if (idx <= 0)
            {
                continue;
            }

            string key = pair[..idx].Trim();
            string val = pair[(idx + 1)..].Trim();
            if (!string.IsNullOrEmpty(key) && !string.IsNullOrEmpty(val))
            {
                map[key] = val;
            }
        }

        TryGetFirstParam(map, out string? rawCedula, "numeroCedula", "cedula", "ced", "id");
        TryGetFirstParam(map, out string? fullName, "nombreCompleto", "nombre", "name");
        if (string.IsNullOrWhiteSpace(fullName))
        {
            TryGetFirstParam(map, out string? nombres, "nombres", "givenNames");
            TryGetFirstParam(map, out string? apellidos, "apellidos", "surnames");
            string combined = $"{nombres} {apellidos}".Trim();
            if (!string.IsNullOrWhiteSpace(combined))
            {
                fullName = combined;
            }
        }

        DateOnly? birthDate = TryGetFirstParam(map, out string? rawBirth, "fechaNacimiento", "nac", "dob") &&
                              TryParseFlexibleDate(rawBirth, out DateOnly bDate)
            ? bDate
            : null;

        DateOnly? issueDate = TryGetFirstParam(map, out string? rawIssue, "fechaExpedicion", "expedicion", "emision", "iss") &&
                              TryParseFlexibleDate(rawIssue, out DateOnly iDate)
            ? iDate
            : null;

        DateOnly? expiryDate = TryGetFirstParam(map, out string? rawExp, "fechaExpiracion", "exp", "vence") &&
                               TryParseFlexibleDate(rawExp, out DateOnly eDate)
            ? eDate
            : null;

        string? nationality = TryGetFirstParam(map, out string? rawNat, "nacionalidad", "pais")
            ? MapNationality(rawNat)
            : null;

        string? normalizedCedula = !string.IsNullOrWhiteSpace(rawCedula)
            ? PanamanianCedulaNormalizer.Normalize(rawCedula)
            : null;

        if (normalizedCedula is null && fullName is null && birthDate is null)
        {
            return false;
        }

        data = new IdentityBackData("QR", normalizedCedula, fullName, birthDate, expiryDate, null, nationality, issueDate);
        return true;
    }

    private static bool TryParseIdentityPipeDelimited(string raw, out IdentityBackData? data)
    {
        data = null;
        string[] segments = raw.Split('|', StringSplitOptions.TrimEntries);
        if (segments.Length < 2)
        {
            return false;
        }

        string? cedula = null;
        string? nationality = null;
        var nameParts = new List<string>(2);
        var dates = new List<DateOnly>(3);

        foreach (string seg in segments)
        {
            if (string.IsNullOrWhiteSpace(seg))
            {
                continue;
            }

            if (cedula is null && TryNormalizePossibleCedula(seg) is string foundCedula)
            {
                cedula = foundCedula;
                continue;
            }

            if (TryParseFlexibleDate(seg, out DateOnly parsedDate))
            {
                dates.Add(parsedDate);
                continue;
            }

            if (seg.Equals("PAN", StringComparison.OrdinalIgnoreCase) ||
                seg.Equals("PANAMENA", StringComparison.OrdinalIgnoreCase) ||
                seg.Equals("PANAMEÑA", StringComparison.OrdinalIgnoreCase))
            {
                nationality ??= "Panameña";
                continue;
            }

            // Segmentos puramente textuales (sin dígitos) se acumulan como nombres/apellidos
            if (seg.Length >= 2 && !seg.Any(char.IsDigit) && seg.Any(char.IsLetter) &&
                !seg.Equals("M", StringComparison.OrdinalIgnoreCase) &&
                !seg.Equals("F", StringComparison.OrdinalIgnoreCase))
            {
                nameParts.Add(seg);
            }
        }

        if (cedula is null && nameParts.Count == 0 && dates.Count == 0)
        {
            return false;
        }

        dates.Sort();
        string? fullName = nameParts.Count > 0 ? string.Join(' ', nameParts) : null;
        DateOnly? birthDate = dates.Count >= 1 ? dates[0] : null;
        DateOnly? issueDate = dates.Count >= 3 ? dates[1] : null;
        DateOnly? expiryDate = dates.Count >= 2 ? dates[^1] : null;

        data = new IdentityBackData("QR", cedula, fullName, birthDate, expiryDate, null, nationality, issueDate);
        return true;
    }

    internal static string? TryNormalizePossibleCedula(string? candidate)
    {
        if (string.IsNullOrWhiteSpace(candidate))
        {
            return null;
        }

        string normalized = PanamanianCedulaNormalizer.Normalize(candidate);
        return CedulaPanamenaRegex().IsMatch(normalized) ? normalized : null;
    }

    private static Dictionary<string, string> ParseQueryParams(string query)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(query))
        {
            return result;
        }

        foreach (string pair in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            int idx = pair.IndexOf('=');
            if (idx <= 0)
            {
                continue;
            }

            string key = SafeUnescape(pair[..idx]).Trim();
            string value = SafeUnescape(pair[(idx + 1)..]).Trim();
            if (!string.IsNullOrEmpty(key) && !string.IsNullOrEmpty(value))
            {
                result[key] = value;
            }
        }

        return result;
    }

    private static string SafeUnescape(string segment)
    {
        try
        {
            return Uri.UnescapeDataString(segment);
        }
        catch (UriFormatException)
        {
            return segment;
        }
    }

    private static bool TryGetFirstParam(
        Dictionary<string, string> map,
        [NotNullWhen(true)] out string? value,
        params string[] keys)
    {
        foreach (string key in keys)
        {
            if (map.TryGetValue(key, out string? found) && !string.IsNullOrWhiteSpace(found))
            {
                value = found.Trim();
                return true;
            }
        }

        value = null;
        return false;
    }

    private static string? GetStringProp(JsonElement obj, params string[] names)
    {
        foreach (string name in names)
        {
            if (JsonElementHelper.TryGetNonEmptyString(obj, name, out string? value, out _))
            {
                return value;
            }
        }

        return null;
    }

    private static DateOnly? TryParseDateProp(JsonElement obj, params string[] names)
    {
        string? raw = GetStringProp(obj, names);
        return raw is not null && TryParseFlexibleDate(raw, out DateOnly date) ? date : null;
    }

    internal static bool TryParseFlexibleDate(string raw, out DateOnly date)
    {
        string[] formats = ["yyyy-MM-dd", "yyyyMMdd", "dd/MM/yyyy", "dd-MM-yyyy"];
        return DateOnly.TryParseExact(
            raw.Trim(),
            formats,
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out date);
    }
}
