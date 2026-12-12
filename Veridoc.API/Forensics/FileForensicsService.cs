using System.Numerics;
using System.Text;
using MetadataExtractor;
using Microsoft.AspNetCore.Http;
using SkiaSharp;
using UglyToad.PdfPig;
using Veridoc.API.Data;
using Veridoc.API.DTOs;
using Veridoc.API.Feedback;
using Veridoc.API.Services;

namespace Veridoc.API.Forensics;

/// <summary>
/// Implementación del motor de análisis forense 100 % en memoria RAM (ADR-004 / ADR-007 / ADR-008).
/// Valida Magic Bytes, calcula <c>SHA-256</c>, inspecciona metadatos EXIF/XMP/PDF y compara <c>pHash</c>
/// por distancia de Hamming sin guardar nunca archivos en disco.
/// </summary>
public class FileForensicsService : IFileForensicsService
{
    private const int MaxImageDimension = 12_000;
    private const long MaxImagePixels = 64_000_000;
    private const int MaxPdfPages = 20;
    private const int PerceptualHashHammingThreshold = 5;

    private static readonly string[] DefaultHighRiskSoftware =
    [
        "Adobe Photoshop",
        "Photoshop",
        "GIMP",
        "CorelDRAW",
        "Affinity Photo",
        "Pixelmator"
    ];

    private static readonly string[] DefaultMediumRiskSoftware =
    [
        "iLovePDF",
        "Canva",
        "Smallpdf",
        "PDF24",
        "Sejda"
    ];

    private readonly IFingerprintService _fingerprintService;
    private readonly IDocumentFingerprintStore? _fingerprintStore;
    private readonly IMalwareScannerService? _malwareScanner;
    private readonly ILogger<FileForensicsService> _logger;
    private readonly string[] _highRiskSoftware;
    private readonly string[] _mediumRiskSoftware;
    private readonly bool _failClosedOnScannerError;

    /// <summary>
    /// Inicializa una nueva instancia de <see cref="FileForensicsService"/>.
    /// </summary>
    public FileForensicsService(
        IFingerprintService fingerprintService,
        ILogger<FileForensicsService> logger,
        IDocumentFingerprintStore? fingerprintStore = null,
        IConfiguration? configuration = null,
        IMalwareScannerService? malwareScanner = null)
    {
        _fingerprintService = fingerprintService;
        _logger = logger;
        _fingerprintStore = fingerprintStore;
        _malwareScanner = malwareScanner;

        string[]? configuredHigh = configuration?.GetSection("Forensics:HighRiskSoftware").Get<string[]>();
        string[]? configuredMedium = configuration?.GetSection("Forensics:MediumRiskSoftware").Get<string[]>();

        _highRiskSoftware = configuredHigh is { Length: > 0 } ? configuredHigh : DefaultHighRiskSoftware;
        _mediumRiskSoftware = configuredMedium is { Length: > 0 } ? configuredMedium : DefaultMediumRiskSoftware;
        _failClosedOnScannerError = configuration?.GetValue("MalwareScanning:FailClosed", false) ?? false;
    }

