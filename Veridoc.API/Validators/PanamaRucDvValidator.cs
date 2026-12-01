using System.Text.RegularExpressions;

namespace Veridoc.API.Validators;

/// <summary>
/// Validador y calculador del Dígito Verificador (DV) del RUC panameño según el algoritmo Módulo 11 de la DGI.
/// Soporta Persona Natural (provincias 1–13, AV, PI, PE, E, N), Persona Jurídica (Folio/Tomo/Asiento) y NT.
/// </summary>
public static partial class PanamaRucDvValidator
{
    [GeneratedRegex(@"^(?<base>[0-9A-Z]+(?:-[0-9A-Z]+){2,3})(?:\s+DV\s*(?<dv>\d{1,2}))?$", RegexOptions.CultureInvariant)]
    private static partial Regex RucWithOptionalDvRegex();

    [GeneratedRegex(@"^\d{1,2}$", RegexOptions.CultureInvariant)]
    private static partial Regex TwoDigitDvRegex();

    /// <summary>
    /// Separa el RUC base del sufijo opcional <c>DV XX</c> y normaliza la cadena base.
    /// </summary>
    /// <param name="rawRuc">Valor de <c>rucEmisor</c> recibido.</param>
    /// <param name="normalizedBaseRuc">RUC base normalizado en mayúsculas sin sufijo DV.</param>
    /// <param name="embeddedDv">DV extraído del sufijo (2 dígitos con cero a la izquierda), o <c>null</c> si no se incluyó.</param>
    /// <returns><c>true</c> si la estructura general del RUC coincide con el patrón esperado.</returns>
    public static bool TryExtractRucAndDv(string? rawRuc, out string normalizedBaseRuc, out string? embeddedDv)
    {
        normalizedBaseRuc = string.Empty;
        embeddedDv = null;

        if (string.IsNullOrWhiteSpace(rawRuc))
        {
            return false;
        }

        string cleaned = rawRuc.Trim().ToUpperInvariant();
        Match match = RucWithOptionalDvRegex().Match(cleaned);
        if (!match.Success)
        {
            return false;
        }

        normalizedBaseRuc = NormalizeRucBase(match.Groups["base"].Value);

        if (match.Groups["dv"].Success)
        {
            embeddedDv = match.Groups["dv"].Value.PadLeft(2, '0');
        }

        return true;
    }

    /// <summary>
    /// Normaliza la porción base de un RUC eliminando ceros a la izquierda en segmentos numéricos.
    /// </summary>
    public static string NormalizeRucBase(string baseRuc)
    {
        return PanamanianCedulaNormalizer.Normalize(baseRuc);
    }

    /// <summary>
    /// Valida si un DV proporcionado corresponde matemáticamente al RUC base usando el algoritmo Módulo 11 de la DGI.
    /// </summary>
    /// <param name="baseRuc">RUC sin sufijo DV (ej. <c>8-888-8888</c>, <c>1556789-1-700123</c>, <c>8-NT-2-39767</c>).</param>
    /// <param name="providedDv">Dígito verificador de 1 o 2 dígitos.</param>
    /// <returns><c>true</c> si el DV coincide exactamente con el calculado por el algoritmo DGI.</returns>
    public static bool ValidateDv(string baseRuc, string providedDv)
    {
        if (string.IsNullOrWhiteSpace(providedDv) || !TwoDigitDvRegex().IsMatch(providedDv.Trim()))
        {
            return false;
        }

        if (!TryCalculateDv(baseRuc, out string expectedDv))
        {
            return false;
        }

        string normalizedProvided = providedDv.Trim().PadLeft(2, '0');
        return string.Equals(expectedDv, normalizedProvided, StringComparison.Ordinal);
    }

    /// <summary>
    /// Calcula el Dígito Verificador (2 dígitos: <c>DV1</c> y <c>DV2</c>) para un RUC panameño
    /// mediante expansión a 20 dígitos (tabla de prefijos DGI) y doble pasada Módulo 11.
    /// </summary>
    /// <param name="baseRuc">RUC base sin sufijo DV.</param>
    /// <param name="dv">Resultado de 2 dígitos (<c>00</c> a <c>99</c>).</param>
    /// <returns><c>true</c> si el RUC pudo clasificarse y calcularse correctamente.</returns>
    public static bool TryCalculateDv(string baseRuc, out string dv)
    {
        dv = string.Empty;

        if (!TryBuild20DigitBase(baseRuc, out string digits20, out bool isOldNaturalFormat))
        {
            return false;
        }

        int dv1 = ComputeModulo11Digit(digits20, isOldNaturalFormat);
        int dv2 = ComputeModulo11Digit(digits20 + dv1.ToString(), isOldNaturalFormat);

        dv = $"{dv1}{dv2}";
        return true;
    }

