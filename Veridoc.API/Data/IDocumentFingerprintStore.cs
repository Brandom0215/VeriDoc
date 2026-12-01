using Veridoc.API.Models;

namespace Veridoc.API.Data;

/// <summary>
/// Abstracción del almacén de huellas documentales (<c>huellas_documentales</c>)
/// para comprobar duplicidad de forma eficiente y desacoplada en pruebas unitarias y producción.
/// </summary>
public interface IDocumentFingerprintStore
{
    /// <summary>
    /// Verifica si ya existe una huella registrada con el tipo y valor hash indicados.
    /// </summary>
    Task<bool> ExistsAsync(string tipoHuella, string valorHash, CancellationToken cancellationToken = default);

    /// <summary>
    /// Registra una nueva huella documental sin PII. En el almacén EF Core se guarda junto con la validación.
    /// </summary>
    Task SaveAsync(HuellaDocumental huella, CancellationToken cancellationToken = default);
}
