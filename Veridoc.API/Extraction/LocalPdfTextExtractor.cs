using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;
using Veridoc.API.Forensics;
using Veridoc.API.Validators;

namespace Veridoc.API.Extraction;

/// <summary>
/// Extractor local de campos de Factura Electrónica SFEP / CAFE en PDF nativo usando <c>PdfPig</c>.
/// Opera 100 % en memoria RAM con límites anti-DoS y expresiones regulares compiladas con timeout anti-ReDoS.
/// </summary>
public sealed partial class LocalPdfTextExtractor : ILocalPdfTextExtractor
{
    private const int MaxPagesToInspect = 5;
    private const int MaxExtractedTextLength = 65_536;
    private const int RegexTimeoutMs = 250;

    private readonly ILogger<LocalPdfTextExtractor> _logger;

    [GeneratedRegex(@"\b(FAC-\d{4,10})\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexTimeoutMs)]
    private static partial Regex DirectFacNumberRegex();

    [GeneratedRegex(@"(?:N(?:o\.?|úmero|umero)?\s*(?:de\s*)?(?:Factura|Documento(?:\s*Fiscal)?))\s*[:#]\s*(?<val>[A-Z0-9-]{4,14})", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexTimeoutMs)]
    private static partial Regex LabeledInvoiceNumberRegex();

    [GeneratedRegex(@"R\.?U\.?C\.?(?:\s*Emisor)?\s*[:#]\s*(?<ruc>[0-9A-Z]+(?:-[0-9A-Z]+){2,3})(?:\s*D\.?V\.?\s*[:#]?\s*(?<dv>\d{1,2}))?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexTimeoutMs)]
    private static partial Regex RucEmisorRegex();

    [GeneratedRegex(@"\bD\.?V\.?\s*[:#]\s*(?<dv>\d{1,2})\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexTimeoutMs)]
    private static partial Regex StandaloneDvRegex();

    [GeneratedRegex(@"(?:Cliente|Receptor|Raz[oó]n\s+Social(?:\s+Receptor)?|Se[nñ]or(?:\(es\)|es)?)\s*[:]\s*(?<val>[^\r\n]{3,120})", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexTimeoutMs)]
    private static partial Regex ClientNameRegex();

    [GeneratedRegex(@"Fecha\s*(?:de\s*)?(?:Emisi[oó]n|Factura)\s*[:]\s*(?<val>\d{4}-\d{2}-\d{2}|\d{2}[/-]\d{2}[/-]\d{4})", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexTimeoutMs)]
    private static partial Regex IssueDateRegex();

    [GeneratedRegex(@"Fecha\s*(?:de\s*)?Vencimiento\s*[:]\s*(?<val>\d{4}-\d{2}-\d{2}|\d{2}[/-]\d{2}[/-]\d{4})", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexTimeoutMs)]
    private static partial Regex DueDateRegex();

    [GeneratedRegex(@"Sub[\s-]*total(?:\s*(?:Neto|Gravado))?\s*[:]\s*(?:B/\.|USD|PAB|\$)?\s*(?<val>\d{1,3}(?:,\d{3})*(?:\.\d{1,2})?|\d+(?:\.\d{1,2})?)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexTimeoutMs)]
    private static partial Regex SubtotalRegex();

    [GeneratedRegex(@"I\.?T\.?B\.?M\.?S\.?(?:\s*\(\s*\d{1,2}%\s*\))?\s*[:]\s*(?:B/\.|USD|PAB|\$)?\s*(?<val>\d{1,3}(?:,\d{3})*(?:\.\d{1,2})?|\d+(?:\.\d{1,2})?)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexTimeoutMs)]
    private static partial Regex ItbmsRegex();

    [GeneratedRegex(@"(?<![A-Za-z-])(?:Monto\s+)?Total(?:\s*(?:a\s*Pagar|Factura|Neto|General))?\s*[:]\s*(?:B/\.|USD|PAB|\$)?\s*(?<val>\d{1,3}(?:,\d{3})*(?:\.\d{1,2})?|\d+(?:\.\d{1,2})?)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexTimeoutMs)]
    private static partial Regex TotalRegex();

    [GeneratedRegex(@"Moneda\s*[:]\s*(?<val>USD|PAB)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexTimeoutMs)]
    private static partial Regex ExplicitCurrencyRegex();

    [GeneratedRegex(@"\b(FE\d{2}[0-9A-Z]{62})\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexTimeoutMs)]
    private static partial Regex CufeRegex();

    [GeneratedRegex(@"https://dgi-fep\.mef\.gob\.pa/[^\s""'<>]{1,480}", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexTimeoutMs)]
    private static partial Regex OfficialQrUrlRegex();

    /// <summary>Inicializa una nueva instancia de <see cref="LocalPdfTextExtractor"/>.</summary>
    public LocalPdfTextExtractor(ILogger<LocalPdfTextExtractor> logger)
    {
        _logger = logger;
    }

    /// <inheritdoc />
    public PdfTextExtractionResult ExtractInvoiceFields(ValidatedFileBuffer pdfBuffer)
    {
        if (!string.Equals(pdfBuffer.MimeType, "application/pdf", StringComparison.OrdinalIgnoreCase) ||
            pdfBuffer.Bytes.Length == 0)
        {
            return new PdfTextExtractionResult();
        }

        string? extractedText = TryReadPdfTextInRam(pdfBuffer.Bytes);
        if (string.IsNullOrWhiteSpace(extractedText))
        {
            return new PdfTextExtractionResult { HasSelectableText = false, Success = false };
        }

        var fields = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);

        try
        {
            ExtractInvoiceFieldsFromText(extractedText, fields);
        }
        catch (RegexMatchTimeoutException ex)
        {
            _logger.LogWarning(ex, "Timeout controlado al analizar texto extraído de PDF nativo.");
        }

        if (fields.Count < 3)
        {
            return new PdfTextExtractionResult
            {
                HasSelectableText = true,
                Success = false,
                Fields = fields
            };
        }

        JsonElement documentElement = JsonSerializer.SerializeToElement(fields);

        return new PdfTextExtractionResult
        {
            HasSelectableText = true,
            Success = true,
            Fields = fields,
            DocumentElement = documentElement
        };
    }

    private string? TryReadPdfTextInRam(byte[] pdfBytes)
    {
        try
        {
            using var document = PdfDocument.Open(pdfBytes);
            var sb = new StringBuilder();
            int pageCount = 0;

            foreach (Page page in document.GetPages())
            {
                if (++pageCount > MaxPagesToInspect || sb.Length >= MaxExtractedTextLength)
                {
                    break;
                }

                string pageText = ContentOrderTextExtractor.GetText(page);
                if (string.IsNullOrWhiteSpace(pageText))
                {
                    pageText = page.Text;
                }

                if (string.IsNullOrWhiteSpace(pageText))
                {
                    continue;
                }

                int remaining = MaxExtractedTextLength - sb.Length;
                if (pageText.Length > remaining)
                {
                    sb.Append(pageText.AsSpan(0, remaining));
                    break;
                }

                sb.AppendLine(pageText);
            }

            return sb.ToString();
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Degradación limpia al extraer texto seleccionable de PDF.");
            return null;
        }
    }

    internal static void ExtractInvoiceFieldsFromText(string text, Dictionary<string, object?> fields)
    {
        // 1. Número de factura
        string? numeroFactura = ExtractInvoiceNumber(text);
        if (numeroFactura is not null)
        {
            fields["numeroFactura"] = numeroFactura;
        }

        // 2. RUC emisor y DV opcional
        Match rucMatch = RucEmisorRegex().Match(text);
        if (rucMatch.Success)
        {
            fields["rucEmisor"] = rucMatch.Groups["ruc"].Value.Trim().ToUpperInvariant();
            if (rucMatch.Groups["dv"].Success)
            {
                fields["dv"] = rucMatch.Groups["dv"].Value.Trim().PadLeft(2, '0');
            }
        }

        if (!fields.ContainsKey("dv"))
        {
            Match dvMatch = StandaloneDvRegex().Match(text);
            if (dvMatch.Success)
            {
                fields["dv"] = dvMatch.Groups["dv"].Value.Trim().PadLeft(2, '0');
            }
        }

        // 3. Nombre del cliente / receptor
        Match clientMatch = ClientNameRegex().Match(text);
        if (clientMatch.Success)
        {
            string cleanedClient = TrimTrailingLabels(clientMatch.Groups["val"].Value);
            if (cleanedClient.Length >= 3)
            {
                fields["nombreCliente"] = cleanedClient;
            }
        }

        // 4. Fechas (emisión y vencimiento; facturas CAFE de contado usan emisión como vencimiento si falta)
        string? fechaEmision = ExtractIsoDate(IssueDateRegex(), text);
        string? fechaVencimiento = ExtractIsoDate(DueDateRegex(), text);

        if (fechaEmision is not null)
        {
            fields["fechaEmision"] = fechaEmision;
            fields["fechaVencimiento"] = fechaVencimiento ?? fechaEmision;
        }
        else if (fechaVencimiento is not null)
        {
            fields["fechaVencimiento"] = fechaVencimiento;
        }

        // 5. Montos monetarios (subtotal, itbms, total)
        if (TryExtractDecimal(SubtotalRegex(), text, out decimal subtotal))
        {
            fields["subtotal"] = subtotal;
        }

        if (TryExtractDecimal(ItbmsRegex(), text, out decimal itbms))
        {
            fields["itbms"] = itbms;
        }

        if (TryExtractDecimal(TotalRegex(), text, out decimal total))
        {
            fields["total"] = total;
        }

        // 6. Moneda (USD / PAB)
        string? moneda = ExtractCurrency(text);
        if (moneda is not null)
        {
            fields["moneda"] = moneda;
        }

        // 7. CUFE (66 caracteres) y URL oficial DGI si aparecen impresos en el texto
        Match cufeMatch = CufeRegex().Match(text);
        if (cufeMatch.Success)
        {
            string candidateCufe = cufeMatch.Groups[1].Value.Trim().ToUpperInvariant();
            if (PanamaCufeValidator.IsValidCufe(candidateCufe))
            {
                fields["cufe"] = candidateCufe;
            }
        }

        Match qrUrlMatch = OfficialQrUrlRegex().Match(text);
        if (qrUrlMatch.Success)
        {
            string candidateUrl = qrUrlMatch.Value.Trim().TrimEnd('.', ',', ';', ')');
            if (PanamaCufeValidator.IsValidOfficialDgiQrUrl(candidateUrl, out _))
            {
                fields["qrUrl"] = candidateUrl;
            }
        }
    }

    private static string? ExtractInvoiceNumber(string text)
    {
        Match direct = DirectFacNumberRegex().Match(text);
        if (direct.Success)
        {
            return direct.Groups[1].Value.Trim().ToUpperInvariant();
        }

        Match labeled = LabeledInvoiceNumberRegex().Match(text);
        if (!labeled.Success)
        {
            return null;
        }

        string raw = labeled.Groups["val"].Value.Trim().ToUpperInvariant();
        if (raw.StartsWith("FAC-", StringComparison.Ordinal))
        {
            return raw;
        }

        string digits = new string(raw.Where(char.IsDigit).ToArray());
        if (digits.Length == 0)
        {
            return null;
        }

        // Ajustar longitud entre 4 y 10 dígitos para el formato oficial FAC-XXXX
        if (digits.Length > 10)
        {
            digits = digits[^10..];
        }

        return $"FAC-{digits.PadLeft(4, '0')}";
    }

    private static string TrimTrailingLabels(string rawClient)
    {
        string value = rawClient.Trim();
        string[] stopMarkers = ["RUC:", "R.U.C", "DV:", "Fecha:", "CUFE:", "Subtotal:", "Total:"];
        foreach (string marker in stopMarkers)
        {
            int idx = value.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
            if (idx > 0)
            {
                value = value[..idx].Trim();
            }
        }

        return value.TrimEnd('-', '|', ';', ',');
    }

    private static string? ExtractIsoDate(Regex regex, string text)
    {
        Match match = regex.Match(text);
        if (!match.Success)
        {
            return null;
        }

        string raw = match.Groups["val"].Value.Trim();
        string[] formats = ["yyyy-MM-dd", "dd/MM/yyyy", "dd-MM-yyyy"];
        if (DateOnly.TryParseExact(raw, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly parsed))
        {
            return parsed.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        return null;
    }

    private static bool TryExtractDecimal(Regex regex, string text, out decimal amount)
    {
        amount = 0m;
        Match match = regex.Match(text);
        if (!match.Success)
        {
            return false;
        }

        string cleaned = match.Groups["val"].Value.Replace(",", string.Empty, StringComparison.Ordinal).Trim();
        if (decimal.TryParse(cleaned, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal parsed))
        {
            amount = Math.Round(parsed, 2, MidpointRounding.AwayFromZero);
            return true;
        }

        return false;
    }

    private static string? ExtractCurrency(string text)
    {
        Match explicitMatch = ExplicitCurrencyRegex().Match(text);
        if (explicitMatch.Success)
        {
            return explicitMatch.Groups["val"].Value.Trim().ToUpperInvariant();
        }

        if (text.Contains("B/.", StringComparison.OrdinalIgnoreCase) ||
            text.Contains(" PAB", StringComparison.OrdinalIgnoreCase))
        {
            return "PAB";
        }

        if (text.Contains("USD", StringComparison.OrdinalIgnoreCase) || text.Contains('$'))
        {
            return "USD";
        }

        return null;
    }
}