    /// <summary>
    /// Expande un RUC panameño a la representación numérica oficial de 20 posiciones de la DGI:
    /// convierte letras especiales (<c>AV=15</c>, <c>PI=79</c>, <c>PE=75</c>, <c>E=50</c>, <c>N=40</c>, <c>NT=43</c>)
    /// y alinea a la derecha con ceros a la izquierda.
    /// </summary>
    private static bool TryBuild20DigitBase(string rawBaseRuc, out string digits20, out bool isOldNaturalFormat)
    {
        digits20 = string.Empty;
        isOldNaturalFormat = false;

        if (string.IsNullOrWhiteSpace(rawBaseRuc))
        {
            return false;
        }

        string[] parts = rawBaseRuc.Trim().ToUpperInvariant().Split('-', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 3 || parts.Length > 4)
        {
            return false;
        }

        string expanded;

        // Caso 1: 4 segmentos — [Provincia]-[AV|PI|NT]-[Tomo]-[Asiento]
        if (parts.Length == 4)
        {
            if (!int.TryParse(parts[0], out int province) || province < 1 || province > 13 ||
                !IsAllDigits(parts[2]) || !IsAllDigits(parts[3]))
            {
                return false;
            }

            string letterCode = parts[1] switch
            {
                "AV" => "15",
                "PI" => "79",
                "NT" => "43",
                _ => string.Empty
            };

            if (string.IsNullOrEmpty(letterCode))
            {
                return false;
            }

            isOldNaturalFormat = parts[1] != "NT";
            expanded = $"5{province:D2}{letterCode}{parts[2].PadLeft(4, '0')}{parts[3].PadLeft(6, '0')}";
        }
        // Caso 2: 3 segmentos con prefijo especial — [PE|E|N]-[Tomo]-[Asiento]
        else if (parts[0] is "PE" or "E" or "N")
        {
            if (!IsAllDigits(parts[1]) || !IsAllDigits(parts[2]))
            {
                return false;
            }

            string prefixCode = parts[0] switch
            {
                "PE" => "75",
                "E" => "50",
                "N" => "40",
                _ => string.Empty
            };

            isOldNaturalFormat = true;
            expanded = $"500{prefixCode}{parts[1].PadLeft(4, '0')}{parts[2].PadLeft(6, '0')}";
        }
        // Caso 3: 3 segmentos numéricos — Persona Natural (provincia 1–13) o Persona Jurídica (Rollo/Folio/Asiento)
        else if (IsAllDigits(parts[0]) && IsAllDigits(parts[1]) && IsAllDigits(parts[2]))
        {
            if (int.TryParse(parts[0], out int firstNum) && firstNum >= 1 && firstNum <= 13 && parts[0].Length <= 2)
            {
                // Persona Natural ordinaria: 5 + provincia(2) + 00 + tomo(4) + asiento(6)
                isOldNaturalFormat = true;
                expanded = $"5{firstNum:D2}00{parts[1].PadLeft(4, '0')}{parts[2].PadLeft(6, '0')}";
            }
            else
            {
                // Persona Jurídica: Folio/Rollo(10) + Tomo(4) + Asiento(6)
                expanded = $"{parts[0].PadLeft(10, '0')}{parts[1].PadLeft(4, '0')}{parts[2].PadLeft(6, '0')}";
            }
        }
        else
        {
            return false;
        }

        if (expanded.Length > 20)
        {
            expanded = expanded[^20..];
        }

        digits20 = expanded.PadLeft(20, '0');
        return true;
    }

    /// <summary>
    /// Ejecuta una pasada de suma ponderada Módulo 11 de derecha a izquierda según la especificación DGI.
    /// </summary>
    private static int ComputeModulo11Digit(string digits, bool applyNaturalAdjustment)
    {
        int sum = 0;
        int weight = 2;

        for (int i = digits.Length - 1; i >= 0; i--)
        {
            int digit = digits[i] - '0';
            sum += digit * weight;
            weight++;

            if (applyNaturalAdjustment && weight > 11)
            {
                weight = 2;
            }
            else if (!applyNaturalAdjustment && weight > 11)
            {
                weight = 2;
            }
        }

        int remainder = sum % 11;
        return remainder > 1 ? 11 - remainder : 0;
    }

    private static bool IsAllDigits(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return false;
        }

        foreach (char c in value)
        {
            if (c < '0' || c > '9')
            {
                return false;
            }
        }

        return true;
    }
}
