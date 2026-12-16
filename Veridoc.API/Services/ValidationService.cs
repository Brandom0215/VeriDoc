using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Veridoc.API.Data;
using Veridoc.API.DTOs;
using Veridoc.API.Extraction;
using Veridoc.API.Feedback;
using Veridoc.API.Forensics;
using Veridoc.API.Models;
using Veridoc.API.Validators;

namespace Veridoc.API.Services;

/// <summary>
/// Implementación del servicio orquestador de validaciones documentales.
/// Selecciona dinámicamente el validador correspondiente al tipo de documento, ejecuta todas sus reglas,
/// ejecuta el análisis forense en RAM cuando se adjuntan archivos (Fase 2), verifica duplicidad mediante
/// huellas <c>HMAC-SHA256</c>/<c>SHA-256</c>/<c>pHash</c> y persiste el historial de auditoría en PostgreSQL
/// respetando la minimización de datos (Ley 81 de 2019).
/// </summary>
public class ValidationService : IValidationService
{
    private const string IdentityHmacType = "IDENTITY_HMAC";
    private const string InvoiceCompositeHmacType = "INVOICE_COMPOSITE_HMAC";
    private const int MaxDocumentJsonBytes = 65_536;

    private readonly Dictionary<string, IDocumentValidator> _validatorsByType;
    private readonly ILogger<ValidationService> _logger;
    private readonly VeridocDbContext? _dbContext;
    private readonly IFingerprintService _fingerprintService;
    private readonly IDocumentFingerprintStore? _fingerprintStore;
    private readonly IFileForensicsService _fileForensicsService;
    private readonly IQrAndMrzExtractorService _qrAndMrzExtractorService;
    private readonly ICrossCheckService _crossCheckService;
    private readonly ILocalPdfTextExtractor _localPdfTextExtractor;
    private readonly IOcrExtractionProvider _ocrExtractionProvider;
    private readonly IDgiVerificationClient _dgiVerificationClient;
    private readonly IDocumentRelevanceInspector _documentRelevanceInspector;
    private readonly bool _requirePersistence;

    /// <summary>
    /// Inicializa una nueva instancia de <see cref="ValidationService"/>.
    /// </summary>
    /// <param name="validators">Colección de validadores documentales registrados en el contenedor de dependencias.</param>
    /// <param name="logger">Servicio de registro de eventos de validación (sin almacenar datos sensibles).</param>
    /// <param name="dbContext">Contexto opcional de Entity Framework Core para persistencia en PostgreSQL.</param>
    /// <param name="configuration">Configuración de la aplicación para determinar políticas de persistencia y clave HMAC.</param>
    /// <param name="fingerprintService">Servicio opcional para generación de huellas HMAC-SHA256 y SHA-256.</param>
    /// <param name="fingerprintStore">Almacén opcional de huellas documentales (por defecto usa EF Core cuando existe <paramref name="dbContext"/>).</param>
    /// <param name="fileForensicsService">Servicio opcional de análisis forense en RAM para archivos PDF e imágenes.</param>
    /// <param name="qrAndMrzExtractorService">Servicio opcional de decodificación QR y MRZ TD1 en memoria.</param>
    /// <param name="crossCheckService">Servicio opcional de cruce anti-alteración contra los datos declarados.</param>
    /// <param name="localPdfTextExtractor">Extractor opcional de texto seleccionable para facturas PDF nativas (Fase 4).</param>
    /// <param name="ocrExtractionProvider">Proveedor opcional de OCR Cloud para documentos escaneados (Fase 4).</param>
    /// <param name="dgiVerificationClient">Cliente opcional para verificación futura de CUFE vía PAC autorizado (Fase 4).</param>
    /// <param name="documentRelevanceInspector">Inspector opcional para detectar fotos o PDFs ajenos a cédulas/facturas.</param>
    public ValidationService(
        IEnumerable<IDocumentValidator> validators,
        ILogger<ValidationService> logger,
        VeridocDbContext? dbContext = null,
        IConfiguration? configuration = null,
        IFingerprintService? fingerprintService = null,
        IDocumentFingerprintStore? fingerprintStore = null,
        IFileForensicsService? fileForensicsService = null,
        IQrAndMrzExtractorService? qrAndMrzExtractorService = null,
        ICrossCheckService? crossCheckService = null,
        ILocalPdfTextExtractor? localPdfTextExtractor = null,
        IOcrExtractionProvider? ocrExtractionProvider = null,
        IDgiVerificationClient? dgiVerificationClient = null,
        IDocumentRelevanceInspector? documentRelevanceInspector = null)
    {
        _validatorsByType = validators.ToDictionary(
            v => v.DocumentType,
            v => v,
            StringComparer.OrdinalIgnoreCase);
        _logger = logger;
        _dbContext = dbContext;
        _fingerprintService = fingerprintService ?? new FingerprintService(configuration);
        _fingerprintStore = fingerprintStore ?? (dbContext is not null ? new EfDocumentFingerprintStore(dbContext) : null);
        _fileForensicsService = fileForensicsService ?? new FileForensicsService(
            _fingerprintService,
            NullLogger<FileForensicsService>.Instance,
            _fingerprintStore,
            configuration);
        _qrAndMrzExtractorService = qrAndMrzExtractorService ?? new QrAndMrzExtractorService(
            NullLogger<QrAndMrzExtractorService>.Instance);
        _crossCheckService = crossCheckService ?? new CrossCheckService();
        _localPdfTextExtractor = localPdfTextExtractor ?? new LocalPdfTextExtractor(
            NullLogger<LocalPdfTextExtractor>.Instance);
        _ocrExtractionProvider = ocrExtractionProvider ?? new NullOcrExtractionProvider();
        _dgiVerificationClient = dgiVerificationClient ?? new NullDgiVerificationClient();
        _documentRelevanceInspector = documentRelevanceInspector ?? new DocumentRelevanceInspector(
            NullLogger<DocumentRelevanceInspector>.Instance,
            configuration);

        // Si RequirePersistence es true (valor por defecto cuando se inyecta un DbContext en pruebas de persistencia),
        // un fallo de conexión a PostgreSQL lanzará excepción para devolver HTTP 500 controlado.
        _requirePersistence = configuration?.GetValue<bool>("Database:RequirePersistence", false) ?? (dbContext is not null);
    }

