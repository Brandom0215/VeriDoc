using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Veridoc.API.Validators;

namespace Veridoc.API.Extraction;

/// <summary>
/// Parser determinista y compacto para texto OCR del anverso (y MRZ impreso) de una Cédula de Identidad panameña.
/// Reutiliza normalizadores y parsers de fechas de <see cref="QrPayloadParser"/> para evitar código duplicado.
/// </summary>
public static partial class CedulaTextParser
{
    private const int RegexTimeoutMs = 250;

    [GeneratedRegex(@"\b(?:(?:0?[1-9]|1[0-3])(?:-(?:AV|PI))?-\d{1,5}-\d{1,6}|(?:PE|E|N)-\d{1,5}-\d{1,6})\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexTimeoutMs)]
    private static partial Regex CedulaInTextRegex();

    [GeneratedRegex(@"\b(?:\d{4}-\d{2}-\d{2}|\d{2}[/-]\d{2}[/-]\d{4}|\d{2}[-\s]+(?:ENE|FEB|MAR|ABR|MAY|JUN|JUL|AGO|SEP|OCT|NOV|DIC)[-\s]+\d{4})\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexTimeoutMs)]
    private static partial Regex AnyDateRegex();

    private static readonly Dictionary<string, int> SpanishMonths = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ENE"] = 1, ["FEB"] = 2, ["MAR"] = 3, ["ABR"] = 4, ["MAY"] = 5, ["JUN"] = 6,
        ["JUL"] = 7, ["AGO"] = 8, ["SEP"] = 9, ["OCT"] = 10, ["NOV"] = 11, ["DIC"] = 12
    };

    private static readonly string[] IgnoredHeaderMarkers =
    [
        "MUESTRA", "VERIDOC", "DOCUMENTO", "REPUBLICA", "TRIBUNAL", "CEDULA", "IDENTIDAD",
        "NUMERO", "NOMBRE", "FECHA", "NACIONALIDAD", "EXPEDICION", "EXPIRACION", "NACIMIENTO", "FOTO"
    ];

    /// <summary>
    /// Extrae campos estructurados de <c>cedula_identidad</c> desde texto plano OCR.
    /// </summary>
    public static Dictionary<string, object?> ParseFrontText(string? rawText)
    {
        var fields = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(rawText))
        {
            return fields;
        }

        string[] lines = rawText
            .Replace("\r\n", "\n")
            .Replace('\r', '\n')
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        // 1. Número de cédula
        Match cedulaMatch = CedulaInTextRegex().Match(rawText);
        if (cedulaMatch.Success && QrPayloadParser.TryNormalizePossibleCedula(cedulaMatch.Value) is string cedula)
        {
            fields["numeroCedula"] = cedula;
        }

        // 2. Nombre completo, fechas etiquetadas y nacionalidad recorriendo líneas contiguas
        string? birthDate = null;
        string? issueDate = null;
        string? expiryDate = null;

        for (int i = 0; i < lines.Length; i++)
        {
            string norm = NormalizeForMatching(lines[i]);
            string nextLine = i + 1 < lines.Length ? lines[i + 1] : string.Empty;

            if (!fields.ContainsKey("nombreCompleto") &&
                (norm.Contains("NOMBRE COMPLETO") || norm.StartsWith("NOMBRE:") || norm.Equals("NOMBRE")))
            {
                string candidate = ExtractAfterColonOrNext(lines[i], nextLine);
                if (IsPlausibleName(candidate))
                {
                    fields["nombreCompleto"] = TrimMax(candidate);
                }
            }

            if (!fields.ContainsKey("nacionalidad") && norm.Contains("NACIONALIDAD"))
            {
                string? nat = ExtractNationalityFromLineOrNext(lines[i], nextLine);
                if (nat is not null)
                {
                    fields["nacionalidad"] = nat;
                }
            }

            // Soporte de etiquetas en una línea o dos columnas (ej. "FECHA DE EXPEDICION:  FECHA DE EXPIRACION:")
            bool hasBirth = norm.Contains("NACIMIENTO");
            bool hasIssue = norm.Contains("EXPEDICION") || norm.Contains("EMISION");
            bool hasExpiry = norm.Contains("EXPIRACION") || norm.Contains("VENCIMIENTO");

            if (hasBirth || hasIssue || hasExpiry)
            {
                List<string> rowDates = ExtractDates(lines[i]);
                if (rowDates.Count == 0 && !string.IsNullOrEmpty(nextLine))
                {
                    rowDates = ExtractDates(nextLine);
                }

                AssignLabeledDates(hasBirth, hasIssue, hasExpiry, rowDates, ref birthDate, ref issueDate, ref expiryDate);
            }
        }

        // 3. Fallback determinista: si hay 3 fechas distintas en el documento, ordenar cronológicamente (nac < exp < venc)
        if (birthDate is null || issueDate is null || expiryDate is null)
        {
            List<string> allDates = ExtractDates(rawText).Distinct(StringComparer.Ordinal).OrderBy(d => d, StringComparer.Ordinal).ToList();
            if (allDates.Count >= 3)
            {
                birthDate ??= allDates[0];
                issueDate ??= allDates[1];
                expiryDate ??= allDates[^1];
            }
        }

        // 4. Fallback de nacionalidad si aparece "PANAMEÑA"/"PANAMENA" suelta en el texto
        if (!fields.ContainsKey("nacionalidad"))
        {
            string normAll = NormalizeForMatching(rawText);
            if (normAll.Contains("PANAMENA") || normAll.Contains("PANAMENO") || normAll.Contains("REPUBLICA DE PANAMA"))
            {
                fields["nacionalidad"] = "Panameña";
            }
        }

        if (birthDate is not null) fields["fechaNacimiento"] = birthDate;
        if (issueDate is not null) fields["fechaExpedicion"] = issueDate;
        if (expiryDate is not null) fields["fechaExpiracion"] = expiryDate;

        return fields;
    }

    private static void AssignLabeledDates(
        bool hasBirth,
        bool hasIssue,
        bool hasExpiry,
        List<string> dates,
        ref string? birthDate,
        ref string? issueDate,
        ref string? expiryDate)
    {
        if (dates.Count == 0)
        {
            return;
        }

        int idx = 0;
        if (hasBirth && idx < dates.Count) birthDate ??= dates[idx++];
        if (hasIssue && idx < dates.Count) issueDate ??= dates[idx++];
        if (hasExpiry && idx < dates.Count) expiryDate ??= dates[idx];
    }

    private static List<string> ExtractDates(string text)
    {
        var results = new List<string>(3);
        foreach (Match match in AnyDateRegex().Matches(text))
        {
            if (TryParseCedulaDate(match.Value, out DateOnly parsed))
            {
                results.Add(parsed.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            }
        }

        return results;
    }

    private static bool TryParseCedulaDate(string raw, out DateOnly date)
    {
        if (QrPayloadParser.TryParseFlexibleDate(raw, out date))
        {
            return true;
        }

        // Formato panameño con mes abreviado en español (ej. 15-MAY-1995)
        string[] parts = raw.Trim().ToUpperInvariant().Split(['-', ' '], StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 3 &&
            int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int day) &&
            SpanishMonths.TryGetValue(parts[1], out int month) &&
            int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out int year) &&
            year is >= 1900 and <= 2100 &&
            day >= 1 && day <= DateTime.DaysInMonth(year, month))
        {
            date = new DateOnly(year, month, day);
            return true;
        }

        date = default;
        return false;
    }

    private static string ExtractAfterColonOrNext(string currentLine, string nextLine)
    {
        int colonIdx = currentLine.IndexOf(':');
        string inline = colonIdx >= 0 ? currentLine[(colonIdx + 1)..].Trim() : string.Empty;
        return inline.Length >= 3 ? inline : nextLine.Trim();
    }

    private static string? ExtractNationalityFromLineOrNext(string currentLine, string nextLine)
    {
        string raw = ExtractAfterColonOrNext(currentLine, nextLine);
        if (string.IsNullOrWhiteSpace(raw) || NormalizeForMatching(raw).Contains("NACIONALIDAD"))
        {
            raw = nextLine;
        }

        // Quitar fechas o etiquetas que compartan renglón (ej. "1995-05-15 PANAMENA")
        string cleaned = AnyDateRegex().Replace(raw, string.Empty).Trim();
        string[] tokens = cleaned.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (int i = tokens.Length - 1; i >= 0; i--)
        {
            string token = tokens[i].Trim(':', '.', ',', ';');
            if (token.Length >= 3 && token.All(char.IsLetter))
            {
                return QrPayloadParser.MapNationality(token);
            }
        }

        return null;
    }

    private static bool IsPlausibleName(string candidate)
    {
        if (string.IsNullOrWhiteSpace(candidate) || candidate.Length < 3 || candidate.Any(char.IsDigit))
        {
            return false;
        }

        string norm = NormalizeForMatching(candidate);
        return !IgnoredHeaderMarkers.Any(m => norm.Contains(m, StringComparison.Ordinal));
    }

    private static string TrimMax(string value)
    {
        string cleaned = Regex.Replace(value.Trim(), @"\s{2,}", " ");
        return cleaned.Length > JsonElementHelper.MaxTextFieldLength
            ? cleaned[..JsonElementHelper.MaxTextFieldLength].TrimEnd()
            : cleaned;
    }

    private static string NormalizeForMatching(string input)
    {
        string decomposed = input.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (char c in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
            {
                sb.Append(char.ToUpperInvariant(c));
            }
        }

        return sb.ToString().Normalize(NormalizationForm.FormC);
    }
}
