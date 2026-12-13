namespace Veridoc.API.DTOs;

/// <summary>
/// Contrato de entrada para actualizar parcialmente una regla del catálogo en PostgreSQL
/// (<c>PATCH /api/validations/document-types/{documentType}/rules/{ruleCode}</c>).
/// </summary>
public class UpdateRuleRequestDto
{
    /// <summary>
    /// Estado de activación deseado para la regla en el catálogo (<c>true</c> activa, <c>false</c> inactiva).
    /// </summary>
    public bool? Active { get; set; }

    /// <summary>
    /// Descripción actualizada opcional para documentar la regla (máximo 500 caracteres).
    /// </summary>
    public string? Description { get; set; }
}

/// <summary>
/// Contrato de salida que representa una regla persistida en el catálogo <c>reglas_validacion</c>.
/// </summary>
public class RuleCatalogItemDto
{
    /// <summary>Identificador único de la regla en PostgreSQL.</summary>
    public int Id { get; set; }

    /// <summary>Código del tipo documental al que pertenece la regla.</summary>
    public string DocumentType { get; set; } = string.Empty;

    /// <summary>Código técnico único de la regla dentro del tipo documental.</summary>
    public string Code { get; set; } = string.Empty;

    /// <summary>Nombre descriptivo de la regla.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Descripción funcional de la condición evaluada.</summary>
    public string Description { get; set; } = string.Empty;

    /// <summary>Indica si la regla se encuentra activa en el catálogo.</summary>
    public bool Active { get; set; }
}