    /// <inheritdoc />
    public async Task<ValidationResponseDto> ValidateDocumentAsync(
        ValidationRequestDto request,
        string correlationId,
        CancellationToken cancellationToken = default)
    {
        (IDocumentValidator? validator, ValidationResponseDto? earlyErrorResponse) =
            await ResolveValidatorOrBuildErrorAsync(request.DocumentType, correlationId, cancellationToken);

        if (earlyErrorResponse is not null || validator is null)
        {
            return earlyErrorResponse!;
        }

        if (request.Document is null ||
            request.Document.Value.ValueKind == JsonValueKind.Undefined ||
            request.Document.Value.ValueKind == JsonValueKind.Null ||
            request.Document.Value.ValueKind != JsonValueKind.Object)
        {
            var missingDocumentResponse = new ValidationResponseDto
            {
                IsValid = false,
                DocumentType = validator.DocumentType,
                ValidatedAtUtc = DateTime.UtcNow,
                Errors =
                [
                    new ValidationErrorDto
                    {
                        Field = "document",
                        Code = "REQUIRED_FIELD",
                        Message = "El campo 'document' es obligatorio y debe ser un objeto JSON con los datos del documento."
                    }
                ]
            };

            await TryPersistValidationResultAsync(missingDocumentResponse, correlationId, null, null, cancellationToken);
            return missingDocumentResponse;
        }

        HashSet<string> disabledRules = await GetDisabledRuleCodesAsync(validator.DocumentType, cancellationToken);

        (List<ValidationErrorDto> errors, FingerprintCandidate? fingerprint) =
            await EvaluateDocumentRulesAndHmacAsync(validator, request.Document.Value, disabledRules, correlationId, cancellationToken);

        var warnings = new List<ValidationWarningDto>();
        int riskScore = 0;
        ForensicsReportDto? jsonForensics = null;

        // Soporte opcional de campo 'mrz' en solicitudes JSON puras de cédula
        if (string.Equals(validator.DocumentType, "cedula_identidad", StringComparison.OrdinalIgnoreCase) &&
            JsonElementHelper.TryGetPropertyIgnoreCase(request.Document.Value, "mrz", out _))
        {
            DocumentExtractionResult extraction = await _qrAndMrzExtractorService.ExtractAsync(
                validator.DocumentType,
                null,
                null,
                request.Document.Value,
                cancellationToken);

            if (extraction.MrzDecoded)
            {
                CrossCheckOutcome crossCheck = _crossCheckService.Evaluate(
                    validator.DocumentType,
                    request.Document.Value,
                    extraction);

                errors.AddRange(crossCheck.Errors.Where(e => !disabledRules.Contains(e.Code)));
                warnings.AddRange(crossCheck.Warnings);
                riskScore = Math.Clamp(riskScore + crossCheck.RiskScoreIncrement, 0, 100);
                jsonForensics = new ForensicsReportDto
                {
                    MrzDecoded = true,
                    CrossCheckMatched = crossCheck.CrossCheckMatched
                };
            }
        }

        bool isValid = errors.Count == 0;
        string riskLevel = ResolveRiskLevel(riskScore);

        _logger.LogInformation(
            "Validación JSON completada para tipo '{DocumentType}'. Resultado IsValid={IsValid}, Errores={ErrorCount}, CorrelationId={CorrelationId}",
            validator.DocumentType,
            isValid,
            errors.Count,
            correlationId);

        var response = new ValidationResponseDto
        {
            IsValid = isValid,
            DocumentType = validator.DocumentType,
            ValidatedAtUtc = DateTime.UtcNow,
            RiskLevel = riskLevel,
            RiskScore = riskScore,
            Forensics = jsonForensics,
            Errors = errors,
            Warnings = warnings
        };

        List<HuellaDocumental>? fingerprintsToPersist = isValid && fingerprint is not null
            ? [CreateBusinessFingerprintEntity(validator.DocumentType, fingerprint, response.ValidatedAtUtc)]
            : null;

        await TryPersistValidationResultAsync(response, correlationId, fingerprintsToPersist, null, cancellationToken);

        return response;
    }

