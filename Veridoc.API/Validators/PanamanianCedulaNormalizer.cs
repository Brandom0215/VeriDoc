namespace Veridoc.API.Validators;

/// <summary>
/// Normalizador de números de cédula de identidad panameña.
/// Elimina espacios, convierte prefijos a mayúsculas y remueve ceros a la izquierda en segmentos numéricos
/// (por ejemplo, <c>08-0800-00123</c> se normaliza a <c>8-800-123</c> y <c>01-AV-0012-00345</c> a <c>1-AV-12-345</c>)
/// antes de aplicar validación de formato y generar huellas HMAC-SHA256.
/// </summary>
public static class PanamanianCedulaNormalizer
{
    /// <summary>
    /// Normaliza una cadena de cédula panameña eliminando ceros a la izquierda en cada segmento numérico.
    /// </summary>
    /// <param name="rawCedula">Valor original recibido en la solicitud.</param>
    /// <returns>Cédula normalizada en mayúsculas sin ceros a la izquierda innecesarios.</returns>
    public static string Normalize(string? rawCedula)
    {
        if (string.IsNullOrWhiteSpace(rawCedula))
        {
            return string.Empty;
        }

        string[] segments = rawCedula
            .Trim()
            .ToUpperInvariant()
            .Split('-', StringSplitOptions.None);

        for (int i = 0; i < segments.Length; i++)
        {
            string segment = segments[i].Trim();
            if (segment.Length > 0 && IsAllAsciiDigits(segment))
            {
                string trimmedZeros = segment.TrimStart('0');
                segments[i] = trimmedZeros.Length == 0 ? "0" : trimmedZeros;
            }
            else
            {
                segments[i] = segment;
            }
        }

        return string.Join('-', segments);
    }

    private static bool IsAllAsciiDigits(string text)
    {
        foreach (char c in text)
        {
            if (c < '0' || c > '9')
            {
                return false;
            }
        }

        return true;
    }
}
