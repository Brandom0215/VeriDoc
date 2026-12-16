using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using SkiaSharp;
using Tesseract;
using Veridoc.API.Forensics;

namespace Veridoc.API.Extraction;

/// <summary>
/// Proveedor OCR local 100 % en memoria RAM basado en <c>Tesseract</c> + preprocesamiento <c>SkiaSharp</c>.
/// Nunca escribe archivos temporales a disco (cumplimiento Ley 81) y degrada limpiamente si falta la librería nativa.
/// </summary>
public sealed class TesseractOcrExtractionProvider : IOcrExtractionProvider, IDisposable
{
    private const int TargetMinWidth = 1000;
    private const int MaxOcrDimension = 2200;

    private readonly ILogger<TesseractOcrExtractionProvider> _logger;
    private readonly string _tessDataPath;
    private readonly string _language;
    private readonly bool _enabled;
    private readonly SemaphoreSlim _engineLock = new(1, 1);
    private TesseractEngine? _engine;
    private bool _unavailable;
    private bool _disposed;

    /// <summary>Inicializa el proveedor OCR local a partir de la sección <c>Ocr</c> de configuración.</summary>
    public TesseractOcrExtractionProvider(
        ILogger<TesseractOcrExtractionProvider> logger,
        IConfiguration? configuration = null)
    {
        _logger = logger;
        _enabled = configuration?.GetValue("Ocr:Enabled", true) ?? true;
        _language = configuration?["Ocr:Language"] ?? "spa";

        string configuredPath = configuration?["Ocr:TessDataPath"] ?? "tessdata";
        _tessDataPath = ResolveTessDataPath(configuredPath);
    }

    /// <inheritdoc />
    public bool IsConfigured =>
        _enabled &&
        !_unavailable &&
        File.Exists(Path.Combine(_tessDataPath, $"{_language}.traineddata"));

    /// <inheritdoc />
    public string ProviderName => "TesseractLocalOcr";

    /// <inheritdoc />
    public async Task<OcrExtractionResult> ExtractFieldsAsync(
        string documentType,
        ValidatedFileBuffer fileBuffer,
        CancellationToken cancellationToken = default)
    {
        if (!IsConfigured ||
            string.Equals(fileBuffer.MimeType, "application/pdf", StringComparison.OrdinalIgnoreCase))
        {
            return OcrExtractionResult.NotConfigured(ProviderName);
        }

        string? ocrText = await RecognizeTextInRamAsync(fileBuffer.Bytes, cancellationToken);
        if (string.IsNullOrWhiteSpace(ocrText))
        {
            return new OcrExtractionResult { Success = false, ProviderName = ProviderName };
        }

        Dictionary<string, object?> fields;
        if (string.Equals(documentType, "cedula_identidad", StringComparison.OrdinalIgnoreCase))
        {
            fields = CedulaTextParser.ParseFrontText(ocrText);
        }
        else if (string.Equals(documentType, "factura_comercial", StringComparison.OrdinalIgnoreCase))
        {
            fields = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
            LocalPdfTextExtractor.ExtractInvoiceFieldsFromText(ocrText, fields);
        }
        else
        {
            return new OcrExtractionResult { Success = false, ProviderName = ProviderName };
        }

        if (fields.Count < 2)
        {
            return new OcrExtractionResult { Success = false, ProviderName = ProviderName, Fields = fields };
        }

        return new OcrExtractionResult
        {
            Success = true,
            ProviderName = ProviderName,
            Fields = fields,
            DocumentElement = JsonSerializer.SerializeToElement(fields)
        };
    }

    private async Task<string?> RecognizeTextInRamAsync(byte[] imageBytes, CancellationToken cancellationToken)
    {
        byte[]? preparedPng = PrepareImageForOcr(imageBytes);
        if (preparedPng is null || preparedPng.Length == 0)
        {
            return null;
        }

        await _engineLock.WaitAsync(cancellationToken);
        try
        {
            if (_unavailable || _disposed)
            {
                return null;
            }

            if (_engine is null)
            {
                try
                {
                    _engine = new TesseractEngine(_tessDataPath, _language, EngineMode.Default);
                }
                catch (Exception ex)
                {
                    _unavailable = true;
                    _logger.LogWarning(ex, "Motor nativo Tesseract no disponible en este entorno; OCR local desactivado con degradación limpia.");
                    return null;
                }
            }

            using Pix pix = Pix.LoadFromMemory(preparedPng);
            using Page page = _engine.Process(pix, PageSegMode.Auto);
            return page.GetText();
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Degradación limpia al ejecutar OCR local en memoria.");
            return null;
        }
        finally
        {
            _engineLock.Release();
        }
    }

    private static byte[]? PrepareImageForOcr(byte[] imageBytes)
    {
        using SKBitmap? source = SKBitmap.Decode(imageBytes);
        if (source is null)
        {
            return null;
        }

        double scale = 1.0;
        int maxDim = Math.Max(source.Width, source.Height);
        if (source.Width < TargetMinWidth)
        {
            scale = Math.Min(2.0, (double)TargetMinWidth / source.Width);
        }
        else if (maxDim > MaxOcrDimension)
        {
            scale = (double)MaxOcrDimension / maxDim;
        }

        int targetW = Math.Max(1, (int)Math.Round(source.Width * scale));
        int targetH = Math.Max(1, (int)Math.Round(source.Height * scale));

        using var surface = SKSurface.Create(new SKImageInfo(targetW, targetH, SKColorType.Bgra8888, SKAlphaType.Opaque));
        if (surface is null)
        {
            return imageBytes;
        }

        SKCanvas canvas = surface.Canvas;
        canvas.Clear(SKColors.White);

        // Escala de grises con leve aumento de contraste para mejorar precisión de Tesseract
        using var paint = new SKPaint
        {
            ColorFilter = SKColorFilter.CreateColorMatrix(
            [
                0.36f, 0.70f, 0.14f, 0, -20f / 255f,
                0.36f, 0.70f, 0.14f, 0, -20f / 255f,
                0.36f, 0.70f, 0.14f, 0, -20f / 255f,
                0,     0,     0,     1, 0
            ])
        };

        using SKImage srcImage = SKImage.FromBitmap(source);
        canvas.DrawImage(srcImage, new SKRect(0, 0, targetW, targetH), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None), paint);
        using SKImage snapshot = surface.Snapshot();
        using SKData encoded = snapshot.Encode(SKEncodedImageFormat.Png, 100);
        return encoded.ToArray();
    }

    private static string ResolveTessDataPath(string configuredPath)
    {
        if (Path.IsPathRooted(configuredPath))
        {
            return configuredPath;
        }

        string baseCandidate = Path.Combine(AppContext.BaseDirectory, configuredPath);
        return Directory.Exists(baseCandidate) ? baseCandidate : Path.GetFullPath(configuredPath);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _engine?.Dispose();
        _engineLock.Dispose();
    }
}
