using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Veridoc.API.Data;
using Veridoc.API.DTOs;
using Veridoc.API.Models;
using Veridoc.API.Services;
using Veridoc.API.Validators;
using Xunit;

namespace Veridoc.Tests;

/// <summary>
/// Suite de pruebas de Fase 1 (v2.0): Normalización de cédula panameña, algoritmo oficial DGI de RUC+DV,
/// tasas ampliadas de ITBMS (0%, 7%, 10%, 15%), validación de CUFE/QR DGI y control de duplicidad HMAC-SHA256 sin PII.
/// Cubre los casos #42 a #51 de la Matriz de Casos de Prueba.
/// </summary>
public class Phase1FiscalAndDuplicateTests
{
    private static readonly DateOnly FixedReferenceDate = new(2026, 6, 15);
    private const string ValidSampleCufe = "FE0120000015567891700123000020260601000000000100111234567890123456";

    private sealed class InMemoryDocumentFingerprintStore : IDocumentFingerprintStore
    {
        public List<HuellaDocumental> Records { get; } = new();

        public Task<bool> ExistsAsync(string tipoHuella, string valorHash, CancellationToken cancellationToken = default)
        {
            bool exists = Records.Any(r =>
                string.Equals(r.TipoHuella, tipoHuella, StringComparison.Ordinal) &&
                string.Equals(r.ValorHash, valorHash, StringComparison.Ordinal));
            return Task.FromResult(exists);
        }

        public Task<IReadOnlyList<long>> GetPerceptualHashBitsAsync(string codigoTipoDocumento, CancellationToken cancellationToken = default)
        {
            IReadOnlyList<long> hashes = Records
                .Where(r => r.TipoHuella == "IMAGE_PHASH" &&
                            string.Equals(r.CodigoTipoDocumento, codigoTipoDocumento, StringComparison.OrdinalIgnoreCase) &&
                            r.ValorPHashBits.HasValue)
                .Select(r => r.ValorPHashBits!.Value)
                .ToList();
            return Task.FromResult(hashes);
        }

        public Task SaveAsync(HuellaDocumental huella, CancellationToken cancellationToken = default)
        {
            Records.Add(huella);
            return Task.CompletedTask;
        }
    }

