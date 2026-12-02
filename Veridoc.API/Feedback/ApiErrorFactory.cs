using System.Text.Json;
using Veridoc.API.DTOs;

namespace Veridoc.API.Feedback;

/// <summary>Fábrica única para construir y escribir respuestas de error estandarizadas.</summary>
public static class ApiErrorFactory
{
    // Reutiliza opciones JSON para evitar asignaciones por cada error
    private static readonly JsonSerializerOptions CamelCaseJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    /// <summary>Crea un DTO de error usando el catálogo central.</summary>
    public static ApiErrorResponseDto Create(
        string errorCode,
        string correlationId,
        string? messageOverride = null,
        string? actionHintOverride = null)
    {
        FeedbackEntry entry = FeedbackMessages.Get(errorCode);

        return new ApiErrorResponseDto
        {
            ErrorCode = errorCode,
            Category = entry.Category,
            Message = string.IsNullOrWhiteSpace(messageOverride) ? entry.Message : messageOverride,
            ActionHint = string.IsNullOrWhiteSpace(actionHintOverride) ? entry.ActionHint : actionHintOverride,
            CorrelationId = correlationId,
            TimestampUtc = DateTime.UtcNow
        };
    }

    /// <summary>Escribe una respuesta HTTP de error en JSON desde middlewares.</summary>
    public static async Task WriteErrorAsync(
        HttpContext context,
        int statusCode,
        string errorCode,
        string? correlationId = null,
        string? messageOverride = null,
        CancellationToken cancellationToken = default)
    {
        if (context.Response.HasStarted)
        {
            return;
        }

        context.Response.Clear();
        context.Response.StatusCode = statusCode;
        context.Response.ContentType = "application/json; charset=utf-8";

        ApiErrorResponseDto payload = Create(
            errorCode,
            correlationId ?? context.TraceIdentifier,
            messageOverride);

        string json = JsonSerializer.Serialize(payload, CamelCaseJsonOptions);
        await context.Response.WriteAsync(json, cancellationToken);
    }
}
