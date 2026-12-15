using System.Text.Json;
using Microsoft.Extensions.Logging;
using SkiaSharp;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using Veridoc.API.DTOs;
using Veridoc.API.Forensics;
using Veridoc.API.Validators;
using ZXing;
using ZXing.Common;
using ZXing.SkiaSharp;

namespace Veridoc.API.Extraction;

/// <summary>
/// Implementación en memoria RAM de <see cref="IQrAndMrzExtractorService"/> basada en
/// <c>ZXing.Net.Bindings.SkiaSharp</c> y <c>PdfPig</c>.
/// Aplica límites anti-DoS, nunca registra PII en logs y degrada limpiamente ante imágenes borrosas.
/// </summary>
public sealed class QrAndMrzExtractorService : IQrAndMrzExtractorService
{
    private const int MaxQrPayloadLength = 4096;
    private const int MaxDecodeDimension = 1800;
    private const int MaxPdfPagesToInspect = 5;
    private const int MaxPdfImagesToInspect = 10;
    private const int MaxEmbeddedImageDimension = 8000;
    private const long MaxEmbeddedImagePixels = 32_000_000;

    private static readonly BarcodeFormat[] QrOnlyFormats = [BarcodeFormat.QR_CODE];
    private static readonly BarcodeFormat[] IdentityBarcodeFormats = [BarcodeFormat.QR_CODE, BarcodeFormat.PDF_417];
    private readonly ILogger<QrAndMrzExtractorService> _logger;

