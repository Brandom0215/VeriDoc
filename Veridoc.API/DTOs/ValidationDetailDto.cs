using System.Text.Json.Serialization;

namespace Veridoc.API.DTOs;

/// <summary>
/// Contrato de salida detallado para consultar una validación específica almacenada en PostgreSQL (<c>GET /api/validations/{id}</c>),
/// incluyendo advertencias y diagnóstico forense sin exponer datos personales (Ley 81 de 2019).
/// </summary>
public class ValidationDetailDto : ValidationHistoryItemDto
{
    /// <summary>
    /// Lista de advertencias forenses registradas durante la ejecución.
    /// </summary>
    public List<ValidationWarningDto> Warnings { get; set; } = new();

    /// <summary>
    /// Metadatos forenses técnicos del archivo analizado en RAM (<c>null</c> para validaciones JSON puras).
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ForensicsReportDto? Forensics { get; set; }

    /// <summary>
    /// Cantidad de huellas criptográficas o perceptuales asociadas a la validación.
    /// </summary>
    public int FingerprintCount { get; set; }
}
