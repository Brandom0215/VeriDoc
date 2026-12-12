using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using SkiaSharp;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;
using Veridoc.API.DTOs;
using Veridoc.API.Extraction;
using Veridoc.API.Feedback;

namespace Veridoc.API.Forensics;

/// <summary>
/// Contrato para inspeccionar en memoria si un archivo adjunto (imagen o PDF) corresponde realmente
/// al tipo documental declarado (<c>cedula_identidad</c> o <c>factura_comercial</c>).
/// </summary>
public interface IDocumentRelevanceInspector
{
    /// <summary>
    /// Evalúa si los archivos adjuntos contienen señales visuales o textuales compatibles con el tipo de documento esperado.
    /// </summary>
    DocumentRelevanceOutcome Inspect(
        string documentType,
        ValidatedFileBuffer primaryBuffer,
        ValidatedFileBuffer? backBuffer,
        DocumentExtractionResult extractionResult,
        bool wasAutoExtracted);
}

/// <summary>
/// Resultado del análisis de relevancia documental en memoria RAM.
/// </summary>
public sealed class DocumentRelevanceOutcome
{
    /// <summary>Errores detectados cuando el archivo no guarda relación con una cédula o factura.</summary>
    public List<ValidationErrorDto> Errors { get; init; } = new();

    /// <summary>Incremento de puntaje de riesgo cuando se detecta un archivo no relacionado.</summary>
    public int RiskScoreIncrement { get; init; }
}

/// <summary>
/// Inspector determinista en RAM (sin llamadas externas) que rechaza imágenes o PDFs que no parecen corresponder
/// a una Cédula de Identidad ni a una Factura Comercial (p. ej., fotos personales, paisajes, memes, capturas ajenas,
/// PDFs en blanco, documentos de texto no fiscales o cruces entre factura y cédula).
/// </summary>
public sealed partial class DocumentRelevanceInspector : IDocumentRelevanceInspector
{
    private const int MaxPdfPagesToInspect = 3;
    private const int MaxPdfTextChars = 32_768;
    private const int MinReadableImageWidth = 200;
    private const int MinReadableImageHeight = 120;
    private const int AnalysisMaxDimension = 320;
    private const int RegexTimeoutMs = 250;

    private static readonly string[] InvoiceKeywords =
    [
        "factura",
        "ruc",
        "r.u.c",
        "itbms",
        "subtotal",
        "total",
        "cufe",
        "dgi",
        "dgi-fep",
        "comprobante",
        "fiscal",
        "emisor",
        "receptor",
        "cliente",
        "vencimiento",
        "balboa",
        "usd",
        "pab",
        "cafe",
        "b/.",
        "fac-",
        "impuesto",
        "monto",
        "precio",
        "cantidad",
        "venta",
        "recibo",
        "pago"
    ];

    private static readonly string[] CedulaKeywords =
    [
        "cedula",
        "tribunal electoral",
        "republica de panama",
        "nacionalidad",
        "nacimiento",
        "expedicion",
        "expiracion",
        "sexo",
        "nombre",
        "apellido",
        "identidad",
        "panamena",
        "panameno",
        "tipo de sangre",
        "lugar de nacimiento",
        "idpan"
    ];

    [GeneratedRegex(@"\b(?:(?:[1-9]|1[0-3])(?:-(?:av|pi))?-\d{1,5}-\d{1,6}|(?:pe|e|n)-\d{1,5}-\d{1,6})\b", RegexOptions.CultureInvariant, RegexTimeoutMs)]
    private static partial Regex CedulaPatternRegex();

    [GeneratedRegex(@"\bfe\d{2}[0-9a-z]{62}\b", RegexOptions.CultureInvariant, RegexTimeoutMs)]
    private static partial Regex CufePatternRegex();

    private readonly ILogger<DocumentRelevanceInspector> _logger;
    private readonly bool _enabled;

    /// <summary>Inicializa una nueva instancia de <see cref="DocumentRelevanceInspector"/>.</summary>
    public DocumentRelevanceInspector(
        ILogger<DocumentRelevanceInspector> logger,
        IConfiguration? configuration = null,
        bool? forceEnabled = null)
    {
        _logger = logger;
        _enabled = forceEnabled ?? (configuration?.GetValue("DocumentRelevance:Enabled", false) ?? false);
    }