    /// <summary>Inicializa una nueva instancia de <see cref="QrAndMrzExtractorService"/>.</summary>
    public QrAndMrzExtractorService(ILogger<QrAndMrzExtractorService> logger)
    {
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<DocumentExtractionResult> ExtractAsync(
        string documentType,
        ValidatedFileBuffer? primaryBuffer,
        ValidatedFileBuffer? backBuffer,
        JsonElement? declaredDocument,
        CancellationToken cancellationToken = default)
    {
        if (string.Equals(documentType, "factura_comercial", StringComparison.OrdinalIgnoreCase))
        {
            return await ExtractInvoiceAsync(primaryBuffer, backBuffer, declaredDocument, cancellationToken);
        }

        if (string.Equals(documentType, "cedula_identidad", StringComparison.OrdinalIgnoreCase))
        {
            return await ExtractIdentityAsync(primaryBuffer, backBuffer, declaredDocument, cancellationToken);
        }

        return new DocumentExtractionResult();
    }

    private async Task<DocumentExtractionResult> ExtractInvoiceAsync(
        ValidatedFileBuffer? primaryBuffer,
        ValidatedFileBuffer? backBuffer,
        JsonElement? declaredDocument,
        CancellationToken cancellationToken)
    {
        var warnings = new List<ValidationWarningDto>();
        ValidatedFileBuffer[] buffers = CollectNonNull(primaryBuffer, backBuffer);

        if (buffers.Length == 0)
        {
            return new DocumentExtractionResult();
        }

        bool sawAnyQrPayload = false;

        foreach (ValidatedFileBuffer buffer in buffers)
        {
            cancellationToken.ThrowIfCancellationRequested();

            List<string> qrPayloads = await ExtractQrPayloadsFromBufferAsync(buffer, QrOnlyFormats, cancellationToken);
            foreach (string payload in qrPayloads)
            {
                sawAnyQrPayload = true;
                if (QrPayloadParser.TryParseInvoiceQr(payload, out InvoiceQrData? parsed) && parsed is not null)
                {
                    return new DocumentExtractionResult
                    {
                        QrDecoded = true,
                        MrzDecoded = false,
                        InvoiceQr = parsed,
                        Warnings = warnings
                    };
                }
            }
        }

        // Solo advertir cuando se esperaba un QR SFEP (se declaró CUFE/qrUrl) o se leyó un QR no reconocible
        bool expectsSfepQr = declaredDocument.HasValue &&
            declaredDocument.Value.ValueKind == JsonValueKind.Object &&
            (JsonElementHelper.TryGetNonEmptyString(declaredDocument.Value, "cufe", out _, out _) ||
             JsonElementHelper.TryGetNonEmptyString(declaredDocument.Value, "qrUrl", out _, out _));

        if (expectsSfepQr || sawAnyQrPayload)
        {
            warnings.Add(new ValidationWarningDto
            {
                Field = "file.qr",
                Code = "QR_NOT_DETECTED",
                Severity = "Info",
                Message = "No se pudo decodificar un código QR SFEP legible en el archivo adjunto."
            });
        }

        return new DocumentExtractionResult
        {
            QrDecoded = false,
            MrzDecoded = false,
            Warnings = warnings
        };
    }

    private async Task<DocumentExtractionResult> ExtractIdentityAsync(
        ValidatedFileBuffer? primaryBuffer,
        ValidatedFileBuffer? backBuffer,
        JsonElement? declaredDocument,
        CancellationToken cancellationToken)
    {
        var warnings = new List<ValidationWarningDto>();
        bool qrDecoded = false;
        bool mrzDecoded = false;
        IdentityBackData? qrIdentity = null;
        MrzTd1Data? mrzData = null;

        // 1. Revisar si el JSON incluye campo opcional 'mrz' (3 líneas TD1)
        if (declaredDocument.HasValue &&
            declaredDocument.Value.ValueKind == JsonValueKind.Object &&
            JsonElementHelper.TryGetNonEmptyString(declaredDocument.Value, "mrz", out string? rawMrz, out _, maxLength: 512) &&
            MrzTd1Parser.TryParse(rawMrz, out MrzTd1Data? parsedJsonMrz) &&
            parsedJsonMrz is not null)
        {
            mrzDecoded = true;
            mrzData = parsedJsonMrz;
        }

        // 2. Priorizar el reverso (backFile) donde suelen ubicarse el QR/PDF417 y el bloque MRZ
        ValidatedFileBuffer[] buffers = CollectNonNull(backBuffer, primaryBuffer);
        foreach (ValidatedFileBuffer buffer in buffers)
        {
            cancellationToken.ThrowIfCancellationRequested();

            List<string> qrPayloads = await ExtractQrPayloadsFromBufferAsync(buffer, IdentityBarcodeFormats, cancellationToken);
            foreach (string payload in qrPayloads)
            {
                qrDecoded = true;

                if (QrPayloadParser.TryParseIdentityQr(payload, out IdentityBackData? parsedIdentity) &&
                    parsedIdentity is not null)
                {
                    qrIdentity ??= parsedIdentity;
                    if (parsedIdentity.MrzData is not null)
                    {
                        mrzDecoded = true;
                        mrzData ??= parsedIdentity.MrzData;
                    }
                }
            }

            // Si es PDF con texto seleccionable, intentar extraer bloque MRZ TD1 del texto
            if (mrzData is null &&
                string.Equals(buffer.MimeType, "application/pdf", StringComparison.OrdinalIgnoreCase) &&
                TryExtractMrzFromPdfText(buffer.Bytes, out MrzTd1Data? pdfMrz) &&
                pdfMrz is not null)
            {
                mrzDecoded = true;
                mrzData = pdfMrz;
            }

            if (qrIdentity is not null && mrzData is not null)
            {
                break;
            }
        }

        IdentityBackData? consolidated = ConsolidateIdentityBack(qrIdentity, mrzData, qrDecoded);

        // Solo advertir si el usuario adjuntó reverso (ranura QR/MRZ) y no se pudo leer ningún código
        if (backBuffer is not null && !qrDecoded && !mrzDecoded)
        {
            warnings.Add(new ValidationWarningDto
            {
                Field = "backFile.qr",
                Code = "QR_OR_MRZ_NOT_DETECTED",
                Severity = "Info",
                Message = "No se detectó un código QR ni una zona MRZ TD1 legible en el reverso adjunto."
            });
        }

        return new DocumentExtractionResult
        {
            QrDecoded = qrDecoded,
            MrzDecoded = mrzDecoded,
            IdentityBack = consolidated,
            Warnings = warnings
        };
    }

    private async Task<List<string>> ExtractQrPayloadsFromBufferAsync(
        ValidatedFileBuffer buffer,
        BarcodeFormat[] formats,
        CancellationToken cancellationToken)
    {
        if (string.Equals(buffer.MimeType, "application/pdf", StringComparison.OrdinalIgnoreCase))
        {
            return await ExtractQrPayloadsFromPdfAsync(buffer.Bytes, formats, cancellationToken);
        }

        string? payload = await TryDecodeQrFromImageBytesAsync(buffer.Bytes, formats, cancellationToken);
        return payload is not null ? [payload] : [];
    }

    private async Task<List<string>> ExtractQrPayloadsFromPdfAsync(
        byte[] pdfBytes,
        BarcodeFormat[] formats,
        CancellationToken cancellationToken)
    {
        var payloads = new List<string>();

        try
        {
            using var document = PdfDocument.Open(pdfBytes);
            int inspectedPages = 0;
            int inspectedImages = 0;

            foreach (Page page in document.GetPages())
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (++inspectedPages > MaxPdfPagesToInspect || inspectedImages >= MaxPdfImagesToInspect)
                {
                    break;
                }

                foreach (IPdfImage pdfImage in page.GetImages())
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (++inspectedImages > MaxPdfImagesToInspect)
                    {
                        break;
                    }

                    long pixels = (long)pdfImage.WidthInSamples * pdfImage.HeightInSamples;
                    if (pdfImage.WidthInSamples <= 0 || pdfImage.HeightInSamples <= 0 ||
                        pdfImage.WidthInSamples > MaxEmbeddedImageDimension ||
                        pdfImage.HeightInSamples > MaxEmbeddedImageDimension ||
                        pixels > MaxEmbeddedImagePixels)
                    {
                        continue;
                    }

                    byte[]? imageBytes = TryGetEmbeddedImageBytes(pdfImage);
                    if (imageBytes is null || imageBytes.Length == 0)
                    {
                        continue;
                    }

                    string? decoded = await TryDecodeQrFromImageBytesAsync(imageBytes, formats, cancellationToken);
                    if (decoded is not null)
                    {
                        payloads.Add(decoded);
                        return payloads;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Degradación limpia al inspeccionar imágenes QR dentro de PDF.");
        }

        return payloads;
    }

    private bool TryExtractMrzFromPdfText(byte[] pdfBytes, out MrzTd1Data? mrzData)
    {
        mrzData = null;

        try
        {
            using var document = PdfDocument.Open(pdfBytes);
            int inspectedPages = 0;

            foreach (Page page in document.GetPages())
            {
                if (++inspectedPages > MaxPdfPagesToInspect)
                {
                    break;
                }

                if (MrzTd1Parser.TryParse(page.Text, out MrzTd1Data? parsed) && parsed is not null)
                {
                    mrzData = parsed;
                    return true;
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Degradación limpia al buscar texto MRZ en PDF.");
        }

        return false;
    }

    private Task<string?> TryDecodeQrFromImageBytesAsync(
        byte[] imageBytes,
        BarcodeFormat[] formats,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            using SKBitmap? decoded = SKBitmap.Decode(imageBytes);
            if (decoded is null)
            {
                return Task.FromResult<string?>(null);
            }

            SKBitmap working = decoded;
            SKBitmap? resizedOwner = null;

            // Redimensionar imágenes muy grandes para mantener baja latencia y evitar picos de CPU
            if (decoded.Width > MaxDecodeDimension || decoded.Height > MaxDecodeDimension)
            {
                double scale = Math.Min(
                    (double)MaxDecodeDimension / decoded.Width,
                    (double)MaxDecodeDimension / decoded.Height);

                int targetW = Math.Max(1, (int)Math.Round(decoded.Width * scale));
                int targetH = Math.Max(1, (int)Math.Round(decoded.Height * scale));
                var targetInfo = new SKImageInfo(targetW, targetH, SKColorType.Bgra8888, SKAlphaType.Premul);
                resizedOwner = decoded.Resize(targetInfo, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None));
                if (resizedOwner is not null)
                {
                    working = resizedOwner;
                }
            }

            try
            {
                // Pasada rápida
                string? fastResult = DecodeWithOptions(working, formats, tryHarder: false, tryInverted: false);
                if (fastResult is not null)
                {
                    return Task.FromResult<string?>(fastResult);
                }

                // Segunda pasada más tolerante para fotos inclinadas o con bajo contraste
                return Task.FromResult(DecodeWithOptions(working, formats, tryHarder: true, tryInverted: true));
            }
            finally
            {
                resizedOwner?.Dispose();
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Degradación limpia al decodificar QR desde imagen en memoria.");
            return Task.FromResult<string?>(null);
        }
    }

    private static string? DecodeWithOptions(SKBitmap image, BarcodeFormat[] formats, bool tryHarder, bool tryInverted)
    {
        var reader = new BarcodeReader
        {
            AutoRotate = tryHarder,
            Options = new DecodingOptions
            {
                PossibleFormats = formats,
                TryHarder = tryHarder,
                TryInverted = tryInverted
            }
        };

        Result? result = reader.Decode(image);
        if (result is null || string.IsNullOrWhiteSpace(result.Text))
        {
            return null;
        }

        string text = result.Text.Trim();
        return text.Length <= MaxQrPayloadLength ? text : null;
    }

    private static byte[]? TryGetEmbeddedImageBytes(IPdfImage pdfImage)
    {
        if (pdfImage.TryGetPng(out byte[]? pngBytes) && pngBytes is { Length: > 0 })
        {
            return pngBytes;
        }

        ReadOnlySpan<byte> raw = pdfImage.RawBytes;
        if (raw.Length >= 4 && MagicBytesValidator.TryDetectMimeType(raw, out _))
        {
            return raw.ToArray();
        }

        return null;
    }

    private static IdentityBackData? ConsolidateIdentityBack(
        IdentityBackData? qrIdentity,
        MrzTd1Data? mrzData,
        bool qrDecoded)
    {
        if (qrIdentity is null && mrzData is null)
        {
            return null;
        }

        if (mrzData is not null && qrIdentity is null)
        {
            return QrPayloadParser.BuildIdentityFromMrz(mrzData, qrDecoded ? "QR+MRZ" : "MRZ");
        }

        if (qrIdentity is not null && mrzData is null)
        {
            return qrIdentity;
        }

        IdentityBackData fromMrz = QrPayloadParser.BuildIdentityFromMrz(mrzData!, "QR+MRZ");
        return QrPayloadParser.MergeIdentityData(qrIdentity! with { Source = "QR+MRZ", MrzData = mrzData }, fromMrz);
    }

    private static ValidatedFileBuffer[] CollectNonNull(ValidatedFileBuffer? first, ValidatedFileBuffer? second)
    {
        if (first is not null && second is not null)
        {
            return [first, second];
        }

        if (first is not null)
        {
            return [first];
        }

        return second is not null ? [second] : [];
    }
}
