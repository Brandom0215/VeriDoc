using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using SkiaSharp;
using Veridoc.API.Controllers;
using Veridoc.API.DTOs;
using Veridoc.API.Extraction;
using Veridoc.API.Forensics;
using Veridoc.API.Services;
using Veridoc.API.Validators;
using Xunit;

namespace Veridoc.Tests;

/// <summary>
/// Suite de pruebas de Fase 3 (v2.0): Decodificación QR (Factura SFEP y Cédula),
/// parser MRZ TD1 (ICAO 9303) con dígitos de control y motor de cruce anti-alteración.
/// Cubre los casos #59 a #63 de la Matriz de Casos de Prueba más casos de borde y seguridad.
/// </summary>
public class QrAndMrzExtractionTests
{
    private static ValidationsController CreateController(IOcrExtractionProvider? ocrProvider = null)
    {
        var store = new InMemoryFingerprintStore();
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Security:FingerprintHmacKey"] = "veridoc-phase3-unit-test-hmac-key"
            })
            .Build();

        var fingerprintService = new FingerprintService(config);
        var malwareScanner = new EicarDemoMalwareScannerService();
        var forensicsService = new FileForensicsService(
            fingerprintService,
            NullLogger<FileForensicsService>.Instance,
            store,
            config,
            malwareScanner);
        var extractorService = new QrAndMrzExtractorService(NullLogger<QrAndMrzExtractorService>.Instance);
        var crossCheckService = new CrossCheckService();

        var validators = new IDocumentValidator[]
        {
            new CedulaIdentidadValidator(),
            new FacturaComercialValidator()
        };

        var validationService = new ValidationService(
            validators,
            NullLogger<ValidationService>.Instance,
            dbContext: null,
            configuration: config,
            fingerprintService: fingerprintService,
            fingerprintStore: store,
            fileForensicsService: forensicsService,
            qrAndMrzExtractorService: extractorService,
            crossCheckService: crossCheckService,
            ocrExtractionProvider: ocrProvider);

        return new ValidationsController(validationService)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { TraceIdentifier = "corr-phase3-test" }
            }
        };
    }

    private static IFormFile CreateFormFile(byte[] bytes, string fileName, string contentType) =>
        TestSupport.CreateFormFile(bytes, fileName, contentType);

    /// <summary>Genera un CUFE SFEP sintético de 66 caracteres con RUC, fecha y número fiscal embebidos.</summary>
    private static string BuildSyntheticSfepCufe(string rucCompactDigits, string dv2, string yyyymmdd, string invoiceDigits)
    {
        string ruc20 = rucCompactDigits.PadLeft(20, '0');
        string nro10 = invoiceDigits.PadLeft(10, '0');
        string cufe = $"FE012{ruc20}{dv2}0001{yyyymmdd}{nro10}00101112345678999";
        Assert.Equal(66, cufe.Length);
        return cufe;
    }

    /// <summary>Genera un bloque MRZ TD1 (3x30) con dígitos de control ICAO 9303 matemáticamente válidos.</summary>
    private static string BuildValidTd1Mrz(
        string docNumber9,
        string birthYyMmDd,
        string expiryYyMmDd,
        string surnames,
        string givenNames,
        string optionalData1 = "")
    {
        string docField = docNumber9.PadRight(9, '<')[..9];
        int docCd = MrzTd1Parser.ComputeCheckDigit(docField);
        string opt1 = optionalData1.PadRight(15, '<')[..15];
        string line1 = $"IDPAN{docField}{docCd}{opt1}";

        int birthCd = MrzTd1Parser.ComputeCheckDigit(birthYyMmDd);
        int expCd = MrzTd1Parser.ComputeCheckDigit(expiryYyMmDd);
        string opt2 = new string('<', 11);
        string compositeSource = line1[5..30] + birthYyMmDd + birthCd + expiryYyMmDd + expCd + opt2;
        int compositeCd = MrzTd1Parser.ComputeCheckDigit(compositeSource);
        string line2 = $"{birthYyMmDd}{birthCd}M{expiryYyMmDd}{expCd}PAN{opt2}{compositeCd}";

        string rawName = $"{surnames.Replace(' ', '<')}<<{givenNames.Replace(' ', '<')}";
        string line3 = rawName.Length >= 30 ? rawName[..30] : rawName.PadRight(30, '<');

        Assert.Equal(30, line1.Length);
        Assert.Equal(30, line2.Length);
        Assert.Equal(30, line3.Length);

        return $"{line1}\n{line2}\n{line3}";
    }

    /// <summary>Genera una imagen PNG en RAM con un código QR real legible por ZXing.</summary>
    private static byte[] RenderQrPng(string payload, int size = 320) =>
        TestSupport.RenderQrPng(payload, size);

    /// <summary>Genera un PDF sintético válido con una imagen JPEG de QR embebida (/DCTDecode).</summary>
    private static byte[] BuildPdfWithEmbeddedQrJpeg(string payload, string? extraCatalogAction = null)
    {
        byte[] qrJpeg = TestSupport.RenderQrJpeg(payload, 280, out int width, out int height);

        using var pdf = new MemoryStream();
        var offsets = new List<long>();

        void WriteAscii(string text)
        {
            byte[] bytes = Encoding.ASCII.GetBytes(text);
            pdf.Write(bytes, 0, bytes.Length);
        }

        WriteAscii("%PDF-1.4\n");

        offsets.Add(pdf.Position);
        string catalogExtra = string.IsNullOrWhiteSpace(extraCatalogAction) ? string.Empty : $" {extraCatalogAction}";
        WriteAscii($"1 0 obj\n<< /Type /Catalog /Pages 2 0 R{catalogExtra} >>\nendobj\n");

        offsets.Add(pdf.Position);
        WriteAscii("2 0 obj\n<< /Type /Pages /Kids [3 0 R] /Count 1 >>\nendobj\n");

        offsets.Add(pdf.Position);
        WriteAscii("3 0 obj\n<< /Type /Page /Parent 2 0 R /MediaBox [0 0 300 300] /Resources << /XObject << /Im1 4 0 R >> >> /Contents 5 0 R >>\nendobj\n");

        offsets.Add(pdf.Position);
        WriteAscii($"4 0 obj\n<< /Type /XObject /Subtype /Image /Width {width} /Height {height} /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode /Length {qrJpeg.Length} >>\nstream\n");
        pdf.Write(qrJpeg, 0, qrJpeg.Length);
        WriteAscii("\nendstream\nendobj\n");

        string content = "q 200 0 0 200 50 50 cm /Im1 Do Q";
        offsets.Add(pdf.Position);
        WriteAscii($"5 0 obj\n<< /Length {content.Length} >>\nstream\n{content}\nendstream\nendobj\n");

        long xrefOffset = pdf.Position;
        WriteAscii($"xref\n0 {offsets.Count + 1}\n0000000000 65535 f \n");
        foreach (long off in offsets)
        {
            WriteAscii(off.ToString("D10", CultureInfo.InvariantCulture) + " 00000 n \n");
        }

        WriteAscii($"trailer\n<< /Size {offsets.Count + 1} /Root 1 0 R >>\nstartxref\n{xrefOffset}\n%%EOF\n");
        return pdf.ToArray();
    }

    private static byte[] BuildPatternJpeg(int seed)
    {
        using var bitmap = new SKBitmap(160, 160, SKColorType.Bgra8888, SKAlphaType.Premul);
        var pixels = new SKColor[160 * 160];
        for (int y = 0; y < 160; y++)
        {
            int rowOffset = y * 160;
            for (int x = 0; x < 160; x++)
            {
                bool stripe = seed % 2 == 0
                    ? ((x / 16 + y / 32) % 2 == 0)
                    : ((x / 8 - y / 12 + 20) % 3 == 0);

                byte baseVal = stripe ? (byte)(70 + (seed * 35) % 120) : (byte)(210 - (seed * 25) % 90);
                pixels[rowOffset + x] = new SKColor(baseVal, (byte)((baseVal + x) % 256), (byte)((baseVal + y) % 256));
            }
        }

        bitmap.Pixels = pixels;
        return TestSupport.EncodeBitmap(bitmap, SKEncodedImageFormat.Jpeg, 90);
    }

    /// <summary>
    /// Caso 59: QR oficial SFEP en imagen PNG y en PDF coincide con los campos declarados de la factura.
    /// </summary>
    [Fact]
    public async Task QrExtractor_ValidDgiSfepQrMatchesInvoice()
    {
        ValidationsController controller = CreateController();
        string cufe = BuildSyntheticSfepCufe("15567891700123", "45", "20260601", "202601");
        string qrUrl = $"https://dgi-fep.mef.gob.pa/Consultas/FacturasPorCUFE?chFE={cufe}&dVTot=107.00";
        byte[] qrPng = RenderQrPng(qrUrl);

        string invoiceJson = $$"""
        {
          "numeroFactura": "FAC-202601",
          "rucEmisor": "1556789-1-700123",
          "nombreCliente": "Comercial Istmo S.A.",
          "fechaEmision": "2026-06-01",
          "fechaVencimiento": "2026-07-01",
          "subtotal": 100.00,
          "itbms": 7.00,
          "total": 107.00,
          "moneda": "USD",
          "cufe": "{{cufe}}"
        }
        """;

        IActionResult result = await controller.ValidateDocumentWithFile(
            new ValidationWithFileRequestDto
            {
                DocumentType = "factura_comercial",
                DocumentJson = invoiceJson,
                File = CreateFormFile(qrPng, "factura_qr.png", "image/png")
            },
            CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result);
        var dto = Assert.IsType<ValidationResponseDto>(ok.Value);
        Assert.True(dto.IsValid);
        Assert.Equal("Low", dto.RiskLevel);
        Assert.NotNull(dto.Forensics);
        Assert.True(dto.Forensics.QrDecoded);
        Assert.True(dto.Forensics.CrossCheckMatched);
    }

    /// <summary>
    /// Caso 59 (variante PDF): QR oficial SFEP embebido dentro de un PDF es decodificado por PdfPig + ZXing.
    /// </summary>
    [Fact]
    public async Task QrExtractor_ValidDgiSfepQrInsidePdfMatchesInvoice()
    {
        ValidationsController controller = CreateController();
        string cufe = BuildSyntheticSfepCufe("15567891700123", "45", "20260602", "202602");
        string qrUrl = $"https://dgi-fep.mef.gob.pa/Consultas/FacturasPorCUFE?chFE={cufe}&dVTot=107.00";
        byte[] pdfWithQr = BuildPdfWithEmbeddedQrJpeg(qrUrl);

        string invoiceJson = $$"""
        {
          "numeroFactura": "FAC-202602",
          "rucEmisor": "1556789-1-700123",
          "nombreCliente": "Comercial Istmo S.A.",
          "fechaEmision": "2026-06-02",
          "fechaVencimiento": "2026-07-02",
          "subtotal": 100.00,
          "itbms": 7.00,
          "total": 107.00,
          "moneda": "USD",
          "cufe": "{{cufe}}"
        }
        """;

        IActionResult result = await controller.ValidateDocumentWithFile(
            new ValidationWithFileRequestDto
            {
                DocumentType = "factura_comercial",
                DocumentJson = invoiceJson,
                File = CreateFormFile(pdfWithQr, "factura_sfep.pdf", "application/pdf")
            },
            CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result);
        var dto = Assert.IsType<ValidationResponseDto>(ok.Value);
        Assert.True(dto.IsValid);
        Assert.NotNull(dto.Forensics);
        Assert.True(dto.Forensics.QrDecoded);
        Assert.True(dto.Forensics.CrossCheckMatched);
    }

    /// <summary>
    /// Caso 60: Total o RUC declarado difiere de los datos embebidos en el QR/CUFE -> QR_DATA_MISMATCH (High).
    /// </summary>
    [Fact]
    public async Task QrExtractor_AlteredInvoiceFailsCrossCheck()
    {
        ValidationsController controller = CreateController();
        string cufe = BuildSyntheticSfepCufe("15567891700123", "45", "20260601", "202605");
        string qrUrl = $"https://dgi-fep.mef.gob.pa/Consultas/FacturasPorCUFE?chFE={cufe}&dVTot=107.00";
        byte[] qrPng = RenderQrPng(qrUrl);

        // Factura alterada: declara total 214.00 y otro RUC distinto al del QR
        string alteredInvoiceJson = """
        {
          "numeroFactura": "FAC-202605",
          "rucEmisor": "1559999-1-700999",
          "nombreCliente": "Comercial Istmo S.A.",
          "fechaEmision": "2026-06-01",
          "fechaVencimiento": "2026-07-01",
          "subtotal": 200.00,
          "itbms": 14.00,
          "total": 214.00,
          "moneda": "USD"
        }
        """;

        IActionResult result = await controller.ValidateDocumentWithFile(
            new ValidationWithFileRequestDto
            {
                DocumentType = "factura_comercial",
                DocumentJson = alteredInvoiceJson,
                File = CreateFormFile(qrPng, "factura_alterada.png", "image/png")
            },
            CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result);
        var dto = Assert.IsType<ValidationResponseDto>(ok.Value);
        Assert.False(dto.IsValid);
        Assert.Equal("High", dto.RiskLevel);
        Assert.NotNull(dto.Forensics);
        Assert.True(dto.Forensics.QrDecoded);
        Assert.False(dto.Forensics.CrossCheckMatched);
        Assert.Contains(dto.Errors, e => e.Code == "QR_DATA_MISMATCH" && e.Field == "rucEmisor");
        Assert.Contains(dto.Errors, e => e.Code == "QR_DATA_MISMATCH" && e.Field == "total");
    }

    /// <summary>
    /// Caso 61: 3 líneas MRZ TD1 válidas con dígitos de control ICAO correctos coincidiendo con la cédula declarada.
    /// </summary>
    [Fact]
    public async Task MrzParser_ValidTd1IcaoChecksumsMatchCedula()
    {
        ValidationsController controller = CreateController();
        string validMrz = BuildValidTd1Mrz(
            docNumber9: "8<123<456",
            birthYyMmDd: "950515",
            expiryYyMmDd: "320601",
            surnames: "PEREZ GOMEZ",
            givenNames: "JUAN CARLOS");

        byte[] frontImg = BuildPatternJpeg(1);
        byte[] backQrImg = RenderQrPng(validMrz);

        string cedulaJson = """
        {
          "numeroCedula": "08-0123-00456",
          "nombreCompleto": "Juan Carlos Pérez Gómez",
          "fechaNacimiento": "1995-05-15",
          "fechaExpedicion": "2022-06-01",
          "fechaExpiracion": "2032-06-01",
          "nacionalidad": "Panameña"
        }
        """;

        IActionResult result = await controller.ValidateDocumentWithFile(
            new ValidationWithFileRequestDto
            {
                DocumentType = "cedula_identidad",
                DocumentJson = cedulaJson,
                File = CreateFormFile(frontImg, "cedula_frente.jpg", "image/jpeg"),
                BackFile = CreateFormFile(backQrImg, "cedula_reverso.png", "image/png")
            },
            CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result);
        var dto = Assert.IsType<ValidationResponseDto>(ok.Value);
        Assert.True(dto.IsValid);
        Assert.Equal("Low", dto.RiskLevel);
        Assert.NotNull(dto.Forensics);
        Assert.True(dto.Forensics.QrDecoded);
        Assert.True(dto.Forensics.MrzDecoded);
        Assert.True(dto.Forensics.CrossCheckMatched);
    }

    /// <summary>
    /// Caso 62: Nombre o número de cédula del frente no coincide con el QR/MRZ del reverso -> IDENTITY_CROSSCHECK_MISMATCH (High).
    /// </summary>
    [Fact]
    public async Task MrzParser_AlteredFrontNameMismatchWithBack()
    {
        ValidationsController controller = CreateController();
        string backMrz = BuildValidTd1Mrz(
            docNumber9: "8<123<456",
            birthYyMmDd: "950515",
            expiryYyMmDd: "320601",
            surnames: "PEREZ GOMEZ",
            givenNames: "JUAN CARLOS");

        byte[] backQrImg = RenderQrPng(backMrz);

        // Frente alterado con otro nombre y otra cédula
        string alteredCedulaJson = """
        {
          "numeroCedula": "8-999-999",
          "nombreCompleto": "Pedro Antonio Martínez",
          "fechaNacimiento": "1995-05-15",
          "fechaExpedicion": "2022-06-01",
          "fechaExpiracion": "2032-06-01",
          "nacionalidad": "Panameña"
        }
        """;

        IActionResult result = await controller.ValidateDocumentWithFile(
            new ValidationWithFileRequestDto
            {
                DocumentType = "cedula_identidad",
                DocumentJson = alteredCedulaJson,
                File = CreateFormFile(BuildPatternJpeg(2), "cedula_frente.jpg", "image/jpeg"),
                BackFile = CreateFormFile(backQrImg, "cedula_reverso.png", "image/png")
            },
            CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result);
        var dto = Assert.IsType<ValidationResponseDto>(ok.Value);
        Assert.False(dto.IsValid);
        Assert.Equal("High", dto.RiskLevel);
        Assert.NotNull(dto.Forensics);
        Assert.True(dto.Forensics.MrzDecoded);
        Assert.False(dto.Forensics.CrossCheckMatched);
        Assert.Contains(dto.Errors, e => e.Code == "IDENTITY_CROSSCHECK_MISMATCH" && e.Field == "numeroCedula");
        Assert.Contains(dto.Errors, e => e.Code == "IDENTITY_CROSSCHECK_MISMATCH" && e.Field == "nombreCompleto");
    }

    /// <summary>
    /// Caso 63: Línea MRZ con fecha alterada cuyo dígito verificador ICAO no cuadra -> INVALID_MRZ_CHECKSUM (High).
    /// </summary>
    [Fact]
    public async Task MrzParser_InvalidIcaoCheckDigitDetected()
    {
        ValidationsController controller = CreateController();
        string validMrz = BuildValidTd1Mrz(
            docNumber9: "8<123<456",
            birthYyMmDd: "950515",
            expiryYyMmDd: "320601",
            surnames: "PEREZ GOMEZ",
            givenNames: "JUAN CARLOS");

        // Alterar el año de nacimiento (95 -> 94) sin recalcular los check digits
        string[] lines = validMrz.Split('\n');
        string tamperedLine2 = "94" + lines[1][2..];
        string tamperedMrz = $"{lines[0]}\n{tamperedLine2}\n{lines[2]}";

        string json = $$"""
        {
          "numeroCedula": "8-123-456",
          "nombreCompleto": "Juan Carlos Pérez Gómez",
          "fechaNacimiento": "1994-05-15",
          "fechaExpedicion": "2022-06-01",
          "fechaExpiracion": "2032-06-01",
          "nacionalidad": "Panameña",
          "mrz": {{JsonSerializer.Serialize(tamperedMrz)}}
        }
        """;

        using JsonDocument doc = JsonDocument.Parse(json);
        ActionResult<ValidationResponseDto> actionResult = await controller.ValidateDocument(
            new ValidationRequestDto
            {
                DocumentType = "cedula_identidad",
                Document = doc.RootElement.Clone()
            },
            CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(actionResult.Result);
        var dto = Assert.IsType<ValidationResponseDto>(ok.Value);
        Assert.False(dto.IsValid);
        Assert.Equal("High", dto.RiskLevel);
        Assert.NotNull(dto.Forensics);
        Assert.True(dto.Forensics.MrzDecoded);
        Assert.False(dto.Forensics.CrossCheckMatched);
        Assert.Contains(dto.Errors, e => e.Code == "INVALID_MRZ_CHECKSUM");
    }

    /// <summary>
    /// Seguridad anti-phishing: QR de factura apuntando a un dominio externo distinto de dgi-fep.mef.gob.pa.
    /// </summary>
    [Fact]
    public async Task QrExtractor_NonOfficialDgiDomainReportsInvalidDgiQrDomain()
    {
        ValidationsController controller = CreateController();
        string cufe = BuildSyntheticSfepCufe("15567891700123", "45", "20260601", "202609");
        string phishingQr = $"https://factura-falsa.example.com/consulta?chFE={cufe}";
        byte[] qrPng = RenderQrPng(phishingQr);

        string invoiceJson = """
        {
          "numeroFactura": "FAC-202609",
          "rucEmisor": "1556789-1-700123",
          "nombreCliente": "Comercial Istmo S.A.",
          "fechaEmision": "2026-06-01",
          "fechaVencimiento": "2026-07-01",
          "subtotal": 100.00,
          "itbms": 7.00,
          "total": 107.00,
          "moneda": "USD"
        }
        """;

        IActionResult result = await controller.ValidateDocumentWithFile(
            new ValidationWithFileRequestDto
            {
                DocumentType = "factura_comercial",
                DocumentJson = invoiceJson,
                File = CreateFormFile(qrPng, "factura_phishing.png", "image/png")
            },
            CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result);
        var dto = Assert.IsType<ValidationResponseDto>(ok.Value);
        Assert.False(dto.IsValid);
        Assert.Equal("High", dto.RiskLevel);
        Assert.True(dto.Forensics!.QrDecoded);
        Assert.False(dto.Forensics.CrossCheckMatched);
        Assert.Contains(dto.Errors, e => e.Code == "INVALID_DGI_QR_DOMAIN");
    }

    /// <summary>
    /// Degradación limpia: reverso sin QR/MRZ legible devuelve HTTP 200 con advertencia informativa (nunca 500).
    /// </summary>
    [Fact]
    public async Task QrExtractor_BlurryBackImageDegradesCleanlyWithInfoWarning()
    {
        ValidationsController controller = CreateController();
        string cedulaJson = """
        {
          "numeroCedula": "8-555-1234",
          "nombreCompleto": "María Elena Gómez",
          "fechaNacimiento": "1992-03-10",
          "fechaExpedicion": "2021-04-01",
          "fechaExpiracion": "2031-04-01",
          "nacionalidad": "Panameña"
        }
        """;

        IActionResult result = await controller.ValidateDocumentWithFile(
            new ValidationWithFileRequestDto
            {
                DocumentType = "cedula_identidad",
                DocumentJson = cedulaJson,
                File = CreateFormFile(BuildPatternJpeg(3), "frente.jpg", "image/jpeg"),
                BackFile = CreateFormFile(BuildPatternJpeg(4), "reverso_borroso.jpg", "image/jpeg")
            },
            CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result);
        var dto = Assert.IsType<ValidationResponseDto>(ok.Value);
        Assert.True(dto.IsValid);
        Assert.Equal("Low", dto.RiskLevel);
        Assert.NotNull(dto.Forensics);
        Assert.False(dto.Forensics.QrDecoded);
        Assert.False(dto.Forensics.MrzDecoded);
        Assert.Null(dto.Forensics.CrossCheckMatched);
        Assert.Contains(dto.Warnings, w => w.Code == "QR_OR_MRZ_NOT_DETECTED");
    }

    /// <summary>
    /// Cortocircuito de seguridad: un PDF con acción /JavaScript nunca ejecuta extracción QR/MRZ.
    /// </summary>
    [Fact]
    public async Task QrExtractor_SkipsExtractionWhenPdfHasActiveContentSecurityBlock()
    {
        ValidationsController controller = CreateController();
        string cufe = BuildSyntheticSfepCufe("15567891700123", "45", "20260601", "202612");
        string qrUrl = $"https://dgi-fep.mef.gob.pa/Consultas/FacturasPorCUFE?chFE={cufe}";
        byte[] maliciousPdf = BuildPdfWithEmbeddedQrJpeg(qrUrl, extraCatalogAction: "/OpenAction << /S /JavaScript /JS (app.alert(1)) >>");

        string invoiceJson = """
        {
          "numeroFactura": "FAC-202612",
          "rucEmisor": "1556789-1-700123",
          "nombreCliente": "Comercial Istmo S.A.",
          "fechaEmision": "2026-06-01",
          "fechaVencimiento": "2026-07-01",
          "subtotal": 100.00,
          "itbms": 7.00,
          "total": 107.00,
          "moneda": "USD"
        }
        """;

        IActionResult result = await controller.ValidateDocumentWithFile(
            new ValidationWithFileRequestDto
            {
                DocumentType = "factura_comercial",
                DocumentJson = invoiceJson,
                File = CreateFormFile(maliciousPdf, "factura_js.pdf", "application/pdf")
            },
            CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result);
        var dto = Assert.IsType<ValidationResponseDto>(ok.Value);
        Assert.False(dto.IsValid);
        Assert.Contains(dto.Errors, e => e.Code == "SUSPICIOUS_PDF_ACTIVE_CONTENT");
        Assert.NotNull(dto.Forensics);
        Assert.False(dto.Forensics.QrDecoded);
        Assert.Null(dto.Forensics.CrossCheckMatched);
    }

    /// <summary>
    /// Verifica soporte de formato pipe '|' del reverso de cédula panameña con normalización de tildes y ceros líderes.
    /// </summary>
    [Fact]
    public async Task QrExtractor_PipeDelimitedCedulaQrMatchesNormalizedCedulaAndAccents()
    {
        ValidationsController controller = CreateController();
        byte[] backQr = RenderQrPng("8-888-8888|JOSE ANGEL|PEREZ GOMEZ|1995-05-15|2032-06-01");

        string cedulaJson = """
        {
          "numeroCedula": "08-0888-08888",
          "nombreCompleto": "José Ángel Pérez Gómez",
          "fechaNacimiento": "1995-05-15",
          "fechaExpedicion": "2022-06-01",
          "fechaExpiracion": "2032-06-01",
          "nacionalidad": "Panameña"
        }
        """;

        IActionResult result = await controller.ValidateDocumentWithFile(
            new ValidationWithFileRequestDto
            {
                DocumentType = "cedula_identidad",
                DocumentJson = cedulaJson,
                File = CreateFormFile(BuildPatternJpeg(5), "frente.jpg", "image/jpeg"),
                BackFile = CreateFormFile(backQr, "reverso_qr.png", "image/png")
            },
            CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result);
        var dto = Assert.IsType<ValidationResponseDto>(ok.Value);
        Assert.True(dto.IsValid);
        Assert.True(dto.Forensics!.QrDecoded);
        Assert.True(dto.Forensics.CrossCheckMatched);
    }

    /// <summary>
    /// Verifica que QrPayloadParser descarte limpiamente payloads clave=valor irrelevantes sin falsos positivos.
    /// </summary>
    [Fact]
    public void QrPayloadParser_UnrelatedKeyValuePayloadReturnsFalse()
    {
        bool parsed = QrPayloadParser.TryParseIdentityQr("foo=bar;baz=123", out IdentityBackData? data);

        Assert.False(parsed);
        Assert.Null(data);
    }

    private sealed class StubCedulaOcrProvider(Dictionary<string, object?> fields) : IOcrExtractionProvider
    {
        public bool IsConfigured => true;
        public string ProviderName => "StubCedulaOcr";

        public Task<OcrExtractionResult> ExtractFieldsAsync(
            string documentType,
            ValidatedFileBuffer fileBuffer,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new OcrExtractionResult
            {
                Success = true,
                ProviderName = ProviderName,
                Fields = fields,
                DocumentElement = JsonSerializer.SerializeToElement(fields)
            });
    }

    /// <summary>Verifica que CedulaTextParser lea diseños en dos columnas y fechas con mes abreviado en español.</summary>
    [Fact]
    public void CedulaTextParser_ParsesTwoColumnFrontLayoutAndSpanishDates()
    {
        const string sampleText = """
            NUMERO DE CEDULA:
            08-0888-08888
            NOMBRE COMPLETO:
            JUAN CARLOS PEREZ GOMEZ
            FECHA DE NACIMIENTO: NACIONALIDAD:
            15-MAY-1995 PANAMENA
            FECHA DE EXPEDICION: FECHA DE EXPIRACION:
            2022-06-01 2032-06-01
            """;

        Dictionary<string, object?> parsed = CedulaTextParser.ParseFrontText(sampleText);

        Assert.Equal("8-888-8888", parsed["numeroCedula"]);
        Assert.Equal("JUAN CARLOS PEREZ GOMEZ", parsed["nombreCompleto"]);
        Assert.Equal("1995-05-15", parsed["fechaNacimiento"]);
        Assert.Equal("2022-06-01", parsed["fechaExpedicion"]);
        Assert.Equal("2032-06-01", parsed["fechaExpiracion"]);
        Assert.Equal("Panameña", parsed["nacionalidad"]);
    }

    /// <summary>Verifica auto-extracción parcial desde reverso QR+MRZ sin generar falso positivo de cruce.</summary>
    [Fact]
    public async Task CedulaAutoExtract_EmptyFormWithQrBackExtractsAvailableFieldsWithoutFalseCrossCheck()
    {
        ValidationsController controller = CreateController();
        string validMrz = BuildValidTd1Mrz("8<123<456", "950515", "320601", "PEREZ GOMEZ", "JUAN CARLOS");
        string combinedQr = $"CEDULA=8-123-456;NOMBRE=JUAN CARLOS PEREZ GOMEZ;NAC=1995-05-15;EXP=2032-06-01\n{validMrz}";

        IActionResult result = await controller.ValidateDocumentWithFile(
            new ValidationWithFileRequestDto
            {
                DocumentType = "cedula_identidad",
                DocumentJson = """{"documentType":"cedula_identidad","document":{"numeroCedula":"","nombreCompleto":""}}""",
                File = CreateFormFile(BuildPatternJpeg(6), "frente.jpg", "image/jpeg"),
                BackFile = CreateFormFile(RenderQrPng(combinedQr), "reverso.png", "image/png")
            },
            CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result);
        var dto = Assert.IsType<ValidationResponseDto>(ok.Value);
        Assert.False(dto.IsValid);
        Assert.True(dto.Forensics!.AutoExtracted);
        Assert.Equal("QrMrzBackExtractor", dto.Forensics.ExtractionSource);
        Assert.Null(dto.Forensics.CrossCheckMatched);
        Assert.NotNull(dto.ExtractedDocument);
        Assert.Equal("8-123-456", dto.ExtractedDocument["numeroCedula"]);
        Assert.Equal("Panameña", dto.ExtractedDocument["nacionalidad"]);
        Assert.Single(dto.Errors);
        Assert.Equal("fechaExpedicion", dto.Errors[0].Field);
        Assert.Contains(dto.Warnings, w => w.Code == "IDENTITY_PARTIAL_AUTOEXTRACT");
    }

    /// <summary>Verifica lectura automática del anverso vía OCR y cruce real exitoso contra el reverso QR/MRZ.</summary>
    [Fact]
    public async Task CedulaAutoExtract_FrontOcrAndBackQrPassCrossCheckWithoutManualJson()
    {
        var ocrFrontFields = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            ["numeroCedula"] = "8-123-456",
            ["nombreCompleto"] = "JUAN CARLOS PEREZ GOMEZ",
            ["fechaNacimiento"] = "1995-05-15",
            ["fechaExpedicion"] = "2022-06-01",
            ["fechaExpiracion"] = "2032-06-01",
            ["nacionalidad"] = "Panameña"
        };

        ValidationsController controller = CreateController(new StubCedulaOcrProvider(ocrFrontFields));
        string validMrz = BuildValidTd1Mrz("8<123<456", "950515", "320601", "PEREZ GOMEZ", "JUAN CARLOS");

        IActionResult result = await controller.ValidateDocumentWithFile(
            new ValidationWithFileRequestDto
            {
                DocumentType = "cedula_identidad",
                DocumentJson = null,
                File = CreateFormFile(BuildPatternJpeg(7), "frente.jpg", "image/jpeg"),
                BackFile = CreateFormFile(RenderQrPng(validMrz), "reverso.png", "image/png")
            },
            CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result);
        var dto = Assert.IsType<ValidationResponseDto>(ok.Value);
        Assert.True(dto.IsValid);
        Assert.Equal("Low", dto.RiskLevel);
        Assert.True(dto.Forensics!.AutoExtracted);
        Assert.True(dto.Forensics.QrDecoded);
        Assert.True(dto.Forensics.MrzDecoded);
        Assert.True(dto.Forensics.CrossCheckMatched);
        Assert.Equal("2022-06-01", dto.ExtractedDocument!["fechaExpedicion"]);
    }

    /// <summary>Verifica detección antifraude cuando el anverso leído por OCR contradice el reverso QR/MRZ.</summary>
    [Fact]
    public async Task CedulaAutoExtract_TamperedFrontOcrVsBackQrDetectsMismatch()
    {
        var tamperedFrontFields = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            ["numeroCedula"] = "8-999-999",
            ["nombreCompleto"] = "PEDRO ANTONIO MARTINEZ",
            ["fechaNacimiento"] = "1995-05-15",
            ["fechaExpedicion"] = "2022-06-01",
            ["fechaExpiracion"] = "2032-06-01",
            ["nacionalidad"] = "Panameña"
        };

        ValidationsController controller = CreateController(new StubCedulaOcrProvider(tamperedFrontFields));
        string validMrz = BuildValidTd1Mrz("8<123<456", "950515", "320601", "PEREZ GOMEZ", "JUAN CARLOS");

        IActionResult result = await controller.ValidateDocumentWithFile(
            new ValidationWithFileRequestDto
            {
                DocumentType = "cedula_identidad",
                DocumentJson = null,
                File = CreateFormFile(BuildPatternJpeg(8), "frente_alterado.jpg", "image/jpeg"),
                BackFile = CreateFormFile(RenderQrPng(validMrz), "reverso.png", "image/png")
            },
            CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result);
        var dto = Assert.IsType<ValidationResponseDto>(ok.Value);
        Assert.False(dto.IsValid);
        Assert.Equal("High", dto.RiskLevel);
        Assert.False(dto.Forensics!.CrossCheckMatched);
        Assert.Contains(dto.Errors, e => e.Code == "IDENTITY_CROSSCHECK_MISMATCH" && e.Field == "numeroCedula");
        Assert.Contains(dto.Errors, e => e.Code == "IDENTITY_CROSSCHECK_MISMATCH" && e.Field == "nombreCompleto");
    }

    /// <summary>Verifica integración real con TesseractOcrExtractionProvider en RAM o degradación limpia si falta librería nativa.</summary>
    [Fact]
    public async Task CedulaAutoExtract_RealTesseractProviderReadsSyntheticFrontOrDegradesCleanly()
    {
        using var ocrProvider = new TesseractOcrExtractionProvider(NullLogger<TesseractOcrExtractionProvider>.Instance);
        ValidationsController controller = CreateController(ocrProvider);
        string validMrz = BuildValidTd1Mrz("8<777<888", "950515", "320601", "PEREZ GOMEZ", "JUAN CARLOS");

        byte[] syntheticFront = RenderSyntheticCedulaFrontPng(
            "8-777-888", "JUAN CARLOS PEREZ GOMEZ", "1995-05-15", "2022-06-01", "2032-06-01", "PANAMENA");

        IActionResult result = await controller.ValidateDocumentWithFile(
            new ValidationWithFileRequestDto
            {
                DocumentType = "cedula_identidad",
                DocumentJson = null,
                File = CreateFormFile(syntheticFront, "cedula_frente.png", "image/png"),
                BackFile = CreateFormFile(RenderQrPng(validMrz), "cedula_reverso.png", "image/png")
            },
            CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result);
        var dto = Assert.IsType<ValidationResponseDto>(ok.Value);
        Assert.True(dto.Forensics!.AutoExtracted);
        Assert.NotNull(dto.ExtractedDocument);
        Assert.Equal("8-777-888", dto.ExtractedDocument["numeroCedula"]);

        // En Windows (con librerías nativas Tesseract y fuentes del sistema), valida los 6 campos y cruce real;
        // en Linux sin librería nativa libtesseract, verifica degradación limpia usando QR/MRZ del reverso.
        if (OperatingSystem.IsWindows() && ocrProvider.IsConfigured)
        {
            Assert.True(dto.IsValid);
            Assert.True(dto.Forensics.CrossCheckMatched);
            Assert.Equal("2022-06-01", dto.ExtractedDocument["fechaExpedicion"]);
        }
        else if (!ocrProvider.IsConfigured)
        {
            Assert.Equal("QrMrzBackExtractor", dto.Forensics.ExtractionSource);
            Assert.Contains(dto.Warnings, w => w.Code == "IDENTITY_PARTIAL_AUTOEXTRACT");
        }
    }

    private static byte[] RenderSyntheticCedulaFrontPng(
        string cedula, string name, string birth, string issue, string expiry, string nationality)
    {
        using var surface = SKSurface.Create(new SKImageInfo(900, 540, SKColorType.Bgra8888, SKAlphaType.Opaque));
        SKCanvas canvas = surface.Canvas;
        canvas.Clear(SKColors.White);

        if (SKTypeface.Default is SKTypeface typeface)
        {
            using var labelFont = new SKFont(typeface, 20);
            using var valueFont = new SKFont(typeface, 28);
            using var paint = new SKPaint { Color = SKColors.Black, IsAntialias = true };

            canvas.DrawText("NUMERO DE CEDULA:", 60, 80, SKTextAlign.Left, labelFont, paint);
            canvas.DrawText(cedula, 60, 120, SKTextAlign.Left, valueFont, paint);
            canvas.DrawText("NOMBRE COMPLETO:", 60, 190, SKTextAlign.Left, labelFont, paint);
            canvas.DrawText(name, 60, 230, SKTextAlign.Left, valueFont, paint);
            canvas.DrawText("FECHA DE NACIMIENTO:", 60, 310, SKTextAlign.Left, labelFont, paint);
            canvas.DrawText("NACIONALIDAD:", 480, 310, SKTextAlign.Left, labelFont, paint);
            canvas.DrawText(birth, 60, 350, SKTextAlign.Left, valueFont, paint);
            canvas.DrawText(nationality, 480, 350, SKTextAlign.Left, valueFont, paint);
            canvas.DrawText("FECHA DE EXPEDICION:", 60, 430, SKTextAlign.Left, labelFont, paint);
            canvas.DrawText("FECHA DE EXPIRACION:", 480, 430, SKTextAlign.Left, labelFont, paint);
            canvas.DrawText(issue, 60, 470, SKTextAlign.Left, valueFont, paint);
            canvas.DrawText(expiry, 480, 470, SKTextAlign.Left, valueFont, paint);
        }

        using SKImage image = surface.Snapshot();
        using SKData data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }
}
