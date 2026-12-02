namespace Veridoc.API.Extraction;

/// <summary>
/// Puerto desacoplado para verificación oficial futura de un CUFE ante la DGI de Panamá
/// mediante un PAC autorizado (sin scraping ni evasión de CAPTCHA).
/// </summary>
public interface IDgiVerificationClient
{
    /// <summary>Indica si hay credenciales/endpoint de PAC autorizado configurados.</summary>
    bool IsConfigured { get; }

    /// <summary>Nombre del proveedor PAC o cliente configurado.</summary>
    string ProviderName { get; }

    /// <summary>
    /// Consulta el estado oficial de un CUFE de 66 caracteres ante un PAC autorizado.
    /// </summary>
    Task<DgiVerificationResult> VerifyCufeAsync(
        string cufe,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Estados posibles de una consulta externa de CUFE vía PAC autorizado.
/// </summary>
public enum DgiVerificationStatus
{
    /// <summary>No existe integración PAC configurada en el entorno actual.</summary>
    NotConfigured,

    /// <summary>El CUFE fue confirmado como autorizado por la DGI/PAC.</summary>
    Verified,

    /// <summary>El PAC respondió que el CUFE no existe o fue anulado.</summary>
    NotFound,

    /// <summary>El servicio externo no estuvo disponible o excedió el tiempo de espera.</summary>
    Unavailable
}

/// <summary>
/// Resultado de consulta externa de verificación fiscal de CUFE.
/// </summary>
public sealed record DgiVerificationResult(
    DgiVerificationStatus Status,
    string ProviderName,
    string? AuthorizationCode = null,
    DateTime? VerifiedAtUtc = null,
    string? Message = null);

/// <summary>
/// Implementación segura por defecto cuando no existe integración PAC configurada (cero llamadas HTTP).
/// </summary>
public sealed class NullDgiVerificationClient : IDgiVerificationClient
{
    /// <inheritdoc />
    public bool IsConfigured => false;

    /// <inheritdoc />
    public string ProviderName => "None";

    /// <inheritdoc />
    public Task<DgiVerificationResult> VerifyCufeAsync(
        string cufe,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(new DgiVerificationResult(
            Status: DgiVerificationStatus.NotConfigured,
            ProviderName: ProviderName,
            Message: "Integración PAC/DGI no configurada en este entorno."));
}