    /// <inheritdoc />
    public async Task<FileForensicsAnalysisResult> AnalyzeFilesAsync(
        string documentType,
        IFormFile primaryFile,
        IFormFile? backFile,
        CancellationToken cancellationToken = default)
    {
        var errors = new List<ValidationErrorDto>();
        var warnings = new List<ValidationWarningDto>();
        var pendingFingerprints = new List<PendingFileFingerprint>();
        int riskScore = 0;

        SingleFileOutcome primaryOutcome = await AnalyzeSingleFileAsync(
            documentType,
            primaryFile,
            "file",
            existingBatchPHashes: null,
            cancellationToken);

        if (primaryOutcome.RejectionStatusCode.HasValue)
        {
            return CreateRejection(
                primaryOutcome.RejectionStatusCode.Value,
                primaryOutcome.RejectionErrorCode!,
                primaryOutcome.RejectionMessage!);
        }

        errors.AddRange(primaryOutcome.Errors);
        warnings.AddRange(primaryOutcome.Warnings);
        pendingFingerprints.AddRange(primaryOutcome.PendingFingerprints);
        riskScore += primaryOutcome.RiskScore;

        string? backSha256 = null;
        string? detectedSoftware = primaryOutcome.DetectedSoftware;
        string? malwareStatus = primaryOutcome.MalwareScanStatus;
        string? malwareProvider = primaryOutcome.MalwareScanProvider;
        bool hasSecurityBlock = primaryOutcome.HasSecurityBlock;
        ValidatedFileBuffer? backBuffer = null;

        if (backFile is not null)
        {
            List<long>? batchPHashes = primaryOutcome.PHashBits.HasValue
                ? [primaryOutcome.PHashBits.Value]
                : null;

            SingleFileOutcome backOutcome = await AnalyzeSingleFileAsync(
                documentType,
                backFile,
                "backFile",
                batchPHashes,
                cancellationToken);

            if (backOutcome.RejectionStatusCode.HasValue)
            {
                return CreateRejection(
                    backOutcome.RejectionStatusCode.Value,
                    backOutcome.RejectionErrorCode!,
                    backOutcome.RejectionMessage!);
            }

            backSha256 = backOutcome.Sha256;
            errors.AddRange(backOutcome.Errors);
            warnings.AddRange(backOutcome.Warnings);
            pendingFingerprints.AddRange(backOutcome.PendingFingerprints);
            riskScore += backOutcome.RiskScore;
            hasSecurityBlock |= backOutcome.HasSecurityBlock;
            backBuffer = backOutcome.SafeBuffer;

            if (string.IsNullOrWhiteSpace(detectedSoftware) && !string.IsNullOrWhiteSpace(backOutcome.DetectedSoftware))
            {
                detectedSoftware = backOutcome.DetectedSoftware;
            }

            if (string.Equals(backOutcome.MalwareScanStatus, "Malicious", StringComparison.OrdinalIgnoreCase))
            {
                malwareStatus = "Malicious";
                malwareProvider = backOutcome.MalwareScanProvider;
            }
        }

        int clampedRiskScore = Math.Clamp(riskScore, 0, 100);
        string riskLevel = ResolveRiskLevel(clampedRiskScore);

        return new FileForensicsAnalysisResult
        {
            Report = new ForensicsReportDto
            {
                FileSha256 = primaryOutcome.Sha256,
                BackFileSha256 = backSha256,
                PerceptualHash = primaryOutcome.PHashHex,
                DetectedMimeType = primaryOutcome.MimeType,
                FileSizeBytes = primaryOutcome.FileSizeBytes,
                DetectedSoftware = detectedSoftware,
                QrDecoded = false,
                MrzDecoded = false,
                CrossCheckMatched = null,
                MalwareScanStatus = malwareStatus,
                MalwareScanProvider = malwareProvider
            },
            Errors = errors,
            Warnings = warnings,
            RiskScore = clampedRiskScore,
            RiskLevel = riskLevel,
            PendingFingerprints = pendingFingerprints,
            // Si algún archivo disparó bloqueo de seguridad, no exponemos buffers para extracción posterior
            HasSecurityBlock = hasSecurityBlock,
            PrimaryBuffer = hasSecurityBlock ? null : primaryOutcome.SafeBuffer,
            BackBuffer = hasSecurityBlock ? null : backBuffer
        };
    }

