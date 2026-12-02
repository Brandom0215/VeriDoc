using Veridoc.API.DTOs;

namespace Veridoc.API.Extraction;

/// <summary>
/// Datos extraídos de una zona MRZ formato TD1 (ICAO 9303: 3 líneas de 30 caracteres).
/// </summary>
public sealed record MrzTd1Data(
    string DocumentCode,
    string IssuingCountry,
    string DocumentNumber,
    string OptionalData1,
    DateOnly? BirthDate,
    string Sex,
    DateOnly? ExpiryDate,
    string Nationality,
    string Surnames,
    string GivenNames,
    string FullName,
    bool IsChecksumValid,
    IReadOnlyList<string> FailedChecksums);

/// <summary>
/// Datos extraídos de un código QR de Factura Electrónica de Panamá (SFEP / DGI).
/// </summary>
public sealed record InvoiceQrData(
    bool IsOfficialDgiDomain,
    string? Cufe,
    string? IssuerRucCompact,
    string? IssuerDv,
    DateOnly? IssueDate,
    string? InvoiceNumberDigits,
    decimal? TotalAmount);

/// <summary>
/// Datos de identidad extraídos del reverso de una cédula (QR y/o MRZ TD1).
/// </summary>
public sealed record IdentityBackData(
    string Source,
    string? CedulaNormalized,
    string? FullName,
    DateOnly? BirthDate,
    DateOnly? ExpiryDate,
    MrzTd1Data? MrzData);

/// <summary>
/// Resultado consolidado de la extracción de QR y MRZ en memoria RAM.
/// </summary>
public sealed class DocumentExtractionResult
{
    /// <summary>Indica si se decodificó un código QR en los archivos adjuntos.</summary>
    public bool QrDecoded { get; init; }

    /// <summary>Indica si se decodificó una zona MRZ TD1 válida o alterada.</summary>
    public bool MrzDecoded { get; init; }

    /// <summary>Datos decodificados del QR de factura SFEP, si aplica.</summary>
    public InvoiceQrData? InvoiceQr { get; init; }

    /// <summary>Datos decodificados del reverso de cédula (QR/MRZ), si aplica.</summary>
    public IdentityBackData? IdentityBack { get; init; }

    /// <summary>Advertencias informativas (por ejemplo, imagen sin QR legible).</summary>
    public List<ValidationWarningDto> Warnings { get; init; } = new();
}

/// <summary>
/// Resultado del cruce anti-alteración entre datos declarados y datos decodificados de QR/MRZ.
/// </summary>
public sealed class CrossCheckOutcome
{
    /// <summary>Resultado del cruce (<c>true</c> coincide, <c>false</c> discrepancia, <c>null</c> no aplica).</summary>
    public bool? CrossCheckMatched { get; init; }

    /// <summary>Errores duros detectados en el cruce o dígitos de control MRZ.</summary>
    public List<ValidationErrorDto> Errors { get; init; } = new();

    /// <summary>Advertencias adicionales del cruce.</summary>
    public List<ValidationWarningDto> Warnings { get; init; } = new();

    /// <summary>Incremento de puntaje de riesgo cuando hay alteración o dominio QR falso.</summary>
    public int RiskScoreIncrement { get; init; }
}