    /// <inheritdoc />
    public DocumentRelevanceOutcome Inspect(
        string documentType,
        ValidatedFileBuffer primaryBuffer,
        ValidatedFileBuffer? backBuffer,
        DocumentExtractionResult extractionResult,
        bool wasAutoExtracted)
    {
        if (!_enabled)
        {
            return new DocumentRelevanceOutcome();
        }

        var errors = new List<ValidationErrorDto>();
        int riskIncrement = 0;

        bool isInvoice = string.Equals(documentType, "factura_comercial", StringComparison.OrdinalIgnoreCase);
        bool isCedula = string.Equals(documentType, "cedula_identidad", StringComparison.OrdinalIgnoreCase);

        if (!isInvoice && !isCedula)
        {
            return new DocumentRelevanceOutcome();
        }

        // 1. Verificación cruzada inmediata si se decodificó QR de factura o QR/MRZ de cédula
        if (extractionResult.InvoiceQr is not null)
        {
            if (isCedula)
            {
                errors.Add(new ValidationErrorDto
                {
                    Field = $"{primaryBuffer.FieldName}.content",
                    Code = FeedbackCodes.UnrelatedDocumentContent,
                    Message = "El archivo adjunto contiene un código QR de factura y no corresponde a una cédula de identidad."
                });
                return new DocumentRelevanceOutcome { Errors = errors, RiskScoreIncrement = 75 };
            }

            // QR oficial/SFEP coincide con factura_comercial
            return new DocumentRelevanceOutcome();
        }

        if (extractionResult.IdentityBack is not null)
        {
            if (isInvoice)
            {
                errors.Add(new ValidationErrorDto
                {
                    Field = $"{primaryBuffer.FieldName}.content",
                    Code = FeedbackCodes.UnrelatedDocumentContent,
                    Message = "El archivo adjunto contiene datos de una cédula y no corresponde a una factura comercial."
                });
                return new DocumentRelevanceOutcome { Errors = errors, RiskScoreIncrement = 75 };
            }

            // Si solo se subió reverso con QR/MRZ válido, o si el anverso aún debe revisarse
            if (backBuffer is null)
            {
                return new DocumentRelevanceOutcome();
            }
        }

        // 2. Si el PDF nativo ya extrajo exitosamente campos fiscales de factura, es relevante
        if (isInvoice && wasAutoExtracted)
        {
            return new DocumentRelevanceOutcome();
        }

        // 3. Inspeccionar archivo principal
        ValidationErrorDto? primaryError = InspectSingleBuffer(documentType, primaryBuffer);
        if (primaryError is not null)
        {
            errors.Add(primaryError);
            riskIncrement += 75;
        }

        // 4. Inspeccionar reverso si existe y no trajo QR/MRZ de cédula ya validado
        if (backBuffer is not null && extractionResult.IdentityBack is null)
        {
            ValidationErrorDto? backError = InspectSingleBuffer(documentType, backBuffer);
            if (backError is not null)
            {
                errors.Add(backError);
                riskIncrement += 75;
            }
        }

        return new DocumentRelevanceOutcome
        {
            Errors = errors,
            RiskScoreIncrement = Math.Min(riskIncrement, 80)
        };
    }

    private ValidationErrorDto? InspectSingleBuffer(string documentType, ValidatedFileBuffer buffer)
    {
        if (string.Equals(buffer.MimeType, "application/pdf", StringComparison.OrdinalIgnoreCase))
        {
            return InspectPdfRelevance(documentType, buffer);
        }

        return InspectImageRelevance(documentType, buffer.Bytes, buffer.FieldName);
    }

