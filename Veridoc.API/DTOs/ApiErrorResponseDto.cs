using System.Text.Json.Serialization;

namespace Veridoc.API.DTOs;

/// <summary>
/// Contrato estándar para respuestas de error técnico (500/503), autenticación (401) o solicitudes inválidas (400/413/415/429).
/// </summary>
public class ApiErrorResponseDto
{
    /// <summary>Código interno del tipo de error.</summary>
    public string ErrorCode { get; set; } = string.Empty;

    /// <summary>Categoría general del problema (connection, auth, file, data, system).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Category { get; set; }

    /// <summary>Mensaje sencillo y discreto para el usuario final.</summary>
    public string Message { get; set; } = string.Empty;

    /// <summary>Sugerencia breve sobre qué puede hacer el usuario para resolverlo.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ActionHint { get; set; }

    /// <summary>Identificador de trazabilidad de la solicitud.</summary>
    public string CorrelationId { get; set; } = string.Empty;

    /// <summary>Fecha y hora UTC del evento.</summary>
    public DateTime TimestampUtc { get; set; } = DateTime.UtcNow;
}