    private async Task<SingleFileOutcome> AnalyzeSingleFileAsync(
        string documentType,
        IFormFile formFile,
        string fieldName,
        IReadOnlyList<long>? existingBatchPHashes,
        CancellationToken cancellationToken)
    {
        if (formFile.Length <= 0)
        {
            return SingleFileOutcome.Reject(
                StatusCodes.Status400BadRequest,
                FeedbackCodes.EmptyFile,
                FeedbackMessages.EmptyFileFor(fieldName));
        }

        if (formFile.Length > IFileForensicsService.MaxFileSizeBytes)
        {
            return SingleFileOutcome.Reject(
                StatusCodes.Status413PayloadTooLarge,
                FeedbackCodes.FileTooLarge,
                FeedbackMessages.FileTooLargeFor(fieldName));
        }

        byte[] fileBytes;
        await using (var memoryStream = new MemoryStream((int)formFile.Length))
        {
            await formFile.CopyToAsync(memoryStream, cancellationToken);
            if (memoryStream.Length > IFileForensicsService.MaxFileSizeBytes)
            {
                return SingleFileOutcome.Reject(
                    StatusCodes.Status413PayloadTooLarge,
                    FeedbackCodes.FileTooLarge,
                    FeedbackMessages.FileTooLargeFor(fieldName));
            }

            fileBytes = memoryStream.ToArray();
        }

        if (!MagicBytesValidator.TryDetectMimeType(fileBytes, out string? mimeType) || mimeType is null)
        {
            return SingleFileOutcome.Reject(
                StatusCodes.Status415UnsupportedMediaType,
                FeedbackCodes.UnsupportedFileSignature,
                FeedbackMessages.UnsupportedSignatureFor(fieldName));
        }

        var errors = new List<ValidationErrorDto>();
        var warnings = new List<ValidationWarningDto>();
        var pendingFingerprints = new List<PendingFileFingerprint>();
        int riskScore = 0;

        string sha256 = _fingerprintService.ComputeSha256Hex(fileBytes);
        string? malwareStatus = null;
        string? malwareProvider = null;

        if (_malwareScanner is not null)
        {
            MalwareScanResult scanResult = await _malwareScanner.ScanAsync(fileBytes, cancellationToken);
            malwareStatus = scanResult.StatusLabel;
            malwareProvider = scanResult.ProviderName;

            if (!scanResult.ScanCompleted)
            {
                if (_failClosedOnScannerError)
                {
                    return SingleFileOutcome.Reject(
                        StatusCodes.Status503ServiceUnavailable,
                        FeedbackCodes.MalwareScannerUnavailable,
                        FeedbackMessages.Get(FeedbackCodes.MalwareScannerUnavailable).Message);
                }

                warnings.Add(new ValidationWarningDto
                {
                    Field = $"{fieldName}.security",
                    Code = FeedbackCodes.MalwareScanSkipped,
                    Severity = "Medium",
                    Message = "No pudo completarse la revisión de seguridad del archivo."
                });
                riskScore += 15;
            }
            else if (scanResult.IsMalicious)
            {
                string detailMessage = scanResult.IsSimulated
                    ? "El archivo contiene una firma de prueba de seguridad y fue bloqueado."
                    : "El archivo fue bloqueado por motivos de seguridad.";

                errors.Add(new ValidationErrorDto
                {
                    Field = fieldName,
                    Code = FeedbackCodes.MalwareDetected,
                    Message = detailMessage
                });

                // Abortamos inmediatamente antes de invocar parsers (PdfPig / ImageSharp) sobre un archivo marcado
                return new SingleFileOutcome
                {
                    Sha256 = sha256,
                    MimeType = mimeType,
                    FileSizeBytes = fileBytes.Length,
                    MalwareScanStatus = malwareStatus,
                    MalwareScanProvider = malwareProvider,
                    Errors = errors,
                    Warnings = warnings,
                    RiskScore = 100,
                    HasSecurityBlock = true
                };
            }
        }

        pendingFingerprints.Add(new PendingFileFingerprint("FILE_SHA256", sha256, null));

        bool isExactShaDuplicate = false;
        if (_fingerprintStore is not null)
        {
            isExactShaDuplicate = await _fingerprintStore.ExistsAsync("FILE_SHA256", sha256, cancellationToken);
            if (isExactShaDuplicate)
            {
                errors.Add(new ValidationErrorDto
                {
                    Field = fieldName,
                    Code = FeedbackCodes.DuplicateExactFile,
                    Message = "Este archivo ya fue registrado anteriormente."
                });
                riskScore += 60;
            }
        }

        string? detectedSoftware = null;
        string? pHashHex = null;
        long? pHashBits = null;
        bool hasSecurityBlock = false;

        if (mimeType == "application/pdf")
        {
            PdfInspectionOutcome pdfOutcome = InspectPdfInRam(fileBytes);
            if (pdfOutcome.RejectionStatusCode.HasValue)
            {
                return SingleFileOutcome.Reject(
                    pdfOutcome.RejectionStatusCode.Value,
                    pdfOutcome.RejectionErrorCode!,
                    pdfOutcome.RejectionMessage!);
            }

            detectedSoftware = pdfOutcome.DetectedSoftware;

            if (pdfOutcome.ActiveContentIndicators.Count > 0)
            {
                errors.Add(new ValidationErrorDto
                {
                    Field = fieldName,
                    Code = FeedbackCodes.SuspiciousPdfActiveContent,
                    Message = "El PDF contiene elementos interactivos o scripts no permitidos por seguridad."
                });
                riskScore = 100;
                hasSecurityBlock = true;
            }

            if (pdfOutcome.HasIncrementalUpdates)
            {
                warnings.Add(new ValidationWarningDto
                {
                    Field = $"{fieldName}.metadata",
                    Code = FeedbackCodes.ForensicPdfIncrementalUpdate,
                    Severity = "Medium",
                    Message = "El PDF contiene múltiples revisiones incrementales (posible edición posterior a su creación)."
                });
                riskScore += 25;
            }

            if (pdfOutcome.HasDateModificationAnomaly)
            {
                warnings.Add(new ValidationWarningDto
                {
                    Field = $"{fieldName}.metadata",
                    Code = FeedbackCodes.ForensicPdfDateMismatch,
                    Severity = "Medium",
                    Message = "La fecha de modificación del PDF es posterior a su fecha de creación original."
                });
                riskScore += 20;
            }
        }
        else
        {
            ImageInspectionOutcome imgOutcome = InspectImageInRam(fileBytes);
            if (imgOutcome.RejectionStatusCode.HasValue)
            {
                return SingleFileOutcome.Reject(
                    imgOutcome.RejectionStatusCode.Value,
                    imgOutcome.RejectionErrorCode!,
                    imgOutcome.RejectionMessage!);
            }

            detectedSoftware = imgOutcome.DetectedSoftware;
            pHashHex = imgOutcome.PHashHex;
            pHashBits = imgOutcome.PHashBits;

            if (pHashHex is not null && pHashBits.HasValue)
            {
                pendingFingerprints.Add(new PendingFileFingerprint("IMAGE_PHASH", pHashHex, pHashBits.Value));

                if (!isExactShaDuplicate)
                {
                    bool isVisualDuplicate = await CheckPerceptualDuplicateAsync(
                        documentType,
                        pHashBits.Value,
                        existingBatchPHashes,
                        cancellationToken);

                    if (isVisualDuplicate)
                    {
                        errors.Add(new ValidationErrorDto
                        {
                            Field = fieldName,
                            Code = FeedbackCodes.DuplicateVisualDocument,
                            Message = "Se detectó una imagen muy similar ya registrada anteriormente."
                        });
                        riskScore += 60;
                    }
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(detectedSoftware))
        {
            SoftwareRiskMatch? match = ClassifySoftware(detectedSoftware);
            if (match is not null)
            {
                warnings.Add(new ValidationWarningDto
                {
                    Field = $"{fieldName}.metadata",
                    Code = FeedbackCodes.ForensicEditingSoftwareDetected,
                    Severity = match.Severity,
                    Message = $"El archivo parece haber sido editado con {match.MatchedName}. Se recomienda revisarlo."
                });
                riskScore += match.ScoreIncrement;
            }
        }

        return new SingleFileOutcome
        {
            Sha256 = sha256,
            MimeType = mimeType,
            FileSizeBytes = fileBytes.Length,
            DetectedSoftware = detectedSoftware,
            MalwareScanStatus = malwareStatus,
            MalwareScanProvider = malwareProvider,
            PHashHex = pHashHex,
            PHashBits = pHashBits,
            Errors = errors,
            Warnings = warnings,
            PendingFingerprints = pendingFingerprints,
            RiskScore = riskScore,
            HasSecurityBlock = hasSecurityBlock,
            SafeBuffer = hasSecurityBlock ? null : new ValidatedFileBuffer(fileBytes, mimeType, fieldName)
        };
    }

    private PdfInspectionOutcome InspectPdfInRam(byte[] pdfBytes)
    {
        try
        {
            using var document = PdfDocument.Open(pdfBytes);

            if (document.NumberOfPages > MaxPdfPages)
            {
                return PdfInspectionOutcome.Reject(
                    StatusCodes.Status400BadRequest,
                    FeedbackCodes.PdfPageLimitExceeded,
                    FeedbackMessages.Get(FeedbackCodes.PdfPageLimitExceeded).Message);
            }

            var candidates = new List<string>();

            if (!string.IsNullOrWhiteSpace(document.Information?.Producer))
            {
                candidates.Add(document.Information.Producer.Trim());
            }

            if (!string.IsNullOrWhiteSpace(document.Information?.Creator))
            {
                candidates.Add(document.Information.Creator.Trim());
            }

            if (document.TryGetXmpMetadata(out var xmpMetadata))
            {
                string xmpText = Encoding.UTF8.GetString(xmpMetadata.GetXmlBytes());
                if (!string.IsNullOrWhiteSpace(xmpText))
                {
                    candidates.Add(xmpText);
                }
            }

            string? detectedSoftware = SelectBestSoftwareSummary(candidates);
            IReadOnlyList<string> activeContentIndicators = PdfActiveContentInspector.Inspect(document);
            bool hasIncrementalUpdates = CountPdfEofMarkers(pdfBytes) > 1;
            bool hasDateAnomaly = HasPdfModificationDateAnomaly(
                document.Information?.CreationDate,
                document.Information?.ModifiedDate);

            return new PdfInspectionOutcome
            {
                DetectedSoftware = detectedSoftware,
                ActiveContentIndicators = activeContentIndicators,
                HasIncrementalUpdates = hasIncrementalUpdates,
                HasDateModificationAnomaly = hasDateAnomaly
            };
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "El archivo PDF no pudo abrirse estructuralmente en PdfPig.");
            return PdfInspectionOutcome.Reject(
                StatusCodes.Status400BadRequest,
                FeedbackCodes.CorruptFile,
                "El archivo PDF está dañado o protegido con contraseña.");
        }
    }

    private static int CountPdfEofMarkers(ReadOnlySpan<byte> pdfBytes)
    {
        ReadOnlySpan<byte> marker = "%%EOF"u8;
        int count = 0;
        int index = 0;

        while (index <= pdfBytes.Length - marker.Length)
        {
            int found = pdfBytes[index..].IndexOf(marker);
            if (found < 0)
            {
                break;
            }

            count++;
            index += found + marker.Length;
        }

        return count;
    }

    private static bool HasPdfModificationDateAnomaly(string? rawCreationDate, string? rawModifiedDate)
    {
        if (!TryParsePdfDate(rawCreationDate, out DateTimeOffset created) ||
            !TryParsePdfDate(rawModifiedDate, out DateTimeOffset modified))
        {
            return false;
        }

        return modified > created.AddMinutes(5);
    }

    private static bool TryParsePdfDate(string? raw, out DateTimeOffset result)
    {
        result = default;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        string trimmed = raw.Trim();
        if (trimmed.StartsWith("D:", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed[2..];
        }

        // Formato estándar PDF: YYYYMMDDHHmmSS (14 dígitos base)
        string digitsOnly = new string(trimmed.TakeWhile(char.IsDigit).ToArray());
        if (digitsOnly.Length < 8)
        {
            return false;
        }

        string padded = digitsOnly.Length >= 14
            ? digitsOnly[..14]
            : digitsOnly.PadRight(14, '0');

        if (!int.TryParse(padded[..4], out int year) ||
            !int.TryParse(padded[4..6], out int month) ||
            !int.TryParse(padded[6..8], out int day) ||
            !int.TryParse(padded[8..10], out int hour) ||
            !int.TryParse(padded[10..12], out int minute) ||
            !int.TryParse(padded[12..14], out int second))
        {
            return false;
        }

        try
        {
            result = new DateTimeOffset(year, month, day, hour, minute, second, TimeSpan.Zero);
            return true;
        }
        catch (ArgumentOutOfRangeException)
        {
            return false;
        }
    }

    private ImageInspectionOutcome InspectImageInRam(byte[] imageBytes)
    {
        // 1. Verificar dimensiones en cabecera antes de decodificar píxeles (protección contra bombas de descompresión)
        try
        {
            using var headerStream = new MemoryStream(imageBytes, writable: false);
            using SKCodec? codec = SKCodec.Create(headerStream);
            if (codec is null)
            {
                return ImageInspectionOutcome.Reject(
                    StatusCodes.Status400BadRequest,
                    FeedbackCodes.CorruptFile,
                    "La imagen está dañada y no pudo leerse.");
            }

            SKImageInfo info = codec.Info;
            long totalPixels = (long)info.Width * info.Height;
            if (info.Width <= 0 || info.Height <= 0 ||
                info.Width > MaxImageDimension || info.Height > MaxImageDimension ||
                totalPixels > MaxImagePixels)
            {
                return ImageInspectionOutcome.Reject(
                    StatusCodes.Status400BadRequest,
                    FeedbackCodes.ImageDimensionsExceeded,
                    FeedbackMessages.Get(FeedbackCodes.ImageDimensionsExceeded).Message);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "No fue posible identificar las dimensiones de la imagen.");
            return ImageInspectionOutcome.Reject(
                StatusCodes.Status400BadRequest,
                FeedbackCodes.CorruptFile,
                "La imagen está dañada y no pudo leerse.");
        }

        // 2. Extraer metadatos EXIF / XMP / IPTC
        string? detectedSoftware = ExtractImageSoftwareMetadata(imageBytes);

        // 3. Calcular pHash de 64 bits en memoria
        try
        {
            using SKBitmap? bitmap = SKBitmap.Decode(imageBytes);
            if (bitmap is null)
            {
                return ImageInspectionOutcome.Reject(
                    StatusCodes.Status400BadRequest,
                    FeedbackCodes.CorruptFile,
                    "La imagen está dañada y no pudo procesarse.");
            }

            ulong hash = PerceptualHashCalculator.Compute64BitHash(bitmap);
            string hashHex = hash.ToString("x16");
            long hashBits = unchecked((long)hash);

            return new ImageInspectionOutcome
            {
                DetectedSoftware = detectedSoftware,
                PHashHex = hashHex,
                PHashBits = hashBits
            };
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Error al decodificar píxeles de imagen para cálculo de pHash.");
            return ImageInspectionOutcome.Reject(
                StatusCodes.Status400BadRequest,
                FeedbackCodes.CorruptFile,
                "La imagen está dañada y no pudo procesarse.");
        }
    }

    private string? ExtractImageSoftwareMetadata(byte[] imageBytes)
    {
        try
        {
            using var metaStream = new MemoryStream(imageBytes, writable: false);
            IReadOnlyList<MetadataExtractor.Directory> directories = ImageMetadataReader.ReadMetadata(metaStream);

            var candidates = new List<string>();
            foreach (MetadataExtractor.Directory directory in directories)
            {
                foreach (Tag tag in directory.Tags)
                {
                    if (string.IsNullOrWhiteSpace(tag.Description))
                    {
                        continue;
                    }

                    string tagName = tag.Name ?? string.Empty;
                    if (tagName.Contains("Software", StringComparison.OrdinalIgnoreCase) ||
                        tagName.Contains("Creator", StringComparison.OrdinalIgnoreCase) ||
                        tagName.Contains("Producer", StringComparison.OrdinalIgnoreCase) ||
                        tagName.Contains("Application", StringComparison.OrdinalIgnoreCase) ||
                        tagName.Contains("Tool", StringComparison.OrdinalIgnoreCase) ||
                        directory.Name.Contains("XMP", StringComparison.OrdinalIgnoreCase))
                    {
                        candidates.Add(tag.Description.Trim());
                    }
                }
            }

            return SelectBestSoftwareSummary(candidates);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "No se pudieron extraer metadatos EXIF/XMP de la imagen.");
            return null;
        }
    }

    private async Task<bool> CheckPerceptualDuplicateAsync(
        string documentType,
        long currentPHashBits,
        IReadOnlyList<long>? existingBatchPHashes,
        CancellationToken cancellationToken)
    {
        ulong currentUnsigned = unchecked((ulong)currentPHashBits);

        if (existingBatchPHashes is not null)
        {
            foreach (long batchBits in existingBatchPHashes)
            {
                int distance = BitOperations.PopCount(currentUnsigned ^ unchecked((ulong)batchBits));
                if (distance <= PerceptualHashHammingThreshold)
                {
                    return true;
                }
            }
        }

        if (_fingerprintStore is null)
        {
            return false;
        }

        IReadOnlyList<long> storedHashes = await _fingerprintStore.GetPerceptualHashBitsAsync(documentType, cancellationToken);
        foreach (long storedBits in storedHashes)
        {
            int distance = BitOperations.PopCount(currentUnsigned ^ unchecked((ulong)storedBits));
            if (distance <= PerceptualHashHammingThreshold)
            {
                return true;
            }
        }

        return false;
    }

    private string? SelectBestSoftwareSummary(IReadOnlyList<string> candidates)
    {
        if (candidates.Count == 0)
        {
            return null;
        }

        foreach (string candidate in candidates)
        {
            SoftwareRiskMatch? match = ClassifySoftware(candidate);
            if (match is not null && match.Severity == "High")
            {
                return TruncateSoftware(match.MatchedName);
            }
        }

        foreach (string candidate in candidates)
        {
            SoftwareRiskMatch? match = ClassifySoftware(candidate);
            if (match is not null)
            {
                return TruncateSoftware(match.MatchedName);
            }
        }

        string? firstShort = candidates.FirstOrDefault(c => c.Length <= 150 && !c.TrimStart().StartsWith('<'));
        return firstShort is not null ? TruncateSoftware(firstShort) : null;
    }

    private SoftwareRiskMatch? ClassifySoftware(string rawValue)
    {
        foreach (string highRisk in _highRiskSoftware)
        {
            if (rawValue.Contains(highRisk, StringComparison.OrdinalIgnoreCase))
            {
                return new SoftwareRiskMatch(highRisk, "High", 50);
            }
        }

        foreach (string mediumRisk in _mediumRiskSoftware)
        {
            if (rawValue.Contains(mediumRisk, StringComparison.OrdinalIgnoreCase))
            {
                return new SoftwareRiskMatch(mediumRisk, "Medium", 35);
            }
        }

        return null;
    }

    private static string TruncateSoftware(string value)
    {
        string trimmed = value.Trim();
        return trimmed.Length <= 150 ? trimmed : trimmed[..150];
    }

    private static string ResolveRiskLevel(int score) => score switch
    {
        >= 50 => "High",
        >= 25 => "Medium",
        _ => "Low"
    };

    private static FileForensicsAnalysisResult CreateRejection(int statusCode, string errorCode, string message) =>
        new()
        {
            RejectionStatusCode = statusCode,
            RejectionErrorCode = errorCode,
            RejectionMessage = message
        };

    private sealed record SoftwareRiskMatch(string MatchedName, string Severity, int ScoreIncrement);

    private sealed class SingleFileOutcome
    {
        public int? RejectionStatusCode { get; init; }
        public string? RejectionErrorCode { get; init; }
        public string? RejectionMessage { get; init; }
        public string Sha256 { get; init; } = string.Empty;
        public string MimeType { get; init; } = string.Empty;
        public long FileSizeBytes { get; init; }
        public string? DetectedSoftware { get; init; }
        public string? MalwareScanStatus { get; init; }
        public string? MalwareScanProvider { get; init; }
        public string? PHashHex { get; init; }
        public long? PHashBits { get; init; }
        public List<ValidationErrorDto> Errors { get; init; } = new();
        public List<ValidationWarningDto> Warnings { get; init; } = new();
        public List<PendingFileFingerprint> PendingFingerprints { get; init; } = new();
        public int RiskScore { get; init; }
        public bool HasSecurityBlock { get; init; }
        public ValidatedFileBuffer? SafeBuffer { get; init; }

        public static SingleFileOutcome Reject(int statusCode, string errorCode, string message) =>
            new()
            {
                RejectionStatusCode = statusCode,
                RejectionErrorCode = errorCode,
                RejectionMessage = message
            };
    }

    private sealed class PdfInspectionOutcome
    {
        public int? RejectionStatusCode { get; init; }
        public string? RejectionErrorCode { get; init; }
        public string? RejectionMessage { get; init; }
        public string? DetectedSoftware { get; init; }
        public IReadOnlyList<string> ActiveContentIndicators { get; init; } = Array.Empty<string>();
        public bool HasIncrementalUpdates { get; init; }
        public bool HasDateModificationAnomaly { get; init; }

        public static PdfInspectionOutcome Reject(int statusCode, string errorCode, string message) =>
            new()
            {
                RejectionStatusCode = statusCode,
                RejectionErrorCode = errorCode,
                RejectionMessage = message
            };
    }

    private sealed class ImageInspectionOutcome
    {
        public int? RejectionStatusCode { get; init; }
        public string? RejectionErrorCode { get; init; }
        public string? RejectionMessage { get; init; }
        public string? DetectedSoftware { get; init; }
        public string? MalwareScanStatus { get; init; }
        public string? MalwareScanProvider { get; init; }
        public string? PHashHex { get; init; }
        public long? PHashBits { get; init; }

        public static ImageInspectionOutcome Reject(int statusCode, string errorCode, string message) =>
            new()
            {
                RejectionStatusCode = statusCode,
                RejectionErrorCode = errorCode,
                RejectionMessage = message
            };
    }
}
