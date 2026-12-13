using System.Text.Json.Serialization;

namespace Veridoc.API.DTOs;

/// <summary>
/// Contrato de salida que devuelve el resultado de evaluar un documento contra las reglas configuradas
/// y, cuando se adjunta un archivo, el diagnóstico forense en memoria (v2.0).
/// </summary>
public class ValidationResponseDto
{
    /// <summary>
    /// Identificador único asignado en PostgreSQL cuando la validación fue persistida (<c>null</c> sin base de datos).
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? ValidationId { get; set; }

    /// <summary>
    /// Indica si el documento cumplió todas las reglas de validación (<c>true</c>) o si presentó algún incumplimiento (<c>false</c>).
    /// </summary>
    public bool IsValid { get; set; }

    /// <summary>
    /// Identificador del tipo de documento que fue evaluado.
    /// </summary>
    public string DocumentType { get; set; } = string.Empty;

    /// <summary>
    /// Fecha y hora en formato UTC en que se procesó la validación.
    /// </summary>
    public DateTime ValidatedAtUtc { get; set; } = DateTime.UtcNow;

    /// <summary>
    /// Nivel cualitativo de riesgo antifraude (<c>Low</c>, <c>Medium</c>, <c>High</c>).
    /// </summary>
    public string RiskLevel { get; set; } = "Low";

    /// <summary>
    /// Puntaje numérico de riesgo antifraude en escala de <c>0</c> a <c>100</c>.
    /// </summary>
    public int RiskScore { get; set; }

    /// <summary>
    /// Reporte técnico forense del archivo analizado en RAM (<c>null</c> en solicitudes JSON puras).
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ForensicsReportDto? Forensics { get; set; }

    /// <summary>
    /// Campos extraídos automáticamente desde un PDF nativo u OCR para autocompletar el cliente.
    /// Solo viaja en la respuesta HTTP y nunca se persiste en base de datos ni logs (Ley 81 de 2019).
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, object?>? ExtractedDocument { get; set; }

    /// <summary>
    /// Lista detallada de los errores o inconsistencias encontrados en el documento.
    /// Si <see cref="IsValid"/> es <c>true</c>, esta colección estará vacía.
    /// </summary>
    public List<ValidationErrorDto> Errors { get; set; } = new();

    /// <summary>
    /// Lista de alertas forenses informativas que elevan el <see cref="RiskScore"/> sin invalidar automáticamente el documento.
    /// </summary>
    public List<ValidationWarningDto> Warnings { get; set; } = new();
}