    private static (ValidationService Service, InMemoryDocumentFingerprintStore Store) CreateServiceWithFingerprintStore()
    {
        var store = new InMemoryDocumentFingerprintStore();
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Security:FingerprintHmacKey"] = "veridoc-unit-test-hmac-secret-2026"
            })
            .Build();

        var service = new ValidationService(
            new IDocumentValidator[] { new CedulaIdentidadValidator(), new FacturaComercialValidator() },
            NullLogger<ValidationService>.Instance,
            dbContext: null,
            configuration: config,
            fingerprintService: new FingerprintService(config),
            fingerprintStore: store);

        return (service, store);
    }

    /// <summary>
    /// Caso 42: Verifica la eliminación de ceros a la izquierda en segmentos numéricos de cédulas panameñas
    /// y que una cédula con ceros a la izquierda sea aceptada tras normalizarse.
    /// </summary>
    [Theory]
    [InlineData("08-0800-00123", "8-800-123")]
    [InlineData("01-AV-0012-00345", "1-AV-12-345")]
    [InlineData("pe-0012-00345", "PE-12-345")]
    public void CedulaNormalizer_StripsLeadingZeros_AndValidatorAcceptsNormalizedFormat(string rawCedula, string expectedNormalized)
    {
        string normalized = PanamanianCedulaNormalizer.Normalize(rawCedula);
        Assert.Equal(expectedNormalized, normalized);

        var validator = new CedulaIdentidadValidator();
        string json = $$"""
        {
          "numeroCedula": "{{rawCedula}}",
          "nombres": "Juan Carlos",
          "apellidos": "Pérez Gómez",
          "fechaNacimiento": "1995-05-15",
          "fechaExpedicion": "2022-06-01",
          "fechaExpiracion": "2032-06-01",
          "nacionalidad": "Panameña"
        }
        """;

        using JsonDocument doc = JsonDocument.Parse(json);
        List<ValidationErrorDto> errors = validator.Validate(doc.RootElement, FixedReferenceDate);

        Assert.Empty(errors);
    }

    /// <summary>
    /// Caso 43: Verifica que dos cédulas equivalentes con y sin ceros a la izquierda generen el mismo IDENTITY_HMAC
    /// y la segunda ejecución sea bloqueada con DUPLICATE_DOCUMENT_DETECTED.
    /// </summary>
    [Fact]
    public async Task Cedula_DuplicateDetectedDespiteLeadingZeros()
    {
        var (service, store) = CreateServiceWithFingerprintStore();

        using JsonDocument firstDoc = JsonDocument.Parse("""
        {
          "numeroCedula": "8-800-123",
          "nombreCompleto": "Carlos Mendoza",
          "fechaNacimiento": "1992-04-10",
          "fechaExpedicion": "2022-01-15",
          "fechaExpiracion": "2032-01-15",
          "nacionalidad": "Panameña"
        }
        """);

        using JsonDocument secondDoc = JsonDocument.Parse("""
        {
          "numeroCedula": "08-0800-00123",
          "nombreCompleto": "Carlos Mendoza",
          "fechaNacimiento": "1992-04-10",
          "fechaExpedicion": "2022-01-15",
          "fechaExpiracion": "2032-01-15",
          "nacionalidad": "Panameña"
        }
        """);

        ValidationResponseDto firstResult = await service.ValidateDocumentAsync(
            new ValidationRequestDto { DocumentType = "cedula_identidad", Document = firstDoc.RootElement },
            "corr-43-first");

        ValidationResponseDto secondResult = await service.ValidateDocumentAsync(
            new ValidationRequestDto { DocumentType = "cedula_identidad", Document = secondDoc.RootElement },
            "corr-43-second");

        Assert.True(firstResult.IsValid);
        Assert.Single(store.Records);
        Assert.False(secondResult.IsValid);
        Assert.Contains(secondResult.Errors, e => e.Field == "numeroCedula" && e.Code == "DUPLICATE_DOCUMENT_DETECTED");
    }

    /// <summary>
    /// Caso 44: Verifica que las tasas fiscales panameñas de ITBMS al 10% (licores/hospedaje) y 15% (tabaco) sean aceptadas.
    /// </summary>
    [Theory]
    [InlineData(100.00, 10.00, 110.00)]
    [InlineData(100.00, 15.00, 115.00)]
    public void Factura_ValidItbmsTenAndFifteenPercent_ReturnsNoErrors(decimal subtotal, decimal itbms, decimal total)
    {
        var validator = new FacturaComercialValidator();
        string json = $$"""
        {
          "numeroFactura": "FAC-1015",
          "rucEmisor": "1556789-1-700123",
          "nombreCliente": "Hotel Pacífico S.A.",
          "fechaEmision": "2026-06-01",
          "fechaVencimiento": "2026-07-01",
          "subtotal": {{subtotal.ToString(System.Globalization.CultureInfo.InvariantCulture)}},
          "itbms": {{itbms.ToString(System.Globalization.CultureInfo.InvariantCulture)}},
          "total": {{total.ToString(System.Globalization.CultureInfo.InvariantCulture)}},
          "moneda": "USD"
        }
        """;

        using JsonDocument doc = JsonDocument.Parse(json);
        List<ValidationErrorDto> errors = validator.Validate(doc.RootElement, FixedReferenceDate);

        Assert.Empty(errors);
    }

    /// <summary>
    /// Caso 45: Verifica que una tasa de ITBMS inexistente en Panamá (12%) sea rechazada con INCONSISTENT_TAX_RATE.
    /// </summary>
    [Fact]
    public void Factura_InvalidItbmsNonStandardRate_ReturnsInconsistentTaxRate()
    {
        var validator = new FacturaComercialValidator();
        const string json = """
        {
          "numeroFactura": "FAC-1200",
          "rucEmisor": "1556789-1-700123",
          "nombreCliente": "Comercial Istmo S.A.",
          "fechaEmision": "2026-06-01",
          "fechaVencimiento": "2026-07-01",
          "subtotal": 100.00,
          "itbms": 12.00,
          "total": 112.00,
          "moneda": "USD"
        }
        """;

        using JsonDocument doc = JsonDocument.Parse(json);
        List<ValidationErrorDto> errors = validator.Validate(doc.RootElement, FixedReferenceDate);

        Assert.Contains(errors, e => e.Field == "itbms" && e.Code == "INCONSISTENT_TAX_RATE");
    }

    /// <summary>
    /// Caso 46: Verifica que el algoritmo Módulo 11 de la DGI valide correctamente RUCs de Persona Natural,
    /// Jurídica, NT, PE, E, N, AV y PI cuando su DV es matemáticamente consistente.
    /// </summary>
    [Theory]
    [InlineData("8-888-8888")]
    [InlineData("1556789-1-700123")]
    [InlineData("8-NT-2-39767")]
    [InlineData("PE-12-345")]
    [InlineData("E-8-123456")]
    [InlineData("N-10-1234")]
    [InlineData("1-AV-12-345")]
    [InlineData("1-PI-12-345")]
    public void PanamaRucDvValidator_ValidNaturalAndJuridicalRuc_PassesValidation(string baseRuc)
    {
        Assert.True(PanamaRucDvValidator.TryCalculateDv(baseRuc, out string calculatedDv));
        Assert.Equal(2, calculatedDv.Length);
        Assert.True(PanamaRucDvValidator.ValidateDv(baseRuc, calculatedDv));

        var validator = new FacturaComercialValidator();
        string json = $$"""
        {
          "numeroFactura": "FAC-2046",
          "rucEmisor": "{{baseRuc}}",
          "dv": "{{calculatedDv}}",
          "nombreCliente": "Contribuyente Ficticio S.A.",
          "fechaEmision": "2026-06-01",
          "fechaVencimiento": "2026-07-01",
          "subtotal": 100.00,
          "itbms": 7.00,
          "total": 107.00,
          "moneda": "USD"
        }
        """;

        using JsonDocument doc = JsonDocument.Parse(json);
        List<ValidationErrorDto> errors = validator.Validate(doc.RootElement, FixedReferenceDate);

        Assert.Empty(errors);
    }

    /// <summary>
    /// Caso 47: Verifica que un RUC con estructura válida pero DV alterado reporte INVALID_RUC_DV.
    /// </summary>
    [Fact]
    public void PanamaRucDvValidator_InvalidCheckDigit_ReturnsInvalidRucDvError()
    {
        Assert.True(PanamaRucDvValidator.TryCalculateDv("1556789-1-700123", out string validDv));
        string alteredDv = validDv == "99" ? "00" : "99";

        var validator = new FacturaComercialValidator();
        string json = $$"""
        {
          "numeroFactura": "FAC-2047",
          "rucEmisor": "1556789-1-700123",
          "dv": "{{alteredDv}}",
          "nombreCliente": "Contribuyente Ficticio S.A.",
          "fechaEmision": "2026-06-01",
          "fechaVencimiento": "2026-07-01",
          "subtotal": 100.00,
          "itbms": 7.00,
          "total": 107.00,
          "moneda": "USD"
        }
        """;

        using JsonDocument doc = JsonDocument.Parse(json);
        List<ValidationErrorDto> errors = validator.Validate(doc.RootElement, FixedReferenceDate);

        Assert.Contains(errors, e => e.Field == "dv" && e.Code == "INVALID_RUC_DV");
    }

    /// <summary>
    /// Caso 48: Verifica que un CUFE oficial de 66 caracteres (FE...) y una URL HTTPS de dgi-fep.mef.gob.pa sean aprobados.
    /// </summary>
    [Fact]
    public void Factura_ValidCufeAndOfficialDgiQrUrl_ReturnsNoErrors()
    {
        var validator = new FacturaComercialValidator();
        string json = $$"""
        {
          "numeroFactura": "FAC-2048",
          "rucEmisor": "1556789-1-700123",
          "nombreCliente": "Distribuidora Istmeña S.A.",
          "fechaEmision": "2026-06-01",
          "fechaVencimiento": "2026-07-01",
          "subtotal": 100.00,
          "itbms": 7.00,
          "total": 107.00,
          "moneda": "USD",
          "cufe": "{{ValidSampleCufe}}",
          "qrUrl": "https://dgi-fep.mef.gob.pa/Consultas/FacturasPorCUFE?chFE={{ValidSampleCufe}}&iAmb=1"
        }
        """;

        using JsonDocument doc = JsonDocument.Parse(json);
        List<ValidationErrorDto> errors = validator.Validate(doc.RootElement, FixedReferenceDate);

        Assert.Empty(errors);
    }

    /// <summary>
    /// Caso 49: Verifica que una URL de QR apuntando a un dominio distinto de dgi-fep.mef.gob.pa reporte INVALID_DGI_QR_DOMAIN.
    /// </summary>
    [Fact]
    public void Factura_SuspiciousNonOfficialQrDomain_ReturnsInvalidDgiQrDomain()
    {
        var validator = new FacturaComercialValidator();
        string json = $$"""
        {
          "numeroFactura": "FAC-2049",
          "rucEmisor": "1556789-1-700123",
          "nombreCliente": "Distribuidora Istmeña S.A.",
          "fechaEmision": "2026-06-01",
          "fechaVencimiento": "2026-07-01",
          "subtotal": 100.00,
          "itbms": 7.00,
          "total": 107.00,
          "moneda": "USD",
          "cufe": "{{ValidSampleCufe}}",
          "qrUrl": "https://factura-falsa.example.com/?chFE={{ValidSampleCufe}}"
        }
        """;

        using JsonDocument doc = JsonDocument.Parse(json);
        List<ValidationErrorDto> errors = validator.Validate(doc.RootElement, FixedReferenceDate);

        Assert.Contains(errors, e => e.Field == "qrUrl" && e.Code == "INVALID_DGI_QR_DOMAIN");
    }

    /// <summary>
    /// Caso 50: Verifica que dos envíos de la misma factura (mismo RUC, número, fecha y total) sean bloqueados
    /// mediante INVOICE_COMPOSITE_HMAC con código DUPLICATE_INVOICE_COMPOSITE.
    /// </summary>
    [Fact]
    public async Task Factura_DuplicateCompositeKeyBlocked()
    {
        var (service, store) = CreateServiceWithFingerprintStore();

        const string invoiceJson = """
        {
          "numeroFactura": "FAC-9950",
          "rucEmisor": "1556789-1-700123",
          "nombreCliente": "Distribuidora Istmeña S.A.",
          "fechaEmision": "2026-06-01",
          "fechaVencimiento": "2026-07-01",
          "subtotal": 200.00,
          "itbms": 14.00,
          "total": 214.00,
          "moneda": "USD"
        }
        """;

        using JsonDocument firstDoc = JsonDocument.Parse(invoiceJson);
        using JsonDocument secondDoc = JsonDocument.Parse(invoiceJson);

        ValidationResponseDto firstResult = await service.ValidateDocumentAsync(
            new ValidationRequestDto { DocumentType = "factura_comercial", Document = firstDoc.RootElement },
            "corr-50-first");

        ValidationResponseDto secondResult = await service.ValidateDocumentAsync(
            new ValidationRequestDto { DocumentType = "factura_comercial", Document = secondDoc.RootElement },
            "corr-50-second");

        Assert.True(firstResult.IsValid);
        Assert.Single(store.Records);
        Assert.False(secondResult.IsValid);
        Assert.Contains(secondResult.Errors, e => e.Field == "numeroFactura" && e.Code == "DUPLICATE_INVOICE_COMPOSITE");
    }

    /// <summary>
    /// Caso 51: Verifica cumplimiento estricto de Ley 81 de 2019 en huellas_documentales:
    /// solo se guarda hash hexadecimal de 64 caracteres y nunca cédula, RUC, número de factura ni monto en claro.
    /// </summary>
    [Fact]
    public async Task Persistence_DuplicateHashesNeverStorePii()
    {
        var (service, store) = CreateServiceWithFingerprintStore();

        using JsonDocument cedulaDoc = JsonDocument.Parse("""
        {
          "numeroCedula": "8-777-1234",
          "nombreCompleto": "Elena Morales",
          "fechaNacimiento": "1990-02-14",
          "fechaExpedicion": "2021-03-01",
          "fechaExpiracion": "2031-03-01",
          "nacionalidad": "Panameña"
        }
        """);

        using JsonDocument facturaDoc = JsonDocument.Parse("""
        {
          "numeroFactura": "FAC-5151",
          "rucEmisor": "1556789-1-700123",
          "nombreCliente": "Empresa Privada S.A.",
          "fechaEmision": "2026-06-01",
          "fechaVencimiento": "2026-07-01",
          "subtotal": 500.00,
          "itbms": 35.00,
          "total": 535.00,
          "moneda": "USD"
        }
        """);

        await service.ValidateDocumentAsync(
            new ValidationRequestDto { DocumentType = "cedula_identidad", Document = cedulaDoc.RootElement },
            "corr-51-ced");

        await service.ValidateDocumentAsync(
            new ValidationRequestDto { DocumentType = "factura_comercial", Document = facturaDoc.RootElement },
            "corr-51-fac");

        Assert.Equal(2, store.Records.Count);
        foreach (HuellaDocumental record in store.Records)
        {
            Assert.Equal(64, record.ValorHash.Length);
            Assert.Matches(new Regex("^[0-9a-f]{64}$"), record.ValorHash);

            string serializedRow = JsonSerializer.Serialize(record);
            Assert.DoesNotContain("8-777-1234", serializedRow);
            Assert.DoesNotContain("Elena", serializedRow);
            Assert.DoesNotContain("1556789-1-700123", serializedRow);
            Assert.DoesNotContain("FAC-5151", serializedRow);
            Assert.DoesNotContain("535.00", serializedRow);
        }
    }
}