    private ValidationErrorDto? InspectPdfRelevance(string documentType, ValidatedFileBuffer buffer)
    {
        bool isInvoice = string.Equals(documentType, "factura_comercial", StringComparison.OrdinalIgnoreCase);

        try
        {
            using var document = PdfDocument.Open(buffer.Bytes);
            var sb = new StringBuilder();
            byte[]? largestEmbeddedImage = null;
            int largestImagePixelArea = 0;

            int pageIndex = 0;
            foreach (Page page in document.GetPages())
            {
                if (++pageIndex > MaxPdfPagesToInspect)
                {
                    break;
                }

                if (sb.Length < MaxPdfTextChars)
                {
                    string pageText = ContentOrderTextExtractor.GetText(page);
                    if (string.IsNullOrWhiteSpace(pageText))
                    {
                        pageText = page.Text;
                    }

                    if (!string.IsNullOrWhiteSpace(pageText))
                    {
                        int remaining = MaxPdfTextChars - sb.Length;
                        sb.AppendLine(pageText.Length > remaining ? pageText[..remaining] : pageText);
                    }
                }

                if (pageIndex == 1)
                {
                    foreach (IPdfImage pdfImage in page.GetImages())
                    {
                        int area = pdfImage.WidthInSamples * pdfImage.HeightInSamples;
                        if (area <= largestImagePixelArea)
                        {
                            continue;
                        }

                        if (TryExtractPdfImageBytes(pdfImage, out byte[]? imgBytes) && imgBytes is not null)
                        {
                            largestEmbeddedImage = imgBytes;
                            largestImagePixelArea = area;
                        }
                    }
                }
            }

            string extractedText = sb.ToString().Trim();
            if (extractedText.Length >= 15)
            {
                return EvaluatePdfTextSignals(isInvoice, extractedText, buffer.FieldName);
            }

            // PDF sin texto seleccionable: si tiene imagen escaneada embebida, la evaluamos visualmente
            if (largestEmbeddedImage is not null)
            {
                return InspectImageRelevance(documentType, largestEmbeddedImage, buffer.FieldName);
            }

            // PDF completamente en blanco (sin texto ni imágenes)
            return new ValidationErrorDto
            {
                Field = $"{buffer.FieldName}.content",
                Code = FeedbackCodes.UnrelatedDocumentContent,
                Message = isInvoice
                    ? "El PDF adjunto está en blanco o no contiene información visible de una factura comercial."
                    : "El PDF adjunto está en blanco o no contiene información visible de una cédula de identidad."
            };
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "No fue posible analizar relevancia de contenido del PDF.");
            return null;
        }
    }

    private static ValidationErrorDto? EvaluatePdfTextSignals(bool isInvoice, string rawText, string fieldName)
    {
        string normalized = RemoveDiacriticsAndLower(rawText);

        int invoiceScore = CountDistinctKeywords(normalized, InvoiceKeywords);
        if (CufePatternRegex().IsMatch(normalized))
        {
            invoiceScore += 2;
        }

        int cedulaScore = CountDistinctKeywords(normalized, CedulaKeywords);
        if (CedulaPatternRegex().IsMatch(normalized))
        {
            cedulaScore += 1;
        }

        if (isInvoice)
        {
            if (cedulaScore >= 2 && invoiceScore < 2)
            {
                return new ValidationErrorDto
                {
                    Field = $"{fieldName}.content",
                    Code = FeedbackCodes.UnrelatedDocumentContent,
                    Message = "El PDF adjunto parece corresponder a una cédula de identidad y no a una factura comercial."
                };
            }

            if (invoiceScore < 2)
            {
                return new ValidationErrorDto
                {
                    Field = $"{fieldName}.content",
                    Code = FeedbackCodes.UnrelatedDocumentContent,
                    Message = "El PDF adjunto no contiene indicadores de una factura comercial válida."
                };
            }

            return null;
        }

        // Cédula de identidad
        if (invoiceScore >= 2 && cedulaScore < 2)
        {
            return new ValidationErrorDto
            {
                Field = $"{fieldName}.content",
                Code = FeedbackCodes.UnrelatedDocumentContent,
                Message = "El PDF adjunto parece corresponder a una factura comercial y no a una cédula de identidad."
            };
        }

        if (cedulaScore < 2)
        {
            return new ValidationErrorDto
            {
                Field = $"{fieldName}.content",
                Code = FeedbackCodes.UnrelatedDocumentContent,
                Message = "El PDF adjunto no contiene indicadores de una cédula de identidad válida."
            };
        }

        return null;
    }

    private ValidationErrorDto? InspectImageRelevance(string documentType, byte[] imageBytes, string fieldName)
    {
        bool isInvoice = string.Equals(documentType, "factura_comercial", StringComparison.OrdinalIgnoreCase);

        try
        {
            using SKBitmap? decoded = SKBitmap.Decode(imageBytes);
            if (decoded is null)
            {
                return null;
            }

            if (decoded.Width < MinReadableImageWidth || decoded.Height < MinReadableImageHeight)
            {
                return new ValidationErrorDto
                {
                    Field = $"{fieldName}.content",
                    Code = FeedbackCodes.UnrelatedDocumentContent,
                    Message = isInvoice
                        ? "La imagen es demasiado pequeña para corresponder a una factura comercial legible."
                        : "La imagen es demasiado pequeña para corresponder a una cédula de identidad legible."
                };
            }

            double aspectRatio = (double)decoded.Width / decoded.Height;
            if ((isInvoice && (aspectRatio < 0.22 || aspectRatio > 2.40)) ||
                (!isInvoice && (aspectRatio < 0.40 || aspectRatio > 2.60)))
            {
                return new ValidationErrorDto
                {
                    Field = $"{fieldName}.content",
                    Code = FeedbackCodes.UnrelatedDocumentContent,
                    Message = isInvoice
                        ? "Las proporciones de la imagen no corresponden a una factura comercial."
                        : "Las proporciones de la imagen no corresponden a una cédula de identidad."
                };
            }

            // Redimensionar copia en RAM para análisis visual determinista rápido (<15 ms)
            SKBitmap working = decoded;
            SKBitmap? resizedOwner = null;
            int maxDim = Math.Max(decoded.Width, decoded.Height);
            if (maxDim > AnalysisMaxDimension)
            {
                double scale = (double)AnalysisMaxDimension / maxDim;
                int targetW = Math.Max(64, (int)Math.Round(decoded.Width * scale));
                int targetH = Math.Max(64, (int)Math.Round(decoded.Height * scale));
                var targetInfo = new SKImageInfo(targetW, targetH, SKColorType.Bgra8888, SKAlphaType.Premul);
                resizedOwner = decoded.Resize(targetInfo, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None));
                if (resizedOwner is not null)
                {
                    working = resizedOwner;
                }
            }

            try
            {
                SKColor[] pixels = working.Pixels;

                // Evaluar imagen completa y recorte central (65%) para tolerar documentos fotografiados sobre una mesa
                VisualMetrics fullMetrics = ComputeVisualMetrics(pixels, working.Width, working.Height, 0, 0, working.Width, working.Height, isInvoice);
                int marginX = (int)(working.Width * 0.175);
                int marginY = (int)(working.Height * 0.175);
                VisualMetrics centerMetrics = ComputeVisualMetrics(
                    pixels,
                    working.Width,
                    working.Height,
                    marginX,
                    marginY,
                    Math.Max(32, working.Width - (marginX * 2)),
                    Math.Max(32, working.Height - (marginY * 2)),
                    isInvoice);

                bool looksLikeDocument = MatchesDocumentProfile(fullMetrics, isInvoice) ||
                                         MatchesDocumentProfile(centerMetrics, isInvoice);

                if (!looksLikeDocument)
                {
                    return new ValidationErrorDto
                    {
                        Field = $"{fieldName}.content",
                        Code = FeedbackCodes.UnrelatedDocumentContent,
                        Message = isInvoice
                            ? "La imagen adjunta no parece corresponder a una factura comercial. Sube una foto o escaneo legible de la factura."
                            : "La imagen adjunta no parece corresponder a una cédula de identidad. Sube una foto o escaneo legible del documento."
                    };
                }

                return null;
            }
            finally
            {
                resizedOwner?.Dispose();
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "No fue posible analizar relevancia visual de la imagen.");
            return null;
        }
    }

    private static VisualMetrics ComputeVisualMetrics(
        SKColor[] pixels,
        int imageWidth,
        int imageHeight,
        int startX,
        int startY,
        int width,
        int height,
        bool isInvoice)
    {
        int endX = Math.Min(imageWidth, startX + width);
        int endY = Math.Min(imageHeight, startY + height);
        int regionW = Math.Max(1, endX - startX);
        int regionH = Math.Max(1, endY - startY);

        double lightLumThreshold = isInvoice ? 165.0 : 140.0;
        double lightSatThreshold = isInvoice ? 0.25 : 0.38;

        long totalPixels = (long)regionW * regionH;
        long lightNeutralPixels = 0;
        long highSatPixels = 0;
        long inkTransitions = 0;
        long totalHorizontalPairs = 0;
        int textLikeRows = 0;
        double luminanceSum = 0;

        double[] rowLum = new double[regionW];
        double[] rowSat = new double[regionW];

        for (int y = startY; y < endY; y++)
        {
            int rowOffset = y * imageWidth;
            for (int x = startX; x < endX; x++)
            {
                SKColor px = pixels[rowOffset + x];
                double r = px.Red / 255.0;
                double g = px.Green / 255.0;
                double b = px.Blue / 255.0;

                double maxC = Math.Max(r, Math.Max(g, b));
                double minC = Math.Min(r, Math.Min(g, b));
                double sat = maxC > 0.0001 ? (maxC - minC) / maxC : 0.0;
                double lum = (0.299 * px.Red) + (0.587 * px.Green) + (0.114 * px.Blue);

                int idx = x - startX;
                rowLum[idx] = lum;
                rowSat[idx] = sat;
                luminanceSum += lum;

                if (lum >= lightLumThreshold && sat <= lightSatThreshold)
                {
                    lightNeutralPixels++;
                }

                if (sat > 0.45 && lum > 35.0 && lum < 230.0)
                {
                    highSatPixels++;
                }
            }

            int rowInkEdges = 0;
            for (int i = 2; i < regionW; i++)
            {
                totalHorizontalPairs++;
                double l1 = rowLum[i - 2];
                double l2 = rowLum[i];
                if (Math.Abs(l2 - l1) < 45.0)
                {
                    continue;
                }

                bool firstIsLight = l1 >= l2;
                double brightLum = firstIsLight ? l1 : l2;
                double darkLum = firstIsLight ? l2 : l1;
                double brightSat = firstIsLight ? rowSat[i - 2] : rowSat[i];
                double darkSat = firstIsLight ? rowSat[i] : rowSat[i - 2];

                // Transición típica de tinta oscura impresa sobre fondo claro de documento/papel
                if (brightLum >= 145.0 && darkLum <= 120.0 && brightSat <= 0.38 && darkSat <= 0.45)
                {
                    inkTransitions++;
                    rowInkEdges++;
                }
            }

            if (rowInkEdges >= 3)
            {
                textLikeRows++;
            }
        }

        return new VisualMetrics(
            LightNeutralRatio: (double)lightNeutralPixels / totalPixels,
            HighSaturationRatio: (double)highSatPixels / totalPixels,
            InkEdgeRatio: totalHorizontalPairs > 0 ? (double)inkTransitions / totalHorizontalPairs : 0.0,
            TextRowRatio: (double)textLikeRows / regionH,
            MeanLuminance: luminanceSum / totalPixels);
    }

    private static bool MatchesDocumentProfile(VisualMetrics m, bool isInvoice)
    {
        if (isInvoice)
        {
            return m.LightNeutralRatio >= 0.35 &&
                   m.HighSaturationRatio <= 0.25 &&
                   m.InkEdgeRatio >= 0.008 &&
                   m.TextRowRatio >= 0.08 &&
                   m.MeanLuminance >= 100.0;
        }

        // Cédula de identidad (tarjeta con fondo pastel/claro, texto oscuro y foto pequeña)
        return m.LightNeutralRatio >= 0.18 &&
               m.HighSaturationRatio <= 0.42 &&
               m.InkEdgeRatio >= 0.006 &&
               m.TextRowRatio >= 0.06 &&
               m.MeanLuminance >= 80.0;
    }

    private static bool TryExtractPdfImageBytes(IPdfImage pdfImage, out byte[]? bytes)
    {
        bytes = null;
        try
        {
            if (pdfImage.TryGetPng(out byte[]? pngBytes) && pngBytes is { Length: > 0 })
            {
                bytes = pngBytes;
                return true;
            }

            byte[] raw = pdfImage.RawBytes.ToArray();
            if (MagicBytesValidator.TryDetectMimeType(raw, out string? detectedMime) &&
                (detectedMime == "image/jpeg" || detectedMime == "image/png"))
            {
                bytes = raw;
                return true;
            }
        }
        catch
        {
            // Ignorar imágenes con filtros no soportados
        }

        return false;
    }

    private static int CountDistinctKeywords(string normalizedText, string[] keywords)
    {
        int count = 0;
        foreach (string keyword in keywords)
        {
            if (normalizedText.Contains(keyword, StringComparison.Ordinal))
            {
                count++;
            }
        }

        return count;
    }

    private static string RemoveDiacriticsAndLower(string input)
    {
        string normalized = input.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(normalized.Length);
        foreach (char c in normalized)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
            {
                sb.Append(char.ToLowerInvariant(c));
            }
        }

        return sb.ToString().Normalize(NormalizationForm.FormC);
    }

    private sealed record VisualMetrics(
        double LightNeutralRatio,
        double HighSaturationRatio,
        double InkEdgeRatio,
        double TextRowRatio,
        double MeanLuminance);
}
