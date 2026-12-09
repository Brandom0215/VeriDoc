using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Veridoc.API.Controllers;
using Veridoc.API.DTOs;
using Veridoc.API.Feedback;
using Veridoc.API.Forensics;
using Veridoc.API.Services;
using Veridoc.API.Validators;
using Xunit;

namespace Veridoc.Tests;

#pragma warning disable CS1591
/// <summary>
/// Pruebas de endurecimiento de seguridad, límite máximo de 30 caracteres en campos de texto,
/// forense PDF avanzado (límite de páginas, revisiones incrementales y fechas modificadas)
/// y detección de fotos o PDFs que no corresponden a cédulas ni facturas.
/// </summary>
public class SecurityHardeningAndRelevanceTests
{
    private static readonly DateOnly FixedReferenceDate = new(2026, 6, 15);

    private const string ValidInvoiceJson = """
        {
          "numeroFactura": "FAC-202699",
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

    private const string ValidCedulaJson = """
        {
          "numeroCedula": "8-888-8888",
          "nombreCompleto": "Juan Carlos Pérez Gómez",
          "fechaNacimiento": "1995-05-15",
          "fechaExpedicion": "2022-06-01",
          "fechaExpiracion": "2032-06-01",
          "nacionalidad": "Panameña"
        }
        """;

    private static ValidationsController CreateControllerWithRelevanceEnabled()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Security:FingerprintHmacKey"] = "veridoc-hardening-test-hmac-key-2026-0123456789",
                ["DocumentRelevance:Enabled"] = "true"
            })
            .Build();

        var fingerprintService = new FingerprintService(config);
        var forensicsService = new FileForensicsService(
            fingerprintService,
            NullLogger<FileForensicsService>.Instance,
            fingerprintStore: null,
            configuration: config,
            malwareScanner: new EicarDemoMalwareScannerService());

        var relevanceInspector = new DocumentRelevanceInspector(
            NullLogger<DocumentRelevanceInspector>.Instance,
            config);

        var validationService = new ValidationService(
            [new CedulaIdentidadValidator(), new FacturaComercialValidator()],
            NullLogger<ValidationService>.Instance,
            dbContext: null,
            configuration: config,
            fingerprintService: fingerprintService,
            fingerprintStore: null,
            fileForensicsService: forensicsService,
            documentRelevanceInspector: relevanceInspector);

        return new ValidationsController(validationService)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { TraceIdentifier = "corr-hardening-test" }
            }
        };
    }

    private static IFormFile CreateFormFile(byte[] bytes, string fileName, string contentType)
    {
        var stream = new MemoryStream(bytes);
        return new FormFile(stream, 0, bytes.Length, "file", fileName)
        {
            Headers = new HeaderDictionary(),
            ContentType = contentType
        };
    }

    private static byte[] BuildPdfWithPagesAndText(
        int pageCount,
        string? firstPageText = null,
        string? creationDate = null,
        string? modDate = null,
        bool appendIncrementalEof = false)
    {
        var sb = new StringBuilder();
        var offsets = new List<int>();

        sb.Append("%PDF-1.4\n");

        // 1: Catalog
        offsets.Add(Encoding.ASCII.GetByteCount(sb.ToString()));
        sb.Append("1 0 obj\n<< /Type /Catalog /Pages 2 0 R >>\nendobj\n");

        // Page object numbers start at 5 (or 6 if content stream present)
        bool hasText = !string.IsNullOrWhiteSpace(firstPageText);
        int firstPageObjNum = hasText ? 6 : 5;
        string kidsList = string.Join(" ", Enumerable.Range(firstPageObjNum, pageCount).Select(n => $"{n} 0 R"));

        // 2: Pages
        offsets.Add(Encoding.ASCII.GetByteCount(sb.ToString()));
        sb.Append($"2 0 obj\n<< /Type /Pages /Kids [{kidsList}] /Count {pageCount} >>\nendobj\n");

        // 3: Info
        var infoExtras = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(creationDate))
        {
            infoExtras.Append($" /CreationDate ({creationDate})");
        }

        if (!string.IsNullOrWhiteSpace(modDate))
        {
            infoExtras.Append($" /ModDate ({modDate})");
        }

        offsets.Add(Encoding.ASCII.GetByteCount(sb.ToString()));
        sb.Append($"3 0 obj\n<< /Producer (DGI Facturacion Electronica PA){infoExtras} >>\nendobj\n");

        // 4: Font
        offsets.Add(Encoding.ASCII.GetByteCount(sb.ToString()));
        sb.Append("4 0 obj\n<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>\nendobj\n");

        // 5 (optional): Content stream for page 1
        if (hasText)
        {
            string escaped = firstPageText!.Replace("\\", "\\\\").Replace("(", "\\(").Replace(")", "\\)");
            string streamBody = $"BT /F1 11 Tf 40 720 Td ({escaped}) Tj ET";
            offsets.Add(Encoding.ASCII.GetByteCount(sb.ToString()));
            sb.Append($"5 0 obj\n<< /Length {Encoding.ASCII.GetByteCount(streamBody)} >>\nstream\n{streamBody}\nendstream\nendobj\n");
        }

        // Pages
        for (int i = 0; i < pageCount; i++)
        {
            int objNum = firstPageObjNum + i;
            offsets.Add(Encoding.ASCII.GetByteCount(sb.ToString()));
            string pageExtras = i == 0 && hasText
                ? " /Resources << /Font << /F1 4 0 R >> >> /Contents 5 0 R"
                : string.Empty;
            sb.Append($"{objNum} 0 obj\n<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792]{pageExtras} >>\nendobj\n");
        }

        int objCount = offsets.Count + 1;
        int xrefOffset = Encoding.ASCII.GetByteCount(sb.ToString());
        sb.Append("xref\n");
        sb.Append($"0 {objCount}\n");
        sb.Append("0000000000 65535 f \n");
        foreach (int offset in offsets)
        {
            sb.Append(offset.ToString("D10", CultureInfo.InvariantCulture));
            sb.Append(" 00000 n \n");
        }

        sb.Append($"trailer\n<< /Size {objCount} /Root 1 0 R /Info 3 0 R >>\n");
        sb.Append("startxref\n");
        sb.Append(xrefOffset.ToString(CultureInfo.InvariantCulture));
        sb.Append("\n%%EOF\n");

        if (appendIncrementalEof)
        {
            sb.Append("% incremental edit simulation\n%%EOF\n");
        }

        return Encoding.ASCII.GetBytes(sb.ToString());
    }

    private static byte[] BuildVibrantRandomPhotoJpeg(int width = 400, int height = 300)
    {
        using var image = new Image<Rgba32>(width, height);
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                // Paisaje colorido saturado (cielo azul intenso + pasto verde saturado, sin líneas de texto)
                if (y < height / 2)
                {
                    image[x, y] = new Rgba32(25, (byte)(120 + (y * 60 / height)), 235);
                }
                else
                {
                    image[x, y] = new Rgba32(30, (byte)(140 + ((x + y) % 40)), 35);
                }
            }
        }

        using var ms = new MemoryStream();
        image.SaveAsJpeg(ms);
        return ms.ToArray();
    }

    private static byte[] BuildSyntheticDocumentScanPng(int width = 500, int height = 650)
    {
        // Simula una factura impresa: hoja blanca con múltiples renglones de texto negro de alto contraste
        using var image = new Image<Rgba32>(width, height, new Rgba32(248, 248, 248));
        for (int rowBlock = 40; rowBlock < height - 50; rowBlock += 26)
        {
            for (int y = rowBlock; y < rowBlock + 8 && y < height; y++)
            {
                for (int x = 35; x < width - 45; x++)
                {
                    // Simular caracteres y espacios entre palabras
                    if ((x % 11) < 5 && (x % 67) < 52)
                    {
                        image[x, y] = new Rgba32(25, 25, 28);
                    }
                }
            }
        }

        using var ms = new MemoryStream();
        image.SaveAsPng(ms);
        return ms.ToArray();
    }

    [Fact]
    public void CedulaValidator_RejectsTextFieldsExceeding30Characters()
    {
        var validator = new CedulaIdentidadValidator();
        string thirtyOneChars = new('A', 31);
        string json = $$"""
        {
          "numeroCedula": "8-888-8888",
          "nombreCompleto": "{{thirtyOneChars}}",
          "fechaNacimiento": "1995-05-15",
          "fechaExpedicion": "2022-06-01",
          "fechaExpiracion": "2032-06-01",
          "nacionalidad": "Panameña"
        }
        """;

        using JsonDocument doc = JsonDocument.Parse(json);
        List<ValidationErrorDto> errors = validator.Validate(doc.RootElement, FixedReferenceDate);

        Assert.Contains(errors, e => e.Field == "nombreCompleto" && e.Code == "INVALID_FORMAT" && e.Message.Contains("30"));
    }

    [Fact]
    public void CedulaValidator_AcceptsTextFieldsWithExactly30Characters()
    {
        var validator = new CedulaIdentidadValidator();
        string thirtyChars = new('A', 30);
        string json = $$"""
        {
          "numeroCedula": "8-888-8888",
          "nombreCompleto": "{{thirtyChars}}",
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

    [Fact]
    public void FacturaValidator_RejectsNombreClienteExceeding30Characters_ButAllowsValid66CharCufe()
    {
        var validator = new FacturaComercialValidator();
        string thirtyOneChars = new('B', 31);
        const string validCufe = "FE0120000015567891700123000020260601000000000100111234567890123456";
        string json = $$"""
        {
          "numeroFactura": "FAC-0001",
          "rucEmisor": "1556789-1-700123",
          "nombreCliente": "{{thirtyOneChars}}",
          "fechaEmision": "2026-06-01",
          "fechaVencimiento": "2026-07-01",
          "subtotal": 100.00,
          "itbms": 7.00,
          "total": 107.00,
          "moneda": "USD",
          "cufe": "{{validCufe}}"
        }
        """;

        using JsonDocument doc = JsonDocument.Parse(json);
        List<ValidationErrorDto> errors = validator.Validate(doc.RootElement, FixedReferenceDate);

        Assert.Contains(errors, e => e.Field == "nombreCliente" && e.Code == "INVALID_FORMAT" && e.Message.Contains("30"));
        Assert.DoesNotContain(errors, e => e.Field == "cufe");
    }

    [Fact]
    public async Task PdfForensics_RejectsPdfExceeding20Pages()
    {
        ValidationsController controller = CreateControllerWithRelevanceEnabled();
        byte[] oversizedPagesPdf = BuildPdfWithPagesAndText(pageCount: 21, firstPageText: "Factura Comercial RUC ITBMS Total");

        IActionResult result = await controller.ValidateDocumentWithFile(
            new ValidationWithFileRequestDto
            {
                DocumentType = "factura_comercial",
                DocumentJson = ValidInvoiceJson,
                File = CreateFormFile(oversizedPagesPdf, "documento_largo.pdf", "application/pdf")
            },
            CancellationToken.None);

        var obj = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status400BadRequest, obj.StatusCode);
        var error = Assert.IsType<ApiErrorResponseDto>(obj.Value);
        Assert.Equal(FeedbackCodes.PdfPageLimitExceeded, error.ErrorCode);
    }

