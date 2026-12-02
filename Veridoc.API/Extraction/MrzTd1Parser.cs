using System.Globalization;
using System.Text;

namespace Veridoc.API.Extraction;

/// <summary>
/// Parser determinista de zona MRZ formato TD1 (ICAO 9303: 3 líneas de 30 caracteres)
/// con verificación matemática de los 4 dígitos de control (pesos 7-3-1 módulo 10).
/// </summary>
public static class MrzTd1Parser
{
    private const int LineLength = 30;
    private const int TotalTd1Length = 90;
    private const int MaxInputScanLength = 16_384;
    private static readonly int[] IcaoWeights = [7, 3, 1];

    /// <summary>
    /// Intenta extraer y validar un bloque MRZ TD1 desde 3 líneas, una cadena continua de 90 caracteres
    /// o un texto plano que lo contenga embebido.
    /// </summary>
    public static bool TryParse(string? rawText, out MrzTd1Data? result, DateOnly? referenceDate = null)
    {
        result = null;

        if (string.IsNullOrWhiteSpace(rawText))
        {
            return false;
        }

        string boundedText = rawText.Length > MaxInputScanLength
            ? rawText[..MaxInputScanLength]
            : rawText;

        if (!TryExtractThreeLines(boundedText, out string line1, out string line2, out string line3))
        {
            return false;
        }

        // La línea 1 de TD1 inicia con tipo de documento (I, A o C)
        if (line1[0] is not ('I' or 'A' or 'C'))
        {
            return false;
        }

        DateOnly refDate = referenceDate ?? DateOnly.FromDateTime(DateTime.UtcNow);
        var failedChecksums = new List<string>(4);

        // 1. Documento y check digit (soporta formato estándar y extendido si pos 14 es '<')
        string rawDocNumber = ExtractDocumentNumber(line1, out string optionalData1, out bool docCheckValid);
        if (!docCheckValid)
        {
            failedChecksums.Add("documentNumber");
        }

        // 2. Fecha de nacimiento y su check digit (línea 2 pos 0..5 y pos 6)
        ReadOnlySpan<char> birthSpan = line2.AsSpan(0, 6);
        if (!ValidateCheckDigit(birthSpan, line2[6]))
        {
            failedChecksums.Add("birthDate");
        }

        DateOnly? birthDate = TryParseMrzDate(birthSpan, refDate, isBirthDate: true);

        // 3. Fecha de expiración y su check digit (línea 2 pos 8..13 y pos 14)
        ReadOnlySpan<char> expirySpan = line2.AsSpan(8, 6);
        if (!ValidateCheckDigit(expirySpan, line2[14]))
        {
            failedChecksums.Add("expiryDate");
        }

        DateOnly? expiryDate = TryParseMrzDate(expirySpan, refDate, isBirthDate: false);

        // 4. Dígito compuesto global TD1: L1[5..30] + L2[0..7] + L2[8..15] + L2[18..29] -> L2[29]
        Span<char> composite = stackalloc char[50];
        line1.AsSpan(5, 25).CopyTo(composite[..25]);
        line2.AsSpan(0, 7).CopyTo(composite[25..32]);
        line2.AsSpan(8, 7).CopyTo(composite[32..39]);
        line2.AsSpan(18, 11).CopyTo(composite[39..50]);

        if (!ValidateCheckDigit(composite, line2[29]))
        {
            failedChecksums.Add("composite");
        }

        // 5. Metadatos y nombres (Línea 3: APELLIDOS<<NOMBRES)
        string docCode = line1[..2].Replace("<", string.Empty);
        string issuingCountry = line1[2..5].Replace("<", string.Empty);
        string sex = line2[7] == '<' ? string.Empty : line2[7].ToString();
        string nationality = line2[15..18].Replace("<", string.Empty);

        (string surnames, string givenNames) = ParseNameLine(line3);
        string fullName = string.IsNullOrWhiteSpace(givenNames)
            ? surnames
            : $"{givenNames} {surnames}".Trim();

        result = new MrzTd1Data(
            DocumentCode: docCode,
            IssuingCountry: issuingCountry,
            DocumentNumber: rawDocNumber,
            OptionalData1: optionalData1,
            BirthDate: birthDate,
            Sex: sex,
            ExpiryDate: expiryDate,
            Nationality: nationality,
            Surnames: surnames,
            GivenNames: givenNames,
            FullName: fullName,
            IsChecksumValid: failedChecksums.Count == 0,
            FailedChecksums: failedChecksums);

        return true;
    }

    /// <summary>
    /// Calcula el dígito verificador ICAO 9303 (pesos cíclicos 7, 3, 1 módulo 10).
    /// </summary>
    public static int ComputeCheckDigit(ReadOnlySpan<char> data)
    {
        int sum = 0;
        for (int i = 0; i < data.Length; i++)
        {
            int value = GetIcaoCharValue(data[i]);
            sum += value * IcaoWeights[i % 3];
        }

        return sum % 10;
    }

    private static bool ValidateCheckDigit(ReadOnlySpan<char> data, char expectedDigitChar)
    {
        if (expectedDigitChar is < '0' or > '9')
        {
            return false;
        }

        return ComputeCheckDigit(data) == (expectedDigitChar - '0');
    }

    private static int GetIcaoCharValue(char c) => c switch
    {
        >= '0' and <= '9' => c - '0',
        >= 'A' and <= 'Z' => c - 'A' + 10,
        '<' => 0,
        _ => 0
    };

