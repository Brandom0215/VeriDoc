using Microsoft.AspNetCore.Http;
using Veridoc.API.DTOs;

namespace Veridoc.API.Services;

/// <summary>
/// Contrato del servicio de negocio encargado de coordinar la validación de documentos,
/// el análisis forense en memoria (v2.0), el registro del historial en PostgreSQL y la consulta de reglas soportadas.
/// </summary>
public interface IValidationService
{
    /// <summary>
    /// Procesa una solicitud de validación JSON identificando el tipo documental, ejecutando sus reglas asociadas
    /// y registrando el resultado en PostgreSQL cuando la persistencia está activa.
    /// </summary>
    /// <param name="request">Datos de entrada con el tipo de documento y su estructura JSON.</param>
    /// <param name="correlationId">Identificador de correlación de la petición para trazabilidad.</param>
    /// <param name="cancellationToken">Token de cancelación de la operación asíncrona.</param>
    /// <returns>Resultado estructurado de la validación con la lista de errores detectados.</returns>
    Task<ValidationResponseDto> ValidateDocumentAsync(
        ValidationRequestDto request,
        string correlationId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Procesa una solicitud multipart combinando análisis forense 100 % en RAM (PDF/imágenes)
    /// y validación determinista de reglas de negocio sobre <paramref name="documentJson"/>.
    /// </summary>
    /// <param name="documentType">Tipo documental (<c>cedula_identidad</c> o <c>factura_comercial</c>).</param>
    /// <param name="documentJson">Cadena JSON con los datos declarados del documento.</param>
    /// <param name="file">Archivo principal (anverso en cédula o factura completa).</param>
    /// <param name="backFile">Archivo opcional de reverso (para cédula de identidad).</param>
    /// <param name="correlationId">Identificador de correlación HTTP.</param>
    /// <param name="cancellationToken">Token de cancelación.</param>
    /// <returns>Resultado de la operación (respuesta <c>200 OK</c> o rechazo controlado <c>400</c>/<c>413</c>/<c>415</c>).</returns>
    Task<ValidationWithFileOutcome> ValidateDocumentWithFileAsync(
        string? documentType,
        string? documentJson,
        IFormFile? file,
        IFormFile? backFile,
        string correlationId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Obtiene el catálogo de todos los tipos de documentos soportados y sus reglas configuradas.
    /// </summary>
    /// <returns>Colección de metadatos de tipos documentales y sus reglas.</returns>
    IReadOnlyList<DocumentTypeMetadataDto> GetSupportedDocumentTypes();

    /// <summary>
    /// Consulta en PostgreSQL el historial reciente de validaciones realizadas junto con sus errores asociados.
    /// </summary>
    /// <param name="limit">Cantidad máxima de registros a devolver (entre 1 y 100).</param>
    /// <param name="cancellationToken">Token de cancelación de la operación asíncrona.</param>
    /// <returns>Lista ordenada desde la validación más reciente hasta la más antigua.</returns>
    Task<IReadOnlyList<ValidationHistoryItemDto>> GetValidationHistoryAsync(
        int limit = 20,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Resultado de la orquestación multipart (<c>POST /api/validations/with-file</c>),
/// diferenciando rechazos de protocolo (<c>400</c>/<c>413</c>/<c>415</c>) de respuestas de evaluación (<c>200 OK</c>).
/// </summary>
public sealed class ValidationWithFileOutcome
{
    /// <summary>
    /// Código de estado HTTP cuando la petición debe rechazarse antes o durante el análisis del archivo.
    /// </summary>
    public int StatusCode { get; init; } = StatusCodes.Status200OK;

    /// <summary>
    /// Cuerpo de respuesta de validación cuando <see cref="StatusCode"/> es <c>200</c>.
    /// </summary>
    public ValidationResponseDto? Response { get; init; }

    /// <summary>
    /// Cuerpo de error de protocolo cuando <see cref="StatusCode"/> es <c>400</c>, <c>413</c> o <c>415</c>.
    /// </summary>
    public ApiErrorResponseDto? ErrorResponse { get; init; }
}
