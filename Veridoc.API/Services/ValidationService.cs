using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Veridoc.API.Data;
using Veridoc.API.DTOs;
using Veridoc.API.Models;
using Veridoc.API.Validators;

namespace Veridoc.API.Services;

/// <summary>
/// Implementación del servicio orquestador de validaciones documentales.
/// Selecciona dinámicamente el validador correspondiente al tipo de documento, ejecuta todas sus reglas,
/// verifica duplicidad mediante huellas <c>HMAC-SHA256</c> y persiste el historial de auditoría en PostgreSQL
/// respetando la minimización de datos (Ley 81 de 2019).
/// </summary>
public class ValidationService : IValidationService
{
    private const string IdentityHmacType = "IDENTITY_HMAC";
    private const string InvoiceCompositeHmacType = "INVOICE_COMPOSITE_HMAC";

    private readonly Dictionary<string, IDocumentValidator> _validatorsByType;
    private readonly ILogger<ValidationService> _logger;
    private readonly VeridocDbContext? _dbContext;
    private readonly IFingerprintService _fingerprintService;
    private readonly IDocumentFingerprintStore? _fingerprintStore;
    private readonly bool _requirePersistence;

    /// <summary>
    /// Inicializa una nueva instancia de <see cref="ValidationService"/>.
    /// </summary>
    /// <param name="validators">Colección de validadores documentales registrados en el contenedor de dependencias.</param>
    /// <param name="logger">Servicio de registro de eventos de validación (sin almacenar datos sensibles).</param>
    /// <param name="dbContext">Contexto opcional de Entity Framework Core para persistencia en PostgreSQL.</param>
    /// <param name="configuration">Configuración de la aplicación para determinar políticas de persistencia y clave HMAC.</param>
    /// <param name="fingerprintService">Servicio opcional para generación de huellas HMAC-SHA256.</param>
    /// <param name="fingerprintStore">Almacén opcional de huellas documentales (por defecto usa EF Core cuando existe <paramref name="dbContext"/>).</param>
    public ValidationService(
        IEnumerable<IDocumentValidator> validators,
        ILogger<ValidationService> logger,
        VeridocDbContext? dbContext = null,
        IConfiguration? configuration = null,
        IFingerprintService? fingerprintService = null,
        IDocumentFingerprintStore? fingerprintStore = null)
    {
        _validatorsByType = validators.ToDictionary(
            v => v.DocumentType,
            v => v,
            StringComparer.OrdinalIgnoreCase);
        _logger = logger;
        _dbContext = dbContext;
        _fingerprintService = fingerprintService ?? new FingerprintService(configuration);
        _fingerprintStore = fingerprintStore ?? (dbContext is not null ? new EfDocumentFingerprintStore(dbContext) : null);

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
        // 1. Verificar que se haya indicado el tipo de documento
        if (string.IsNullOrWhiteSpace(request.DocumentType))
        {
            return new ValidationResponseDto
            {
                IsValid = false,
                DocumentType = string.Empty,
                ValidatedAtUtc = DateTime.UtcNow,
                Errors = new List<ValidationErrorDto>
                {
                    new()
                    {
                        Field = "documentType",
                        Code = "REQUIRED_FIELD",
                        Message = "El campo 'documentType' es obligatorio para identificar las reglas a ejecutar."
                    }
                }
            };
        }

        string normalizedType = request.DocumentType.Trim().ToLowerInvariant();

        // Protección contra desbordamiento de columna varchar(64) e inyección de cadenas extensas
        if (normalizedType.Length > 64)
        {
            string truncatedType = normalizedType[..64];
            var invalidLengthResponse = new ValidationResponseDto
            {
                IsValid = false,
                DocumentType = truncatedType,
                ValidatedAtUtc = DateTime.UtcNow,
                Errors = new List<ValidationErrorDto>
                {
                    new()
                    {
                        Field = "documentType",
                        Code = "INVALID_FORMAT",
                        Message = "El campo 'documentType' excede la longitud máxima permitida de 64 caracteres."
                    }
                }
            };

            await TryPersistValidationResultAsync(invalidLengthResponse, correlationId, null, cancellationToken);
            return invalidLengthResponse;
        }

        // 2. Comprobar que el tipo de documento esté soportado
        if (!_validatorsByType.TryGetValue(normalizedType, out IDocumentValidator? validator))
        {
            string supportedList = string.Join(", ", _validatorsByType.Keys);
            var unsupportedResponse = new ValidationResponseDto
            {
                IsValid = false,
                DocumentType = normalizedType,
                ValidatedAtUtc = DateTime.UtcNow,
                Errors = new List<ValidationErrorDto>
                {
                    new()
                    {
                        Field = "documentType",
                        Code = "UNSUPPORTED_DOCUMENT_TYPE",
                        Message = $"El tipo de documento '{request.DocumentType}' no está soportado. Tipos válidos: {supportedList}."
                    }
                }
            };

            await TryPersistValidationResultAsync(unsupportedResponse, correlationId, null, cancellationToken);
            return unsupportedResponse;
        }

        // 3. Verificar que el nodo 'document' exista y sea un objeto JSON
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
                Errors = new List<ValidationErrorDto>
                {
                    new()
                    {
                        Field = "document",
                        Code = "REQUIRED_FIELD",
                        Message = "El campo 'document' es obligatorio y debe ser un objeto JSON con los datos del documento."
                    }
                }
            };