    /// <inheritdoc />
    public async Task<ValidationWithFileOutcome> ValidateDocumentWithFileAsync(
        string? documentType,
        string? documentJson,
        IFormFile? file,
        IFormFile? backFile,
        string correlationId,
        CancellationToken cancellationToken = default)
    {
        IFormFile? primaryFile = file ?? backFile;
        IFormFile? secondaryFile = file is not null ? backFile : null;

        if (primaryFile is null)
        {
            return new ValidationWithFileOutcome
            {
                StatusCode = StatusCodes.Status400BadRequest,
                ErrorResponse = ApiErrorFactory.Create(FeedbackCodes.MissingFile, correlationId)
            };
        }

        (IDocumentValidator? validator, ValidationResponseDto? earlyErrorResponse) =
            await ResolveValidatorOrBuildErrorAsync(documentType, correlationId, cancellationToken);

        if (earlyErrorResponse is not null || validator is null)
        {
            return new ValidationWithFileOutcome
            {
                StatusCode = StatusCodes.Status200OK,
                Response = earlyErrorResponse
            };
        }

        if (!TryParseDocumentJson(documentJson, out JsonElement? parsedDocument, out bool hasMissingDocumentNode, out int jsonErrorStatus, out string? jsonErrorCode, out string? jsonErrorMessage))
        {
            return new ValidationWithFileOutcome
            {
                StatusCode = jsonErrorStatus,
                ErrorResponse = ApiErrorFactory.Create(jsonErrorCode!, correlationId, jsonErrorMessage)
            };
        }

        // Análisis forense 100 % en memoria RAM (Magic Bytes, SHA-256, EXIF/XMP/PDF, pHash)
        FileForensicsAnalysisResult forensicsResult = await _fileForensicsService.AnalyzeFilesAsync(
            validator.DocumentType,
            primaryFile,
            secondaryFile,
            cancellationToken);

        if (forensicsResult.RejectionStatusCode.HasValue)
        {
            return new ValidationWithFileOutcome
            {
                StatusCode = forensicsResult.RejectionStatusCode.Value,
                ErrorResponse = ApiErrorFactory.Create(
                    forensicsResult.RejectionErrorCode!,
                    correlationId,
                    forensicsResult.RejectionMessage)
            };
        }

        var errors = new List<ValidationErrorDto>(forensicsResult.Errors);
        var warnings = new List<ValidationWarningDto>(forensicsResult.Warnings);
        int riskScore = forensicsResult.RiskScore;
        FingerprintCandidate? businessFingerprint = null;
        Dictionary<string, object?>? extractedDocumentForResponse = null;
        DocumentExtractionResult? codeExtraction = null;
        JsonElement? crossCheckDocument = !IsEmptyDocumentObject(parsedDocument) ? parsedDocument : null;

        // Fase 3 + 4 (orden unificado en RAM): solo si no hubo bloqueo de seguridad (malware o PDF activo)
        if (!forensicsResult.HasSecurityBlock)
        {
            codeExtraction = await _qrAndMrzExtractorService.ExtractAsync(
                validator.DocumentType,
                forensicsResult.PrimaryBuffer,
                forensicsResult.BackBuffer,
                parsedDocument,
                cancellationToken);

            warnings.AddRange(codeExtraction.Warnings);
            forensicsResult.Report.QrDecoded = codeExtraction.QrDecoded;
            forensicsResult.Report.MrzDecoded = codeExtraction.MrzDecoded;

            (parsedDocument, crossCheckDocument, extractedDocumentForResponse, hasMissingDocumentNode) =
                await AutoExtractAndMergeDocumentAsync(
                    validator.DocumentType,
                    parsedDocument,
                    hasMissingDocumentNode,
                    forensicsResult,
                    codeExtraction,
                    warnings,
                    cancellationToken);
        }

        HashSet<string> disabledRules = await GetDisabledRuleCodesAsync(validator.DocumentType, cancellationToken);

        if (parsedDocument.HasValue)
        {
            (List<ValidationErrorDto> ruleErrors, FingerprintCandidate? candidate) =
                await EvaluateDocumentRulesAndHmacAsync(validator, parsedDocument.Value, disabledRules, correlationId, cancellationToken);

            errors.AddRange(ruleErrors);
            businessFingerprint = candidate;
        }
        else if (hasMissingDocumentNode)
        {
            errors.Add(new ValidationErrorDto
            {
                Field = "document",
                Code = FeedbackCodes.RequiredField,
                Message = "Completa los datos del documento o adjunta un archivo legible."
            });
        }

        // Cruce anti-alteración (fuentes independientes), relevancia documental y puerto DGI
        if (!forensicsResult.HasSecurityBlock && codeExtraction is not null)
        {
            CrossCheckOutcome crossCheck = _crossCheckService.Evaluate(
                validator.DocumentType,
                crossCheckDocument,
                codeExtraction);

            errors.AddRange(crossCheck.Errors.Where(e => !disabledRules.Contains(e.Code)));
            warnings.AddRange(crossCheck.Warnings);
            riskScore = Math.Clamp(riskScore + crossCheck.RiskScoreIncrement, 0, 100);
            forensicsResult.Report.CrossCheckMatched = crossCheck.CrossCheckMatched;

            // Verificación de relevancia documental: rechaza fotos o PDFs ajenos a cédulas/facturas
            if (forensicsResult.PrimaryBuffer is not null)
            {
                DocumentRelevanceOutcome relevance = _documentRelevanceInspector.Inspect(
                    validator.DocumentType,
                    forensicsResult.PrimaryBuffer,
                    forensicsResult.BackBuffer,
                    codeExtraction,
                    forensicsResult.Report.AutoExtracted);

                errors.AddRange(relevance.Errors);
                riskScore = Math.Clamp(riskScore + relevance.RiskScoreIncrement, 0, 100);
            }

            // Puerto futuro PAC/DGI: solo consulta si hay integración configurada explícitamente
            if (_dgiVerificationClient.IsConfigured &&
                string.Equals(validator.DocumentType, "factura_comercial", StringComparison.OrdinalIgnoreCase) &&
                parsedDocument.HasValue &&
                JsonElementHelper.TryGetNonEmptyString(parsedDocument.Value, "cufe", out string? cufeToVerify, out _) &&
                PanamaCufeValidator.IsValidCufe(cufeToVerify))
            {
                DgiVerificationResult dgiResult = await _dgiVerificationClient.VerifyCufeAsync(cufeToVerify!, cancellationToken);
                if (dgiResult.Status == DgiVerificationStatus.NotFound)
                {
                    errors.Add(new ValidationErrorDto
                    {
                        Field = "cufe",
                        Code = "DGI_CUFE_NOT_FOUND",
                        Message = "El PAC autorizado reportó que el CUFE no se encuentra registrado o fue anulado."
                    });
                    riskScore = Math.Clamp(riskScore + 60, 0, 100);
                }
            }
        }

        string riskLevel = ResolveRiskLevel(riskScore);
        bool isValid = errors.Count == 0;
        DateTime nowUtc = DateTime.UtcNow;

        _logger.LogInformation(
            "Validación con archivo completada para tipo '{DocumentType}'. IsValid={IsValid}, RiskLevel={RiskLevel}, RiskScore={RiskScore}, AutoExtracted={AutoExtracted}, QrDecoded={QrDecoded}, MrzDecoded={MrzDecoded}, Errores={ErrorCount}, Advertencias={WarningCount}, CorrelationId={CorrelationId}",
            validator.DocumentType,
            isValid,
            riskLevel,
            riskScore,
            forensicsResult.Report.AutoExtracted,
            forensicsResult.Report.QrDecoded,
            forensicsResult.Report.MrzDecoded,
            errors.Count,
            warnings.Count,
            correlationId);

        var response = new ValidationResponseDto
        {
            IsValid = isValid,
            DocumentType = validator.DocumentType,
            ValidatedAtUtc = nowUtc,
            RiskLevel = riskLevel,
            RiskScore = riskScore,
            Forensics = forensicsResult.Report,
            ExtractedDocument = extractedDocumentForResponse,
            Errors = errors,
            Warnings = warnings
        };

        List<HuellaDocumental>? fingerprintsToPersist = null;
        if (isValid)
        {
            fingerprintsToPersist = new List<HuellaDocumental>();
            if (businessFingerprint is not null)
            {
                fingerprintsToPersist.Add(CreateBusinessFingerprintEntity(validator.DocumentType, businessFingerprint, nowUtc));
            }

            foreach (PendingFileFingerprint fileFp in forensicsResult.PendingFingerprints)
            {
                fingerprintsToPersist.Add(new HuellaDocumental
                {
                    CodigoTipoDocumento = validator.DocumentType,
                    TipoHuella = fileFp.TipoHuella,
                    ValorHash = fileFp.ValorHash,
                    ValorPHashBits = fileFp.ValorPHashBits,
                    FechaRegistroUtc = nowUtc
                });
            }
        }

        var forensicReportEntity = new ReporteForense
        {
            TipoMimeReal = forensicsResult.Report.DetectedMimeType ?? "application/octet-stream",
            TamanoBytes = forensicsResult.Report.FileSizeBytes ?? 0,
            SoftwareDetectado = forensicsResult.Report.DetectedSoftware,
            QrDecodificado = forensicsResult.Report.QrDecoded,
            MrzDecodificado = forensicsResult.Report.MrzDecoded,
            CruceCoincidente = forensicsResult.Report.CrossCheckMatched
        };

        await TryPersistValidationResultAsync(response, correlationId, fingerprintsToPersist, forensicReportEntity, cancellationToken);

        return new ValidationWithFileOutcome
        {
            StatusCode = StatusCodes.Status200OK,
            Response = response
        };
    }