    [Fact]
    public async Task PdfForensics_DetectsIncrementalUpdateAndModifiedDateAnomaly()
    {
        ValidationsController controller = CreateControllerWithRelevanceEnabled();
        byte[] editedPdf = BuildPdfWithPagesAndText(
            pageCount: 1,
            firstPageText: "FACTURA COMERCIAL FAC-202699 RUC 1556789-1-700123 ITBMS 7.00 TOTAL 107.00 USD",
            creationDate: "D:20260601100000Z",
            modDate: "D:20260602153000Z",
            appendIncrementalEof: true);

        IActionResult result = await controller.ValidateDocumentWithFile(
            new ValidationWithFileRequestDto
            {
                DocumentType = "factura_comercial",
                DocumentJson = ValidInvoiceJson,
                File = CreateFormFile(editedPdf, "factura_modificada.pdf", "application/pdf")
            },
            CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result);
        var dto = Assert.IsType<ValidationResponseDto>(ok.Value);
        Assert.True(dto.IsValid);
        Assert.Contains(dto.Warnings, w => w.Code == FeedbackCodes.ForensicPdfIncrementalUpdate);
        Assert.Contains(dto.Warnings, w => w.Code == FeedbackCodes.ForensicPdfDateMismatch);
        Assert.True(dto.RiskScore >= 45);
    }