            await TryPersistValidationResultAsync(missingDocumentResponse, correlationId, null, cancellationToken);
            return missingDocumentResponse;
        }

        // 4. Ejecutar todas las reglas del validador correspondiente
        List<ValidationErrorDto> errors = validator.Validate(request.Document.Value);

        // 5. Verificar duplicidad mediante huella criptográfica HMAC-SHA256 sin PII (ADR-009 / Ley 81)
        FingerprintCandidate? fingerprint = BuildFingerprintCandidate(validator.DocumentType, request.Document.Value, errors);
        if (fingerprint is not null && _fingerprintStore is not null)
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

        bool isValid = errors.Count == 0;

        // Registro de observabilidad sin datos personales (Ley 81 de 2019)
        _logger.LogInformation(
            "Validación completada para tipo '{DocumentType}'. Resultado IsValid={IsValid}, Errores={ErrorCount}, CorrelationId={CorrelationId}",
            validator.DocumentType,
            isValid,
            errors.Count,
            correlationId);

        var response = new ValidationResponseDto
        {
            IsValid = isValid,
            DocumentType = validator.DocumentType,
            ValidatedAtUtc = DateTime.UtcNow,
            Errors = errors
        };

        // 6. Persistir el resultado de auditoría y la huella HMAC (solo si el documento es válido) sin datos personales
        FingerprintCandidate? fingerprintToPersist = isValid ? fingerprint : null;
        await TryPersistValidationResultAsync(response, correlationId, fingerprintToPersist, cancellationToken);

        return response;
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
    public async Task<IReadOnlyList<ValidationHistoryItemDto>> GetValidationHistoryAsync(
        int limit = 20,
        CancellationToken cancellationToken = default)
    {
        if (_dbContext is null)
        {
            throw new InvalidOperationException("El contexto de base de datos PostgreSQL no está disponible.");
        }

        int safeLimit = Math.Clamp(limit, 1, 100);

        List<Validacion> records = await _dbContext.Validaciones
            .AsNoTracking()
            .Include(v => v.DetallesError)
            .OrderByDescending(v => v.FechaValidacionUtc)
            .Take(safeLimit)
            .ToListAsync(cancellationToken);

        return records.Select(r => new ValidationHistoryItemDto
        {
            Id = r.Id,
            DocumentType = r.CodigoTipoDocumento,
            IsValid = r.EsValido,
            ErrorCount = r.TotalErrores,
            CorrelationId = r.CorrelationId,
            ValidatedAtUtc = r.FechaValidacionUtc,
            Errors = r.DetallesError.Select(d => new ValidationErrorDto
            {
                Field = d.Campo,
                Code = d.CodigoRegla,
                Message = d.Mensaje
            }).ToList()
        }).ToList();
    }

    /// <summary>
    /// Construye la huella criptográfica <c>HMAC-SHA256</c> candidata según el tipo documental
    /// únicamente cuando los campos clave superaron la validación sintáctica.
    /// </summary>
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

    /// <summary>
    /// Guarda el registro de validación, sus errores y, si aplica, la huella documental HMAC en PostgreSQL.
    /// Si <c>_requirePersistence</c> es <c>true</c>, propaga cualquier excepción de base de datos para que
    /// <see cref="Middlewares.GlobalExceptionMiddleware"/> devuelva un HTTP 500 controlado.
    /// </summary>
    private async Task TryPersistValidationResultAsync(
        ValidationResponseDto response,
        string correlationId,
        FingerprintCandidate? fingerprintToPersist,
        CancellationToken cancellationToken)
    {
        // Escenario sin DbContext pero con almacén de huellas inyectado (pruebas unitarias de duplicidad)
        if (_dbContext is null)
        {
            if (_fingerprintStore is not null && fingerprintToPersist is not null)
            {
                await _fingerprintStore.SaveAsync(new HuellaDocumental
                {
                    CodigoTipoDocumento = response.DocumentType,
                    TipoHuella = fingerprintToPersist.TipoHuella,
                    ValorHash = fingerprintToPersist.ValorHash,
                    FechaRegistroUtc = response.ValidatedAtUtc
                }, cancellationToken);
            }

            return;
        }

        try
        {
            TipoDocumento? tipoDoc = await _dbContext.TiposDocumento
                .AsNoTracking()
                .FirstOrDefaultAsync(t => t.Codigo == response.DocumentType, cancellationToken);

            var validacionEntity = new Validacion
            {
                TipoDocumentoId = tipoDoc?.Id,
                CodigoTipoDocumento = response.DocumentType,
                EsValido = response.IsValid,
                TotalErrores = response.Errors.Count,
                CorrelationId = string.IsNullOrWhiteSpace(correlationId) ? Guid.NewGuid().ToString("N") : correlationId,
                FechaValidacionUtc = response.ValidatedAtUtc,
                DetallesError = response.Errors.Select(err => new DetalleError
                {
                    Campo = err.Field,
                    CodigoRegla = err.Code,
                    Mensaje = err.Message
                }).ToList()
            };

            if (fingerprintToPersist is not null)
            {
                validacionEntity.HuellasDocumentales.Add(new HuellaDocumental
                {
                    CodigoTipoDocumento = response.DocumentType,
                    TipoHuella = fingerprintToPersist.TipoHuella,
                    ValorHash = fingerprintToPersist.ValorHash,
                    FechaRegistroUtc = response.ValidatedAtUtc
                });
            }

            _dbContext.Validaciones.Add(validacionEntity);
            await _dbContext.SaveChangesAsync(cancellationToken);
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

    private sealed record FingerprintCandidate(
        string TipoHuella,
        string ValorHash,
        string Field,
        string DuplicateErrorCode,
        string DuplicateMessage);
}
