using Microsoft.AspNetCore.Http;

namespace Veridoc.API.DTOs;

/// <summary>
/// Contrato de entrada <c>multipart/form-data</c> para el endpoint <c>POST /api/validations/with-file</c> (v2.0).
/// </summary>
public class ValidationWithFileRequestDto
{
    /// <summary>
    /// Identificador del tipo documental (<c>cedula_identidad</c> o <c>factura_comercial</c>).
    /// </summary>
    public string? DocumentType { get; set; }

    /// <summary>
    /// Objeto JSON serializado con los datos estructurados del documento (se admite el objeto directo o envuelto con <c>document</c>).
    /// </summary>
    public string? DocumentJson { get; set; }

    /// <summary>
    /// Archivo principal del documento (anverso en cédula o PDF/imagen de factura, máximo 10 MB).
    /// </summary>
    public IFormFile? File { get; set; }

    /// <summary>
    /// Archivo opcional del reverso (útil para el lado posterior con QR/MRZ de la cédula de identidad, máximo 10 MB).
    /// </summary>
    public IFormFile? BackFile { get; set; }
}
