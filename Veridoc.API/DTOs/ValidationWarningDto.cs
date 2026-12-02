namespace Veridoc.API.DTOs;

/// <summary>
/// Representa una alerta forense o advertencia informativa que eleva el nivel de riesgo
/// para revisión humana sin provocar un rechazo duro automático (<c>isValid</c> puede seguir siendo <c>true</c>).
/// </summary>
public class ValidationWarningDto
{
    /// <summary>
    /// Origen de la alerta forense (por ejemplo, <c>file.metadata</c> o <c>file.perceptualHash</c>).
    /// </summary>
    public string Field { get; set; } = string.Empty;

    /// <summary>
    /// Código estandarizado de la alerta (por ejemplo, <c>FORENSIC_EDITING_SOFTWARE_DETECTED</c>).
    /// </summary>
    public string Code { get; set; } = string.Empty;

    /// <summary>
    /// Nivel de severidad de la advertencia (<c>Warning</c>, <c>Medium</c>, <c>High</c>).
    /// </summary>
    public string Severity { get; set; } = "Warning";

    /// <summary>
    /// Descripción legible para el operador o sistema cliente sin exponer datos personales ni secretos.
    /// </summary>
    public string Message { get; set; } = string.Empty;
}