    private static string ExtractDocumentNumber(string line1, out string optionalData1, out bool checkValid)
    {
        // Caso extendido ICAO: pos 14 es '<' y el número continúa en optionalData1 seguido de su check digit
        if (line1[14] == '<')
        {
            string optSection = line1[15..30];
            int fillerIdx = optSection.IndexOf('<');
            string extPart = fillerIdx >= 0 ? optSection[..fillerIdx] : optSection;

            if (extPart.Length >= 2)
            {
                string combined = line1[5..14] + extPart[..^1];
                char checkChar = extPart[^1];
                checkValid = ValidateCheckDigit(combined.AsSpan(), checkChar);
                optionalData1 = fillerIdx >= 0 ? optSection[(fillerIdx + 1)..].Trim('<') : string.Empty;
                return CleanDocumentNumber(combined);
            }
        }

        ReadOnlySpan<char> docSpan = line1.AsSpan(5, 9);
        checkValid = ValidateCheckDigit(docSpan, line1[14]);
        optionalData1 = CleanDocumentNumber(line1[15..30]);
        return CleanDocumentNumber(line1[5..14]);
    }

    private static string CleanDocumentNumber(string raw)
    {
        // Quita relleno final '<' y convierte separadores internos '<' en guiones (ej. 8<888<8888 -> 8-888-8888)
        string trimmed = raw.Trim('<');
        if (string.IsNullOrEmpty(trimmed))
        {
            return string.Empty;
        }

        var sb = new StringBuilder(trimmed.Length);
        bool prevWasDash = false;
        foreach (char c in trimmed)
        {
            if (c == '<')
            {
                if (!prevWasDash)
                {
                    sb.Append('-');
                    prevWasDash = true;
                }
            }
            else
            {
                sb.Append(c);
                prevWasDash = false;
            }
        }

        return sb.ToString();
    }

    private static (string Surnames, string GivenNames) ParseNameLine(string line3)
    {
        int separatorIdx = line3.IndexOf("<<", StringComparison.Ordinal);
        if (separatorIdx < 0)
        {
            return (CleanNameTokens(line3), string.Empty);
        }

        string rawSurnames = line3[..separatorIdx];
        string rawGiven = line3[(separatorIdx + 2)..];

        return (CleanNameTokens(rawSurnames), CleanNameTokens(rawGiven));
    }

    private static string CleanNameTokens(string raw)
    {
        string[] parts = raw.Split('<', StringSplitOptions.RemoveEmptyEntries);
        return string.Join(' ', parts);
    }

    private static DateOnly? TryParseMrzDate(ReadOnlySpan<char> yymmdd, DateOnly referenceDate, bool isBirthDate)
    {
        if (yymmdd.Length != 6 ||
            !int.TryParse(yymmdd[..2], NumberStyles.None, CultureInfo.InvariantCulture, out int yy) ||
            !int.TryParse(yymmdd[2..4], NumberStyles.None, CultureInfo.InvariantCulture, out int month) ||
            !int.TryParse(yymmdd[4..6], NumberStyles.None, CultureInfo.InvariantCulture, out int day))
        {
            return null;
        }

        int currentTwoDigitYear = referenceDate.Year % 100;
        int fullYear = isBirthDate
            ? (yy <= currentTwoDigitYear ? 2000 + yy : 1900 + yy)
            : (yy <= currentTwoDigitYear + 30 ? 2000 + yy : 1900 + yy);

        if (month is < 1 or > 12 || day < 1 || day > DateTime.DaysInMonth(fullYear, month))
        {
            return null;
        }

        return new DateOnly(fullYear, month, day);
    }

    private static bool TryExtractThreeLines(string text, out string l1, out string l2, out string l3)
    {
        l1 = string.Empty;
        l2 = string.Empty;
        l3 = string.Empty;

        string normalized = text.Replace("\r\n", "\n").Replace('\r', '\n');
        string[] rawLines = normalized.Split('\n', StringSplitOptions.RemoveEmptyEntries);

        // 1. Buscar 3 líneas consecutivas de 30 caracteres con alfabeto MRZ válido
        var validLines = new List<string>(rawLines.Length);
        foreach (string rawLine in rawLines)
        {
            string candidate = rawLine.Trim().Replace(" ", string.Empty).ToUpperInvariant();
            if (candidate.Length == LineLength && IsValidMrzAlphabet(candidate))
            {
                validLines.Add(candidate);
            }
            else if (validLines.Count < 3)
            {
                validLines.Clear();
            }

            if (validLines.Count == 3)
            {
                l1 = validLines[0];
                l2 = validLines[1];
                l3 = validLines[2];
                return true;
            }
        }

        // 2. Fallback: bloque continuo de 90 caracteres sin saltos de línea
        string compact = normalized.Replace("\n", string.Empty).Replace(" ", string.Empty).Trim().ToUpperInvariant();
        if (compact.Length == TotalTd1Length && IsValidMrzAlphabet(compact))
        {
            l1 = compact[..30];
            l2 = compact[30..60];
            l3 = compact[60..90];
            return true;
        }

        return false;
    }

    private static bool IsValidMrzAlphabet(ReadOnlySpan<char> line)
    {
        foreach (char c in line)
        {
            bool valid = (c is >= 'A' and <= 'Z') || (c is >= '0' and <= '9') || c == '<';
            if (!valid)
            {
                return false;
            }
        }

        return true;
    }
}
