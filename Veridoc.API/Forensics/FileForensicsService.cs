using System.Numerics;
using System.Text;
using CoenM.ImageHash;
using CoenM.ImageHash.HashAlgorithms;
using MetadataExtractor;
using Microsoft.AspNetCore.Http;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using UglyToad.PdfPig;
using Veridoc.API.Data;
using Veridoc.API.DTOs;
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
    private readonly PerceptualHash _perceptualHash = new();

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
                "EMPTY_FILE",
                $"El archivo '{fieldName}' está vacío.");
        }

        if (formFile.Length > IFileForensicsService.MaxFileSizeBytes)
        {
            return SingleFileOutcome.Reject(
                StatusCodes.Status413PayloadTooLarge,
                "FILE_TOO_LARGE",
                $"El archivo '{fieldName}' supera el límite máximo permitido de 10 MB.");
        }

        byte[] fileBytes;
        await using (var memoryStream = new MemoryStream((int)formFile.Length))
        {
            await formFile.CopyToAsync(memoryStream, cancellationToken);
            if (memoryStream.Length > IFileForensicsService.MaxFileSizeBytes)
            {
                return SingleFileOutcome.Reject(
                    StatusCodes.Status413PayloadTooLarge,
                    "FILE_TOO_LARGE",
                    $"El archivo '{fieldName}' supera el límite máximo permitido de 10 MB.");
            }

            fileBytes = memoryStream.ToArray();
        }

        if (!MagicBytesValidator.TryDetectMimeType(fileBytes, out string? mimeType) || mimeType is null)
        {
            return SingleFileOutcome.Reject(
                StatusCodes.Status415UnsupportedMediaType,
                "UNSUPPORTED_FILE_SIGNATURE",
                $"La firma binaria del archivo '{fieldName}' no corresponde a un PDF, JPEG o PNG válido.");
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
                        "MALWARE_SCANNER_UNAVAILABLE",
                        "El servicio de inspección de malware no está disponible temporalmente.");
                }

                warnings.Add(new ValidationWarningDto
                {
                    Field = $"{fieldName}.security",
                    Code = "MALWARE_SCAN_SKIPPED",
                    Severity = "Medium",
                    Message = $"No pudo completarse el escaneo de malware ({scanResult.ProviderName})."
                });
                riskScore += 15;
            }
            else if (scanResult.IsMalicious)
            {
                string detailMessage = scanResult.IsSimulated
                    ? $"Se detectó el patrón de prueba antivirus EICAR en modo demostración ({scanResult.ThreatName})."
                    : $"El archivo fue bloqueado por detección de malware ({scanResult.ThreatName}).";

                errors.Add(new ValidationErrorDto
                {
                    Field = fieldName,
                    Code = "MALWARE_DETECTED",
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
                    Code = "DUPLICATE_EXACT_FILE",
                    Message = "Este archivo exacto ya fue registrado previamente en el sistema (huella SHA-256 duplicada)."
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
            if (!TryInspectPdfInRam(
                    fileBytes,
                    out detectedSoftware,
                    out IReadOnlyList<string> activeContentIndicators,
                    out string? pdfFailure))
            {
                return SingleFileOutcome.Reject(
                    StatusCodes.Status400BadRequest,
                    "CORRUPT_FILE",
                    pdfFailure ?? "El archivo PDF está corrupto o no pudo analizarse correctamente.");
            }

            if (activeContentIndicators.Count > 0)
            {
                errors.Add(new ValidationErrorDto
                {
                    Field = fieldName,
                    Code = "SUSPICIOUS_PDF_ACTIVE_CONTENT",
                    Message = $"El PDF contiene contenido activo o acciones riesgosas no permitidas ({string.Join(", ", activeContentIndicators)})."
                });
                riskScore = 100;
                hasSecurityBlock = true;
            }
        }
        else
        {
            ImageInspectionOutcome imgOutcome = await InspectImageInRamAsync(fileBytes, cancellationToken);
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
                            Code = "DUPLICATE_VISUAL_DOCUMENT",
                            Message = "Se detectó una imagen visualmente equivalente registrada previamente (similitud perceptual pHash)."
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
                    Code = "FORENSIC_EDITING_SOFTWARE_DETECTED",
                    Severity = match.Severity,
                    Message = $"El archivo presenta metadatos del procesador '{match.MatchedName}'. Se recomienda revisión visual."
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

    private bool TryInspectPdfInRam(
        byte[] pdfBytes,
        out string? detectedSoftware,
        out IReadOnlyList<string> activeContentIndicators,
        out string? failureMessage)
    {
        detectedSoftware = null;
        activeContentIndicators = Array.Empty<string>();
        failureMessage = null;

        try
        {
            using var document = PdfDocument.Open(pdfBytes);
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

            detectedSoftware = SelectBestSoftwareSummary(candidates);
            activeContentIndicators = PdfActiveContentInspector.Inspect(document);
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "El archivo PDF no pudo abrirse estructuralmente en PdfPig.");
            failureMessage = "El archivo PDF está corrupto, cifrado o tiene una estructura inválida.";
            return false;
        }
    }

    private async Task<ImageInspectionOutcome> InspectImageInRamAsync(byte[] imageBytes, CancellationToken cancellationToken)
    {
        // 1. Verificar dimensiones antes de decodificar píxeles (protección contra bombas de descompresión)
        try
        {
            await using var identifyStream = new MemoryStream(imageBytes, writable: false);
            ImageInfo info = await Image.IdentifyAsync(identifyStream, cancellationToken);

            long totalPixels = (long)info.Width * info.Height;
            if (info.Width <= 0 || info.Height <= 0 ||
                info.Width > MaxImageDimension || info.Height > MaxImageDimension ||
                totalPixels > MaxImagePixels)
            {
                return ImageInspectionOutcome.Reject(
                    StatusCodes.Status400BadRequest,
                    "IMAGE_DIMENSIONS_EXCEEDED",
                    "Las dimensiones de la imagen exceden los límites permitidos para procesamiento seguro.");
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "No fue posible identificar las dimensiones de la imagen.");
            return ImageInspectionOutcome.Reject(
                StatusCodes.Status400BadRequest,
                "CORRUPT_FILE",
                "La imagen está corrupta o no pudo decodificarse correctamente.");
        }

        // 2. Extraer metadatos EXIF / XMP / IPTC
        string? detectedSoftware = ExtractImageSoftwareMetadata(imageBytes);

        // 3. Calcular pHash de 64 bits en memoria
        try
        {
            await using var hashStream = new MemoryStream(imageBytes, writable: false);
            using Image<Rgba32> image = await Image.LoadAsync<Rgba32>(hashStream, cancellationToken);
            ulong hash = _perceptualHash.Hash(image);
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
                "CORRUPT_FILE",
                "No fue posible procesar los píxeles de la imagen adjunta.");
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
