using System.Text.Json;

namespace Veridoc.API.Extraction;

/// <summary>
/// Motor de cruce anti-alteración que contrasta los datos decodificados del QR / MRZ
/// contra los campos estructurados declarados en la solicitud.
/// </summary>
public interface ICrossCheckService
{
    /// <summary>
    /// Evalúa la consistencia entre el documento declarado y los datos extraídos del QR/MRZ.
    /// </summary>
    CrossCheckOutcome Evaluate(
        string documentType,
        JsonElement? declaredDocument,
        DocumentExtractionResult extraction);
}