    /// <inheritdoc />
    public IReadOnlyList<DocumentTypeMetadataDto> GetSupportedDocumentTypes()
    {
        return _validatorsByType.Values
            .Select(v => new DocumentTypeMetadataDto
            {
                DocumentType = v.DocumentType,
                DisplayName = v.DisplayName,
                ExpectedFields = v.ExpectedFields,
                Rules = v.GetRulesMetadata()
            })
            .ToList();
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<DocumentTypeMetadataDto>> GetSupportedDocumentTypesAsync(
        CancellationToken cancellationToken = default)
    {
        IReadOnlyList<DocumentTypeMetadataDto> inMemoryCatalog = GetSupportedDocumentTypes();
        if (_dbContext is null)
        {
            return inMemoryCatalog;
        }

        try
        {
            // Consulta liviana para reflejar cambios hechos con PATCH en reglas_validacion sin romper el modo sin BD
            var persistedRules = await _dbContext.ReglasValidacion
                .AsNoTracking()
                .Include(r => r.TipoDocumento)
                .Where(r => r.TipoDocumento != null)
                .Select(r => new
                {
                    DocumentType = r.TipoDocumento!.Codigo,
                    r.Codigo,
                    r.Descripcion,
                    r.Activa
                })
                .ToListAsync(cancellationToken);

            var overridesByKey = persistedRules.ToDictionary(
                r => $"{r.DocumentType.ToLowerInvariant()}|{r.Codigo.ToUpperInvariant()}",
                r => r);

            return inMemoryCatalog
                .Select(doc => new DocumentTypeMetadataDto
                {
                    DocumentType = doc.DocumentType,
                    DisplayName = doc.DisplayName,
                    ExpectedFields = doc.ExpectedFields,
                    Rules = doc.Rules.Select(rule =>
                    {
                        string key = $"{doc.DocumentType.ToLowerInvariant()}|{rule.Code.ToUpperInvariant()}";
                        if (overridesByKey.TryGetValue(key, out var persisted))
                        {
                            return new RuleMetadataDto
                            {
                                Code = rule.Code,
                                Name = rule.Name,
                                Description = persisted.Descripcion,
                                Active = persisted.Activa
                            };
                        }

                        return new RuleMetadataDto
                        {
                            Code = rule.Code,
                            Name = rule.Name,
                            Description = rule.Description,
                            Active = rule.Active
                        };
                    }).ToList()
                })
                .ToList();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "No fue posible sincronizar reglas_validacion desde PostgreSQL; se devuelve el catálogo base en memoria.");
            return inMemoryCatalog;
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ValidationHistoryItemDto>> GetValidationHistoryAsync(
        int limit = 20,
        CancellationToken cancellationToken = default)
    {
        if (_dbContext is null)
        {
            throw new DatabaseUnavailableException("El contexto de base de datos no está configurado.");
        }

        int safeLimit = Math.Clamp(limit, 1, 100);

        List<Validacion> records;
        try
        {
            records = await _dbContext.Validaciones
                .AsNoTracking()
                .Include(v => v.DetallesError)
                .OrderByDescending(v => v.FechaValidacionUtc)
                .Take(safeLimit)
                .ToListAsync(cancellationToken);
        }
        catch (NpgsqlException ex)
        {
            throw new DatabaseUnavailableException("No fue posible consultar el historial en la base de datos.", ex);
        }

        return records.Select(r => new ValidationHistoryItemDto
        {
            Id = r.Id,
            DocumentType = r.CodigoTipoDocumento,
            IsValid = r.EsValido,
            ErrorCount = r.TotalErrores,
            WarningCount = r.TotalAdvertencias,
            RiskLevel = r.NivelRiesgo,
            RiskScore = r.PuntajeRiesgo,
            CorrelationId = r.CorrelationId,
            ValidatedAtUtc = r.FechaValidacionUtc,
            Errors = r.DetallesError
                .Where(d => !string.Equals(d.Severidad, "Warning", StringComparison.OrdinalIgnoreCase))
                .Select(d => new ValidationErrorDto
                {
                    Field = d.Campo,
                    Code = d.CodigoRegla,
                    Message = d.Mensaje
                }).ToList()
        }).ToList();
    }

    /// <inheritdoc />
    public async Task<ValidationDetailDto?> GetValidationByIdAsync(
        int id,
        CancellationToken cancellationToken = default)
    {
        if (_dbContext is null)
        {
            throw new DatabaseUnavailableException("El contexto de base de datos no está configurado.");
        }

        Validacion? record;
        try
        {
            record = await _dbContext.Validaciones
                .AsNoTracking()
                .Include(v => v.DetallesError)
                .Include(v => v.ReporteForense)
                .Include(v => v.HuellasDocumentales)
                .FirstOrDefaultAsync(v => v.Id == id, cancellationToken);
        }
        catch (NpgsqlException ex)
        {
            throw new DatabaseUnavailableException("No fue posible consultar la validación en la base de datos.", ex);
        }

        if (record is null)
        {
            return null;
        }

        return new ValidationDetailDto
        {
            Id = record.Id,
            DocumentType = record.CodigoTipoDocumento,
            IsValid = record.EsValido,
            ErrorCount = record.TotalErrores,
            WarningCount = record.TotalAdvertencias,
            RiskLevel = record.NivelRiesgo,
            RiskScore = record.PuntajeRiesgo,
            CorrelationId = record.CorrelationId,
            ValidatedAtUtc = record.FechaValidacionUtc,
            FingerprintCount = record.HuellasDocumentales.Count,
            Errors = record.DetallesError
                .Where(d => string.Equals(d.Severidad, "Error", StringComparison.OrdinalIgnoreCase))
                .Select(d => new ValidationErrorDto
                {
                    Field = d.Campo,
                    Code = d.CodigoRegla,
                    Message = d.Mensaje
                }).ToList(),
            Warnings = record.DetallesError
                .Where(d => !string.Equals(d.Severidad, "Error", StringComparison.OrdinalIgnoreCase))
                .Select(d => new ValidationWarningDto
                {
                    Field = d.Campo,
                    Code = d.CodigoRegla,
                    Severity = d.Severidad,
                    Message = d.Mensaje
                }).ToList(),
            Forensics = record.ReporteForense is null
                ? null
                : new ForensicsReportDto
                {
                    DetectedMimeType = record.ReporteForense.TipoMimeReal,
                    FileSizeBytes = record.ReporteForense.TamanoBytes,
                    DetectedSoftware = record.ReporteForense.SoftwareDetectado,
                    QrDecoded = record.ReporteForense.QrDecodificado,
                    MrzDecoded = record.ReporteForense.MrzDecodificado,
                    CrossCheckMatched = record.ReporteForense.CruceCoincidente
                }
        };
    }

    /// <inheritdoc />
    public async Task<RuleCatalogItemDto?> UpdateRuleMetadataAsync(
        string documentType,
        string ruleCode,
        UpdateRuleRequestDto request,
        CancellationToken cancellationToken = default)
    {
        if (_dbContext is null)
        {
            throw new DatabaseUnavailableException("El contexto de base de datos no está configurado.");
        }

        string normalizedType = documentType.Trim().ToLowerInvariant();
        string normalizedRule = ruleCode.Trim().ToUpperInvariant();

        try
        {
            ReglaValidacion? rule = await _dbContext.ReglasValidacion
                .Include(r => r.TipoDocumento)
                .FirstOrDefaultAsync(
                    r => r.TipoDocumento != null &&
                         r.TipoDocumento.Codigo.ToLower() == normalizedType &&
                         r.Codigo.ToUpper() == normalizedRule,
                    cancellationToken);

            if (rule is null)
            {
                return null;
            }

            if (request.Active.HasValue)
            {
                rule.Activa = request.Active.Value;
            }

            if (!string.IsNullOrWhiteSpace(request.Description))
            {
                rule.Descripcion = request.Description.Trim();
            }

            await _dbContext.SaveChangesAsync(cancellationToken);

            return new RuleCatalogItemDto
            {
                Id = rule.Id,
                DocumentType = rule.TipoDocumento!.Codigo,
                Code = rule.Codigo,
                Name = rule.Nombre,
                Description = rule.Descripcion,
                Active = rule.Activa
            };
        }
        catch (NpgsqlException ex)
        {
            throw new DatabaseUnavailableException("No fue posible actualizar la regla en la base de datos.", ex);
        }
    }

    /// <inheritdoc />
    public async Task<bool> DeleteValidationAsync(
        int id,
        CancellationToken cancellationToken = default)
    {
        if (_dbContext is null)
        {
            throw new DatabaseUnavailableException("El contexto de base de datos no está configurado.");
        }

        try
        {
            Validacion? record = await _dbContext.Validaciones
                .FirstOrDefaultAsync(v => v.Id == id, cancellationToken);

            if (record is null)
            {
                return false;
            }

            _dbContext.Validaciones.Remove(record);
            await _dbContext.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (NpgsqlException ex)
        {
            throw new DatabaseUnavailableException("No fue posible eliminar la validación en la base de datos.", ex);
        }
    }

    private async Task<(IDocumentValidator? Validator, ValidationResponseDto? ErrorResponse)> ResolveValidatorOrBuildErrorAsync(
        string? documentType,
        string correlationId,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(documentType))
        {
            return (null, new ValidationResponseDto
            {
                IsValid = false,
                DocumentType = string.Empty,
                ValidatedAtUtc = DateTime.UtcNow,
                Errors =
                [
                    new ValidationErrorDto
                    {
                        Field = "documentType",
                        Code = "REQUIRED_FIELD",
                        Message = "El campo 'documentType' es obligatorio para identificar las reglas a ejecutar."
                    }
                ]
            });
        }

        string normalizedType = documentType.Trim().ToLowerInvariant();

        if (normalizedType.Length > 64)
        {
            string truncatedType = normalizedType[..64];
            var invalidLengthResponse = new ValidationResponseDto
            {
                IsValid = false,
                DocumentType = truncatedType,
                ValidatedAtUtc = DateTime.UtcNow,
                Errors =
                [
                    new ValidationErrorDto
                    {
                        Field = "documentType",
                        Code = "INVALID_FORMAT",
                        Message = "El campo 'documentType' excede la longitud máxima permitida de 64 caracteres."
                    }
                ]
            };

            await TryPersistValidationResultAsync(invalidLengthResponse, correlationId, null, null, cancellationToken);
            return (null, invalidLengthResponse);
        }

        if (!_validatorsByType.TryGetValue(normalizedType, out IDocumentValidator? validator))
        {
            string supportedList = string.Join(", ", _validatorsByType.Keys);
            var unsupportedResponse = new ValidationResponseDto
            {
                IsValid = false,
                DocumentType = normalizedType,
                ValidatedAtUtc = DateTime.UtcNow,
                Errors =
                [
                    new ValidationErrorDto
                    {
                        Field = "documentType",
                        Code = "UNSUPPORTED_DOCUMENT_TYPE",
                        Message = $"El tipo de documento '{documentType}' no está soportado. Tipos válidos: {supportedList}."
                    }
                ]
            };

            await TryPersistValidationResultAsync(unsupportedResponse, correlationId, null, null, cancellationToken);
            return (null, unsupportedResponse);
        }

        return (validator, null);
    }

    private async Task<(List<ValidationErrorDto> Errors, FingerprintCandidate? Fingerprint)> EvaluateDocumentRulesAndHmacAsync(
        IDocumentValidator validator,
        JsonElement documentElement,
        IReadOnlySet<string> disabledRuleCodes,
        string correlationId,
        CancellationToken cancellationToken)
    {
        List<ValidationErrorDto> errors = validator.Validate(documentElement);

        // Omite las reglas marcadas como inactivas (Activa = false) en reglas_validacion vía PATCH
        if (disabledRuleCodes.Count > 0)
        {
            errors.RemoveAll(err => disabledRuleCodes.Contains(err.Code));
        }

        FingerprintCandidate? fingerprint = BuildFingerprintCandidate(validator.DocumentType, documentElement, errors);
        if (fingerprint is not null &&
            _fingerprintStore is not null &&
            !disabledRuleCodes.Contains(fingerprint.DuplicateErrorCode))
        {
            bool isDuplicate = await TryCheckDuplicateFingerprintAsync(fingerprint, correlationId, cancellationToken);
            if (isDuplicate)
            {
                errors.Add(new ValidationErrorDto
                {
                    Field = fingerprint.Field,
                    Code = fingerprint.DuplicateErrorCode,
                    Message = fingerprint.DuplicateMessage
                });
            }
        }

        return (errors, fingerprint);
    }

    private async Task<HashSet<string>> GetDisabledRuleCodesAsync(
        string documentType,
        CancellationToken cancellationToken)
    {
        if (_dbContext is null)
        {
            return [];
        }

        try
        {
            string normalizedType = documentType.Trim().ToLowerInvariant();
            List<string> disabledCodes = await _dbContext.ReglasValidacion
                .AsNoTracking()
                .Include(r => r.TipoDocumento)
                .Where(r => !r.Activa &&
                            r.TipoDocumento != null &&
                            r.TipoDocumento.Codigo.ToLower() == normalizedType)
                .Select(r => r.Codigo)
                .ToListAsync(cancellationToken);

            return new HashSet<string>(disabledCodes, StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                ex,
                "No se pudo consultar el estado de reglas en PostgreSQL; se aplican todas las reglas activas por defecto.");
            return [];
        }
    }

    private static bool TryParseDocumentJson(
        string? documentJson,
        out JsonElement? parsedDocument,
        out bool hasMissingDocumentNode,
        out int errorStatusCode,
        out string? errorCode,
        out string? errorMessage)
    {
        parsedDocument = null;
        hasMissingDocumentNode = false;
        errorStatusCode = StatusCodes.Status200OK;
        errorCode = null;
        errorMessage = null;

        if (string.IsNullOrWhiteSpace(documentJson))
        {
            hasMissingDocumentNode = true;
            return true;
        }

        if (Encoding.UTF8.GetByteCount(documentJson) > MaxDocumentJsonBytes)
        {
            errorStatusCode = StatusCodes.Status413PayloadTooLarge;
            errorCode = FeedbackCodes.DocumentJsonTooLarge;
            errorMessage = FeedbackMessages.Get(FeedbackCodes.DocumentJsonTooLarge).Message;
            return false;
        }

        try
        {
            using JsonDocument jsonDoc = JsonDocument.Parse(documentJson, new JsonDocumentOptions { MaxDepth = 16 });
            JsonElement root = jsonDoc.RootElement;

            if (root.ValueKind != JsonValueKind.Object)
            {
                hasMissingDocumentNode = true;
                return true;
            }

            // Soporta tanto el objeto plano { numeroCedula: ... } como el sobre completo enviado por DemoClient { documentType, document: { ... } }
            if (JsonElementHelper.TryGetPropertyIgnoreCase(root, "document", out JsonElement innerDoc))
            {
                if (innerDoc.ValueKind == JsonValueKind.Object)
                {
                    parsedDocument = innerDoc.Clone();
                }
                else
                {
                    hasMissingDocumentNode = true;
                }
                return true;
            }

            parsedDocument = root.Clone();
            return true;
        }
        catch (JsonException)
        {
            errorStatusCode = StatusCodes.Status400BadRequest;
            errorCode = FeedbackCodes.InvalidJsonFormat;
            errorMessage = FeedbackMessages.Get(FeedbackCodes.InvalidJsonFormat).Message;
            return false;
        }
    }

    private FingerprintCandidate? BuildFingerprintCandidate(
        string documentType,
        JsonElement documentElement,
        List<ValidationErrorDto> existingErrors)
    {
        if (string.Equals(documentType, "cedula_identidad", StringComparison.OrdinalIgnoreCase))
        {
            if (existingErrors.Any(e => string.Equals(e.Field, "numeroCedula", StringComparison.OrdinalIgnoreCase)))
            {
                return null;
            }

            if (!JsonElementHelper.TryGetNonEmptyString(documentElement, "numeroCedula", out string? rawCedula, out _) ||
                string.IsNullOrWhiteSpace(rawCedula))
            {
                return null;
            }

            string normalizedCedula = PanamanianCedulaNormalizer.Normalize(rawCedula);
            string hmac = _fingerprintService.ComputeIdentityHmac(normalizedCedula);

            return new FingerprintCandidate(
                IdentityHmacType,
                hmac,
                "numeroCedula",
                "DUPLICATE_DOCUMENT_DETECTED",
                "Ya existe una validación previa registrada para este documento de identidad.");
        }

        if (string.Equals(documentType, "factura_comercial", StringComparison.OrdinalIgnoreCase))
        {
            bool keyFieldHasError = existingErrors.Any(e =>
                string.Equals(e.Field, "rucEmisor", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(e.Field, "numeroFactura", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(e.Field, "fechaEmision", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(e.Field, "total", StringComparison.OrdinalIgnoreCase));

            if (keyFieldHasError)
            {
                return null;
            }

            if (!JsonElementHelper.TryGetNonEmptyString(documentElement, "rucEmisor", out string? rawRuc, out _) ||
                !JsonElementHelper.TryGetNonEmptyString(documentElement, "numeroFactura", out string? numeroFactura, out _) ||
                !JsonElementHelper.TryGetNonEmptyString(documentElement, "fechaEmision", out string? fechaEmision, out _) ||
                !JsonElementHelper.TryGetDecimal(documentElement, "total", out decimal total, out _))
            {
                return null;
            }

            if (!PanamaRucDvValidator.TryExtractRucAndDv(rawRuc, out string normalizedBaseRuc, out _))
            {
                return null;
            }

            string hmac = _fingerprintService.ComputeInvoiceCompositeHmac(
                normalizedBaseRuc,
                numeroFactura!,
                fechaEmision!,
                total);

            return new FingerprintCandidate(
                InvoiceCompositeHmacType,
                hmac,
                "numeroFactura",
                "DUPLICATE_INVOICE_COMPOSITE",
                "Ya existe una factura registrada con la misma combinación de RUC, número, fecha de emisión y total.");
        }

        return null;
    }

    private async Task<bool> TryCheckDuplicateFingerprintAsync(
        FingerprintCandidate candidate,
        string correlationId,
        CancellationToken cancellationToken)
    {
        if (_fingerprintStore is null)
        {
            return false;
        }

        try
        {
            return await _fingerprintStore.ExistsAsync(candidate.TipoHuella, candidate.ValorHash, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "Fallo al consultar duplicidad en huellas_documentales. CorrelationId={CorrelationId}",
                correlationId);

            if (_requirePersistence)
            {
                throw;
            }

            return false;
        }
    }

    private static HuellaDocumental CreateBusinessFingerprintEntity(
        string documentType,
        FingerprintCandidate candidate,
        DateTime timestampUtc) =>
        new()
        {
            CodigoTipoDocumento = documentType,
            TipoHuella = candidate.TipoHuella,
            ValorHash = candidate.ValorHash,
            FechaRegistroUtc = timestampUtc
        };

    private async Task TryPersistValidationResultAsync(
        ValidationResponseDto response,
        string correlationId,
        List<HuellaDocumental>? fingerprintsToPersist,
        ReporteForense? forensicReport,
        CancellationToken cancellationToken)
    {
        if (_dbContext is null)
        {
            if (_fingerprintStore is not null && fingerprintsToPersist is not null)
            {
                foreach (HuellaDocumental huella in fingerprintsToPersist)
                {
                    await _fingerprintStore.SaveAsync(huella, cancellationToken);
                }
            }

            return;
        }

        try
        {
            TipoDocumento? tipoDoc = await _dbContext.TiposDocumento
                .AsNoTracking()
                .FirstOrDefaultAsync(t => t.Codigo == response.DocumentType, cancellationToken);

            var detalles = response.Errors.Select(err => new DetalleError
            {
                Campo = err.Field,
                CodigoRegla = err.Code,
                Severidad = "Error",
                Mensaje = err.Message
            }).ToList();

            detalles.AddRange(response.Warnings.Select(warn => new DetalleError
            {
                Campo = warn.Field,
                CodigoRegla = warn.Code,
                Severidad = "Warning",
                Mensaje = warn.Message
            }));

            var validacionEntity = new Validacion
            {
                TipoDocumentoId = tipoDoc?.Id,
                CodigoTipoDocumento = response.DocumentType,
                EsValido = response.IsValid,
                TotalErrores = response.Errors.Count,
                TotalAdvertencias = response.Warnings.Count,
                NivelRiesgo = response.RiskLevel,
                PuntajeRiesgo = response.RiskScore,
                CorrelationId = string.IsNullOrWhiteSpace(correlationId) ? Guid.NewGuid().ToString("N") : correlationId,
                FechaValidacionUtc = response.ValidatedAtUtc,
                DetallesError = detalles,
                ReporteForense = forensicReport
            };

            if (fingerprintsToPersist is not null)
            {
                foreach (HuellaDocumental huella in fingerprintsToPersist)
                {
                    validacionEntity.HuellasDocumentales.Add(huella);
                }
            }

            _dbContext.Validaciones.Add(validacionEntity);
            await _dbContext.SaveChangesAsync(cancellationToken);
            response.ValidationId = validacionEntity.Id;
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "Fallo al persistir el resultado de validación en PostgreSQL. CorrelationId={CorrelationId}",
                correlationId);

            if (_requirePersistence)
            {
                throw;
            }
        }
    }

    private async Task<(JsonElement? ParsedDocument, JsonElement? CrossCheckDocument, Dictionary<string, object?>? ExtractedFields, bool HasMissingDocumentNode)>
        AutoExtractAndMergeDocumentAsync(
            string documentType,
            JsonElement? parsedDocument,
            bool hasMissingDocumentNode,
            FileForensicsAnalysisResult forensicsResult,
            DocumentExtractionResult codeExtraction,
            List<ValidationWarningDto> warnings,
            CancellationToken cancellationToken)
    {
        bool isEmptyManual = IsEmptyDocumentObject(parsedDocument);
        JsonElement? crossCheckDoc = isEmptyManual ? null : parsedDocument;

        if (forensicsResult.PrimaryBuffer is null)
        {
            return (parsedDocument, crossCheckDoc, null, hasMissingDocumentNode);
        }

        bool isInvoice = string.Equals(documentType, "factura_comercial", StringComparison.OrdinalIgnoreCase);
        bool isCedula = string.Equals(documentType, "cedula_identidad", StringComparison.OrdinalIgnoreCase);

        // 1. Factura PDF nativa (solo si el formulario llegó vacío)
        if (isInvoice && isEmptyManual &&
            string.Equals(forensicsResult.PrimaryBuffer.MimeType, "application/pdf", StringComparison.OrdinalIgnoreCase))
        {
            PdfTextExtractionResult pdfExtraction = _localPdfTextExtractor.ExtractInvoiceFields(forensicsResult.PrimaryBuffer);
            if (pdfExtraction.Success && pdfExtraction.DocumentElement.HasValue)
            {
                forensicsResult.Report.AutoExtracted = true;
                forensicsResult.Report.ExtractionSource = "LocalPdfTextExtractor";
                return (pdfExtraction.DocumentElement.Value, pdfExtraction.DocumentElement.Value, pdfExtraction.Fields, false);
            }

            if (!pdfExtraction.HasSelectableText && !_ocrExtractionProvider.IsConfigured)
            {
                warnings.Add(new ValidationWarningDto
                {
                    Field = "file.text",
                    Code = FeedbackCodes.PdfNoSelectableText,
                    Severity = "Info",
                    Message = "El PDF parece escaneado y no se pudo leer texto automáticamente. Completa los campos manualmente."
                });
            }
        }

        Dictionary<string, object?> merged = ExtractNonEmptyFields(parsedDocument);
        bool needsCedulaFields = isCedula && (isEmptyManual || merged.Count < 6);
        bool shouldRunOcr = _ocrExtractionProvider.IsConfigured && (isEmptyManual || needsCedulaFields);
        bool ocrAddedAny = false;
        string? ocrProviderName = null;

        // 2. OCR en RAM sobre el archivo principal (anverso de cédula o imagen de factura)
        if (shouldRunOcr)
        {
            OcrExtractionResult ocrResult = await _ocrExtractionProvider.ExtractFieldsAsync(
                documentType,
                forensicsResult.PrimaryBuffer,
                cancellationToken);

            if (ocrResult.Success && ocrResult.Fields.Count > 0)
            {
                ocrAddedAny = MergeMissingFields(merged, ocrResult.Fields);
                if (ocrAddedAny)
                {
                    ocrProviderName = ocrResult.ProviderName;
                    crossCheckDoc = JsonSerializer.SerializeToElement(merged);
                }
            }
        }

        // 3. Respaldo determinista desde QR/PDF417/MRZ del reverso de cédula (sin contaminar crossCheckDoc)
        bool backAddedAny = false;
        if (isCedula && codeExtraction.IdentityBack is not null && (isEmptyManual || merged.Count < 6))
        {
            backAddedAny = MergeMissingFields(merged, codeExtraction.IdentityBack.ToDocumentFields());
        }

        if (!ocrAddedAny && !backAddedAny)
        {
            return (parsedDocument, crossCheckDoc, null, hasMissingDocumentNode);
        }

        forensicsResult.Report.AutoExtracted = true;
        forensicsResult.Report.ExtractionSource = (ocrAddedAny, backAddedAny) switch
        {
            (true, true) => $"{ocrProviderName}+QrMrzBack",
            (true, false) => ocrProviderName,
            _ => "QrMrzBackExtractor"
        };

        if (isCedula && !merged.ContainsKey("fechaExpedicion"))
        {
            warnings.Add(new ValidationWarningDto
            {
                Field = "fechaExpedicion",
                Code = FeedbackCodes.IdentityPartialAutoExtract,
                Severity = "Info",
                Message = "Se autocompletaron los datos disponibles del documento; completa manualmente la fecha de expedición."
            });
        }

        JsonElement mergedElement = JsonSerializer.SerializeToElement(merged);
        return (mergedElement, crossCheckDoc, merged, false);
    }

    private static Dictionary<string, object?> ExtractNonEmptyFields(JsonElement? element)
    {
        var result = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        if (!element.HasValue || element.Value.ValueKind != JsonValueKind.Object)
        {
            return result;
        }

        foreach (JsonProperty prop in element.Value.EnumerateObject())
        {
            object? val = prop.Value.ValueKind switch
            {
                JsonValueKind.String when !string.IsNullOrWhiteSpace(prop.Value.GetString()) => prop.Value.GetString()!.Trim(),
                JsonValueKind.Number when prop.Value.TryGetDecimal(out decimal dec) => dec,
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                _ => null
            };

            if (val is not null)
            {
                result[prop.Name] = val;
            }
        }

        return result;
    }

    private static bool MergeMissingFields(Dictionary<string, object?> target, Dictionary<string, object?> source)
    {
        bool addedAny = false;
        foreach (KeyValuePair<string, object?> kv in source)
        {
            if (kv.Value is null || (kv.Value is string s && string.IsNullOrWhiteSpace(s)))
            {
                continue;
            }

            if (!target.ContainsKey(kv.Key))
            {
                target[kv.Key] = kv.Value;
                addedAny = true;
            }
        }

        return addedAny;
    }

    private static bool IsEmptyDocumentObject(JsonElement? element)
    {
        if (!element.HasValue || element.Value.ValueKind != JsonValueKind.Object)
        {
            return true;
        }

        foreach (JsonProperty prop in element.Value.EnumerateObject())
        {
            JsonElement val = prop.Value;
            bool hasContent = val.ValueKind switch
            {
                JsonValueKind.Null or JsonValueKind.Undefined => false,
                JsonValueKind.String => !string.IsNullOrWhiteSpace(val.GetString()),
                _ => true
            };

            if (hasContent)
            {
                return false;
            }
        }

        return true;
    }

    private static string ResolveRiskLevel(int score) => score switch
    {
        >= 50 => "High",
        >= 25 => "Medium",
        _ => "Low"
    };

    private sealed record FingerprintCandidate(
        string TipoHuella,
        string ValorHash,
        string Field,
        string DuplicateErrorCode,
        string DuplicateMessage);
}
