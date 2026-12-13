using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Veridoc.API.DTOs;
using Veridoc.API.Feedback;
using Veridoc.API.Services;

namespace Veridoc.API.Controllers;

/// <summary>
/// Controlador REST encargado de exponer los endpoints de validación documental, consulta de reglas soportadas
/// e historial de auditoría en PostgreSQL.
/// Mantiene responsabilidades delgadas delegando la lógica de negocio a <see cref="IValidationService"/>.
/// </summary>
[ApiController]
[Route("api/validations")]
[Produces("application/json")]
public class ValidationsController : ControllerBase
{
    private readonly IValidationService _validationService;

    /// <summary>
    /// Inicializa una nueva instancia de <see cref="ValidationsController"/>.
    /// </summary>
    /// <param name="validationService">Servicio orquestador de validaciones documentales.</param>
    public ValidationsController(IValidationService validationService)
    {
        _validationService = validationService;
    }

    /// <summary>
    /// Evalúa un documento estructurado en JSON según las reglas correspondientes a su tipo documental.
    /// </summary>
    /// <param name="request">Objeto JSON con el tipo de documento (<c>documentType</c>) y sus campos (<c>document</c>).</param>
    /// <param name="cancellationToken">Token de cancelación de la petición HTTP.</param>
    /// <returns>
    /// Devuelve <c>200 OK</c> con <see cref="ValidationResponseDto"/> indicando si el documento es válido o detallando los errores de reglas.
    /// </returns>
    [HttpPost]
    [Consumes("application/json")]
    [RequestSizeLimit(65_536)]
    [ProducesResponseType(typeof(ValidationResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponseDto), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorResponseDto), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponseDto), StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ApiErrorResponseDto), StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult<ValidationResponseDto>> ValidateDocument(
        [FromBody] ValidationRequestDto? request,
        CancellationToken cancellationToken)
    {
        if (request is null)
        {
            return BadRequest(ApiErrorFactory.Create(
                FeedbackCodes.EmptyRequestBody,
                HttpContext.TraceIdentifier));
        }

        ValidationResponseDto result = await _validationService.ValidateDocumentAsync(
            request,
            HttpContext.TraceIdentifier,
            cancellationToken);

        return Ok(result);
    }

    /// <summary>
    /// Evalúa un documento combinando análisis forense en memoria RAM sobre archivos adjuntos (PDF, JPEG o PNG)
    /// con la validación determinista de sus reglas de negocio (Fase 2 v2.0).
    /// </summary>
    /// <param name="request">Formulario multipart con <c>documentType</c>, <c>documentJson</c>, <c>file</c> y <c>backFile</c> opcional.</param>
    /// <param name="cancellationToken">Token de cancelación de la petición HTTP.</param>
    /// <returns>
    /// Devuelve <c>200 OK</c> con el diagnóstico forense y resultado de reglas, o <c>400</c>/<c>413</c>/<c>415</c> si el archivo es inválido.
    /// </returns>
    [HttpPost("with-file")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(21_102_592)]
    [EnableRateLimiting("WithFileUpload")]
    [ProducesResponseType(typeof(ValidationResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponseDto), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorResponseDto), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponseDto), StatusCodes.Status413PayloadTooLarge)]
    [ProducesResponseType(typeof(ApiErrorResponseDto), StatusCodes.Status415UnsupportedMediaType)]
    [ProducesResponseType(typeof(ApiErrorResponseDto), StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ApiErrorResponseDto), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> ValidateDocumentWithFile(
        [FromForm] ValidationWithFileRequestDto request,
        CancellationToken cancellationToken)
    {
        ValidationWithFileOutcome outcome = await _validationService.ValidateDocumentWithFileAsync(
            request.DocumentType,
            request.DocumentJson,
            request.File,
            request.BackFile,
            HttpContext.TraceIdentifier,
            cancellationToken);

        if (outcome.StatusCode == StatusCodes.Status200OK && outcome.Response is not null)
        {
            return Ok(outcome.Response);
        }

        return StatusCode(outcome.StatusCode, outcome.ErrorResponse);
    }

    /// <summary>
    /// Obtiene el listado de tipos de documentos soportados, campos esperados y catálogo de reglas sincronizado con PostgreSQL.
    /// </summary>
    /// <param name="cancellationToken">Token de cancelación de la petición HTTP.</param>
    /// <returns>Lista de tipos de documentos y reglas configuradas.</returns>
    [HttpGet("document-types")]
    [ProducesResponseType(typeof(IReadOnlyList<DocumentTypeMetadataDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponseDto), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<IReadOnlyList<DocumentTypeMetadataDto>>> GetSupportedDocumentTypes(
        CancellationToken cancellationToken = default)
    {
        IReadOnlyList<DocumentTypeMetadataDto> documentTypes =
            await _validationService.GetSupportedDocumentTypesAsync(cancellationToken);
        return Ok(documentTypes);
    }

    /// <summary>
    /// Consulta el historial reciente de validaciones almacenado en PostgreSQL (sin datos personales de los documentos).
    /// </summary>
    /// <param name="limit">Cantidad máxima de registros a consultar (por defecto 20, máximo 100).</param>
    /// <param name="cancellationToken">Token de cancelación de la petición HTTP.</param>
    /// <returns>Lista de ejecuciones de validación registradas en la base de datos.</returns>
    [HttpGet("history")]
    [ProducesResponseType(typeof(IReadOnlyList<ValidationHistoryItemDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponseDto), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponseDto), StatusCodes.Status500InternalServerError)]
    [ProducesResponseType(typeof(ApiErrorResponseDto), StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<IReadOnlyList<ValidationHistoryItemDto>>> GetValidationHistory(
        [FromQuery] int limit = 20,
        CancellationToken cancellationToken = default)
    {
        IReadOnlyList<ValidationHistoryItemDto> history = await _validationService.GetValidationHistoryAsync(
            limit,
            cancellationToken);

        return Ok(history);
    }

    /// <summary>
    /// Consulta el detalle completo de una validación específica por su ID en PostgreSQL,
    /// incluyendo errores, advertencias y reporte forense (sin datos personales).
    /// </summary>
    /// <param name="id">Identificador único de la validación (> 0).</param>
    /// <param name="cancellationToken">Token de cancelación de la petición HTTP.</param>
    /// <returns>Detalle de la validación (<c>200 OK</c>) o <c>404 Not Found</c> si no existe.</returns>
    [HttpGet("{id:int}")]
    [ProducesResponseType(typeof(ValidationDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponseDto), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorResponseDto), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponseDto), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorResponseDto), StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<ValidationDetailDto>> GetValidationById(
        [FromRoute] int id,
        CancellationToken cancellationToken = default)
    {
        if (id <= 0)
        {
            return BadRequest(ApiErrorFactory.Create(
                FeedbackCodes.InvalidRequestFormat,
                HttpContext.TraceIdentifier,
                "El identificador de validación debe ser un entero positivo mayor que cero."));
        }

        ValidationDetailDto? detail = await _validationService.GetValidationByIdAsync(id, cancellationToken);
        if (detail is null)
        {
            return NotFound(ApiErrorFactory.Create(
                FeedbackCodes.ValidationNotFound,
                HttpContext.TraceIdentifier));
        }

        return Ok(detail);
    }

    /// <summary>
    /// Actualiza parcialmente el estado (<c>active</c>) o la descripción (<c>description</c>) de una regla
    /// del catálogo persistido en PostgreSQL (<c>reglas_validacion</c>).
    /// </summary>
    /// <param name="documentType">Código del tipo documental (ej. <c>cedula_identidad</c> o <c>factura_comercial</c>).</param>
    /// <param name="ruleCode">Código técnico de la regla (ej. <c>DOCUMENT_EXPIRED</c>).</param>
    /// <param name="request">Campos a modificar.</param>
    /// <param name="cancellationToken">Token de cancelación.</param>
    /// <returns>Metadatos actualizados de la regla (<c>200 OK</c>) o <c>404 Not Found</c>.</returns>
    [HttpPatch("document-types/{documentType}/rules/{ruleCode}")]
    [Consumes("application/json")]
    [ProducesResponseType(typeof(RuleCatalogItemDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponseDto), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorResponseDto), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponseDto), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorResponseDto), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorResponseDto), StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<RuleCatalogItemDto>> UpdateRuleMetadata(
        [FromRoute] string documentType,
        [FromRoute] string ruleCode,
        [FromBody] UpdateRuleRequestDto? request,
        CancellationToken cancellationToken = default)
    {
        if (request is null || (!request.Active.HasValue && string.IsNullOrWhiteSpace(request.Description)))
        {
            return BadRequest(ApiErrorFactory.Create(
                FeedbackCodes.InvalidRequestFormat,
                HttpContext.TraceIdentifier,
                "Debe proporcionar al menos el campo 'active' o una 'description' no vacía para actualizar la regla."));
        }

        if (request.Description is not null && request.Description.Trim().Length > 500)
        {
            return BadRequest(ApiErrorFactory.Create(
                FeedbackCodes.InvalidRequestFormat,
                HttpContext.TraceIdentifier,
                "La descripción de la regla no puede superar los 500 caracteres."));
        }

        RuleCatalogItemDto? updated = await _validationService.UpdateRuleMetadataAsync(
            documentType,
            ruleCode,
            request,
            cancellationToken);

        if (updated is null)
        {
            return NotFound(ApiErrorFactory.Create(
                FeedbackCodes.RuleNotFound,
                HttpContext.TraceIdentifier));
        }

        return Ok(updated);
    }

    /// <summary>
    /// Elimina un registro de validación del historial en PostgreSQL junto con sus errores,
    /// huellas documentales y reporte forense asociados (<c>ON DELETE CASCADE</c>), cumpliendo políticas de retención Ley 81.
    /// </summary>
    /// <param name="id">Identificador único de la validación a eliminar (> 0).</param>
    /// <param name="cancellationToken">Token de cancelación.</param>
    /// <returns><c>204 No Content</c> si fue eliminada, o <c>404 Not Found</c> si no existe.</returns>
    [HttpDelete("{id:int}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ApiErrorResponseDto), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorResponseDto), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponseDto), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorResponseDto), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorResponseDto), StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> DeleteValidation(
        [FromRoute] int id,
        CancellationToken cancellationToken = default)
    {
        if (id <= 0)
        {
            return BadRequest(ApiErrorFactory.Create(
                FeedbackCodes.InvalidRequestFormat,
                HttpContext.TraceIdentifier,
                "El identificador de validación debe ser un entero positivo mayor que cero."));
        }

        bool deleted = await _validationService.DeleteValidationAsync(id, cancellationToken);
        if (!deleted)
        {
            return NotFound(ApiErrorFactory.Create(
                FeedbackCodes.ValidationNotFound,
                HttpContext.TraceIdentifier));
        }

        return NoContent();
    }
}