    [Theory]
    [InlineData("cedula_identidad")]
    [InlineData("factura_comercial")]
    public async Task Relevance_RejectsUnrelatedColorfulLandscapePhoto(string docType)
    {
        ValidationsController controller = CreateControllerWithRelevanceEnabled();
        byte[] landscapePhoto = BuildVibrantRandomPhotoJpeg();

        IActionResult result = await controller.ValidateDocumentWithFile(
            new ValidationWithFileRequestDto
            {
                DocumentType = docType,
                DocumentJson = docType == "cedula_identidad" ? ValidCedulaJson : ValidInvoiceJson,
                File = CreateFormFile(landscapePhoto, "foto_paisaje.jpg", "image/jpeg")
            },
            CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result);
        var dto = Assert.IsType<ValidationResponseDto>(ok.Value);
        Assert.False(dto.IsValid);
        Assert.Equal("High", dto.RiskLevel);
        Assert.Contains(dto.Errors, e => e.Code == FeedbackCodes.UnrelatedDocumentContent);
    }

    [Fact]
    public async Task Relevance_RejectsUnrelatedEssayPdfForInvoice()
    {
        ValidationsController controller = CreateControllerWithRelevanceEnabled();
        byte[] unrelatedPdf = BuildPdfWithPagesAndText(
            pageCount: 1,
            firstPageText: "Receta de cocina panamena: arroz con pollo ingredientes cebolla pimenton culantro cocinar veinte minutos");

        IActionResult result = await controller.ValidateDocumentWithFile(
            new ValidationWithFileRequestDto
            {
                DocumentType = "factura_comercial",
                DocumentJson = ValidInvoiceJson,
                File = CreateFormFile(unrelatedPdf, "receta.pdf", "application/pdf")
            },
            CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result);
        var dto = Assert.IsType<ValidationResponseDto>(ok.Value);
        Assert.False(dto.IsValid);
        Assert.Contains(dto.Errors, e => e.Code == FeedbackCodes.UnrelatedDocumentContent);
    }

    [Fact]
    public async Task Relevance_RejectsInvoicePdfUploadedAsCedula()
    {
        ValidationsController controller = CreateControllerWithRelevanceEnabled();
        byte[] invoicePdf = BuildPdfWithPagesAndText(
            pageCount: 1,
            firstPageText: "FACTURA ELECTRONICA DGI RUC 1556789-1-700123 SUBTOTAL 100.00 ITBMS 7.00 TOTAL 107.00 USD");

        IActionResult result = await controller.ValidateDocumentWithFile(
            new ValidationWithFileRequestDto
            {
                DocumentType = "cedula_identidad",
                DocumentJson = ValidCedulaJson,
                File = CreateFormFile(invoicePdf, "esto_es_una_factura.pdf", "application/pdf")
            },
            CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result);
        var dto = Assert.IsType<ValidationResponseDto>(ok.Value);
        Assert.False(dto.IsValid);
        Assert.Contains(dto.Errors, e =>
            e.Code == FeedbackCodes.UnrelatedDocumentContent &&
            e.Message.Contains("factura", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Relevance_RejectsBlankPdfWithoutTextOrImages()
    {
        ValidationsController controller = CreateControllerWithRelevanceEnabled();
        byte[] blankPdf = BuildPdfWithPagesAndText(pageCount: 1, firstPageText: null);

        IActionResult result = await controller.ValidateDocumentWithFile(
            new ValidationWithFileRequestDto
            {
                DocumentType = "factura_comercial",
                DocumentJson = ValidInvoiceJson,
                File = CreateFormFile(blankPdf, "vacio.pdf", "application/pdf")
            },
            CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result);
        var dto = Assert.IsType<ValidationResponseDto>(ok.Value);
        Assert.False(dto.IsValid);
        Assert.Contains(dto.Errors, e => e.Code == FeedbackCodes.UnrelatedDocumentContent);
    }

    [Fact]
    public async Task Relevance_AcceptsLegibleDocumentScanImageForInvoice()
    {
        ValidationsController controller = CreateControllerWithRelevanceEnabled();
        byte[] invoiceScan = BuildSyntheticDocumentScanPng();

        IActionResult result = await controller.ValidateDocumentWithFile(
            new ValidationWithFileRequestDto
            {
                DocumentType = "factura_comercial",
                DocumentJson = ValidInvoiceJson,
                File = CreateFormFile(invoiceScan, "factura_escaneada.png", "image/png")
            },
            CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result);
        var dto = Assert.IsType<ValidationResponseDto>(ok.Value);
        Assert.True(dto.IsValid);
        Assert.DoesNotContain(dto.Errors, e => e.Code == FeedbackCodes.UnrelatedDocumentContent);
    }
}
