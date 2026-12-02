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
using Veridoc.API.Data;
using Veridoc.API.DTOs;
using Veridoc.API.Extraction;
using Veridoc.API.Forensics;
using Veridoc.API.Models;
using Veridoc.API.Services;
using Veridoc.API.Validators;
using Xunit;
using ZXing;
using ZXing.Common;
using ZXing.QrCode;

namespace Veridoc.Tests;

/// <summary>
/// Suite de pruebas de Fase 4 (v2.0): Extracción automática de facturas PDF nativas (PdfPig),
/// integración end-to-end con cruce QR/CUFE (Fase 3) y puertos desacoplados OCR/DGI.
/// Cubre el Caso #64 de la Matriz de Casos de Prueba más escenarios de seguridad y extensibilidad.
/// </summary>
public class LocalPdfTextExtractorTests
{
    private sealed class InMemoryFingerprintStore : IDocumentFingerprintStore
    {
        public List<HuellaDocumental> Records { get; } = new();

        public Task<bool> ExistsAsync(string tipoHuella, string valorHash, CancellationToken cancellationToken = default) =>
            Task.FromResult(Records.Any(r =>
                string.Equals(r.TipoHuella, tipoHuella, StringComparison.Ordinal) &&
                string.Equals(r.ValorHash, valorHash, StringComparison.Ordinal)));

        public Task<IReadOnlyList<long>> GetPerceptualHashBitsAsync(string codigoTipoDocumento, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<long>>(Records
                .Where(r => r.TipoHuella == "IMAGE_PHASH" &&
                            string.Equals(r.CodigoTipoDocumento, codigoTipoDocumento, StringComparison.OrdinalIgnoreCase) &&
                            r.ValorPHashBits.HasValue)
                .Select(r => r.ValorPHashBits!.Value)
                .ToList());

        public Task SaveAsync(HuellaDocumental huella, CancellationToken cancellationToken = default)
        {
            Records.Add(huella);
            return Task.CompletedTask;
        }
    }

    private sealed class StubOcrProvider : IOcrExtractionProvider
    {
        private readonly Dictionary<string, object?> _fields;
        public bool IsConfigured => true;
        public string ProviderName => "MockCloudOcr";

        public StubOcrProvider(Dictionary<string, object?> fields) => _fields = fields;

        public Task<OcrExtractionResult> ExtractFieldsAsync(
            string documentType,
            ValidatedFileBuffer fileBuffer,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new OcrExtractionResult
            {
                Success = true,
                ProviderName = ProviderName,
                Fields = _fields,
                DocumentElement = JsonSerializer.SerializeToElement(_fields)
            });
    }

    private sealed class StubDgiClient : IDgiVerificationClient
    {
        private readonly DgiVerificationStatus _status;
        public bool IsConfigured => true;
        public string ProviderName => "MockPacDgi";

        public StubDgiClient(DgiVerificationStatus status) => _status = status;

        public Task<DgiVerificationResult> VerifyCufeAsync(string cufe, CancellationToken cancellationToken = default) =>
            Task.FromResult(new DgiVerificationResult(_status, ProviderName));
    }

    private static ValidationsController CreateController(
        IOcrExtractionProvider? ocrProvider = null,
        IDgiVerificationClient? dgiClient = null)
    {
        var store = new InMemoryFingerprintStore();
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Security:FingerprintHmacKey"] = "veridoc-phase4-unit-test-hmac-key"
            })
            .Build();

        var fingerprintService = new FingerprintService(config);
        var forensicsService = new FileForensicsService(
            fingerprintService,
            NullLogger<FileForensicsService>.Instance,
            store,
            config,
            new EicarDemoMalwareScannerService());

        var validationService = new ValidationService(
            new IDocumentValidator[] { new CedulaIdentidadValidator(), new FacturaComercialValidator() },
            NullLogger<ValidationService>.Instance,
            dbContext: null,
            configuration: config,
            fingerprintService: fingerprintService,
            fingerprintStore: store,
            fileForensicsService: forensicsService,
            qrAndMrzExtractorService: new QrAndMrzExtractorService(NullLogger<QrAndMrzExtractorService>.Instance),
            crossCheckService: new CrossCheckService(),
            localPdfTextExtractor: new LocalPdfTextExtractor(NullLogger<LocalPdfTextExtractor>.Instance),
            ocrExtractionProvider: ocrProvider ?? new NullOcrExtractionProvider(),
            dgiVerificationClient: dgiClient ?? new NullDgiVerificationClient());

        return new ValidationsController(validationService)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { TraceIdentifier = "corr-phase4-test" }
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

    private static string BuildSyntheticSfepCufe(string rucCompactDigits, string dv2, string yyyymmdd, string invoiceDigits)
    {
        string ruc20 = rucCompactDigits.PadLeft(20, '0');
        string nro10 = invoiceDigits.PadLeft(10, '0');
        string cufe = $"FE012{ruc20}{dv2}0001{yyyymmdd}{nro10}00101112345678999";
        Assert.Equal(66, cufe.Length);
        return cufe;
    }

    private static byte[] RenderQrJpeg(string payload, out int width, out int height)
    {
        var writer = new QRCodeWriter();
        BitMatrix matrix = writer.encode(payload, BarcodeFormat.QR_CODE, 260, 260);
        width = matrix.Width;
        height = matrix.Height;

        using var image = new Image<Rgba32>(width, height, Color.White);
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                if (matrix[x, y])
                {
                    image[x, y] = Color.Black;
                }
            }
        }

        using var ms = new MemoryStream();
        image.SaveAsJpeg(ms, new SixLabors.ImageSharp.Formats.Jpeg.JpegEncoder { Quality = 95 });
        return ms.ToArray();
    }

    /// <summary>
    /// Construye un PDF nativo válido con texto seleccionable y, opcionalmente, un QR embebido y/o acción de catálogo.
    /// </summary>
    private static byte[] BuildNativeTextPdf(
        string[] lines,
        string? embeddedQrPayload = null,
        string? extraCatalogAction = null)
    {
        byte[]? qrJpeg = null;
        int qrW = 0;
        int qrH = 0;
        if (!string.IsNullOrWhiteSpace(embeddedQrPayload))
        {
            qrJpeg = RenderQrJpeg(embeddedQrPayload, out qrW, out qrH);
        }

        var contentSb = new StringBuilder();
        if (lines.Length > 0)
        {
            contentSb.Append("BT\n/F1 11 Tf\n");
            int y = 760;
            foreach (string line in lines)
            {
                string escaped = line.Replace("\\", "\\\\").Replace("(", "\\(").Replace(")", "\\)");
                contentSb.Append($"1 0 0 1 40 {y} Tm ({escaped}) Tj\n");
                y -= 16;
            }
            contentSb.Append("ET\n");
        }

        if (qrJpeg is not null)
        {
            contentSb.Append("q 140 0 0 140 420 580 cm /Im1 Do Q\n");
        }

        byte[] contentBytes = Encoding.ASCII.GetBytes(contentSb.ToString());
        using var pdf = new MemoryStream();
        var offsets = new List<long>();

        void WriteAscii(string text)
        {
            byte[] b = Encoding.ASCII.GetBytes(text);
            pdf.Write(b, 0, b.Length);
        }

        WriteAscii("%PDF-1.4\n");

        // 1: Catalog
        offsets.Add(pdf.Position);
        string extra = string.IsNullOrWhiteSpace(extraCatalogAction) ? string.Empty : $" {extraCatalogAction}";
        WriteAscii($"1 0 obj\n<< /Type /Catalog /Pages 2 0 R{extra} >>\nendobj\n");

        // 2: Pages
        offsets.Add(pdf.Position);
        WriteAscii("2 0 obj\n<< /Type /Pages /Kids [3 0 R] /Count 1 >>\nendobj\n");

        // 3: Page
        offsets.Add(pdf.Position);
        string xobjEntry = qrJpeg is not null ? " /XObject << /Im1 6 0 R >>" : string.Empty;
        WriteAscii($"3 0 obj\n<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Resources << /Font << /F1 4 0 R >>{xobjEntry} >> /Contents 5 0 R >>\nendobj\n");

        // 4: Font
        offsets.Add(pdf.Position);
        WriteAscii("4 0 obj\n<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>\nendobj\n");

        // 5: Content stream
        offsets.Add(pdf.Position);
        WriteAscii($"5 0 obj\n<< /Length {contentBytes.Length} >>\nstream\n");
        pdf.Write(contentBytes, 0, contentBytes.Length);
        WriteAscii("\nendstream\nendobj\n");

        // 6: Optional QR Image XObject
        if (qrJpeg is not null)
        {
            offsets.Add(pdf.Position);
            WriteAscii($"6 0 obj\n<< /Type /XObject /Subtype /Image /Width {qrW} /Height {qrH} /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode /Length {qrJpeg.Length} >>\nstream\n");
            pdf.Write(qrJpeg, 0, qrJpeg.Length);
            WriteAscii("\nendstream\nendobj\n");
        }

        long xrefOffset = pdf.Position;
        WriteAscii($"xref\n0 {offsets.Count + 1}\n0000000000 65535 f \n");
        foreach (long off in offsets)
        {
            WriteAscii(off.ToString("D10", CultureInfo.InvariantCulture) + " 00000 n \n");
        }

        WriteAscii($"trailer\n<< /Size {offsets.Count + 1} /Root 1 0 R >>\nstartxref\n{xrefOffset}\n%%EOF\n");
        return pdf.ToArray();
    }

    private static byte[] BuildSimpleImageJpeg()
    {
        using var img = new Image<Rgba32>(120, 120, Color.LightGray);
        using var ms = new MemoryStream();
        img.SaveAsJpeg(ms);
        return ms.ToArray();
    }

    /// <summary>
    /// Caso 64: Factura electrónica PDF nativa con texto seleccionable (sin documentJson manual)
    /// autocompleta campos y valida todas las reglas fiscales.
    /// </summary>
    [Fact]
    public async Task LocalPdfTextExtractor_ExtractsFieldsFromNativePdf()
    {
        ValidationsController controller = CreateController();
        Assert.True(PanamaRucDvValidator.TryCalculateDv("1556789-1-700123", out string validDv));
        string cufe = BuildSyntheticSfepCufe("15567891700123", validDv, "20260610", "202640");

        byte[] nativePdf = BuildNativeTextPdf([
            "FACTURA ELECTRONICA CAFE - PANAMA",
            "No. Factura: FAC-202640",
            $"RUC Emisor: 1556789-1-700123 DV {validDv}",
            "Cliente: Comercial Istmo S.A.",
            "Fecha de Emision: 2026-06-10",
            "Fecha de Vencimiento: 2026-07-10",
            "Subtotal: $100.00",
            "ITBMS (7%): $7.00",
            "Total a Pagar: $107.00",
            "Moneda: USD",
            $"CUFE: {cufe}"
        ]);

        IActionResult result = await controller.ValidateDocumentWithFile(
            new ValidationWithFileRequestDto
            {
                DocumentType = "factura_comercial",
                DocumentJson = null,
                File = CreateFormFile(nativePdf, "factura_nativa.pdf", "application/pdf")
            },
            CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result);
        var dto = Assert.IsType<ValidationResponseDto>(ok.Value);
        Assert.True(dto.IsValid);
        Assert.Equal("Low", dto.RiskLevel);
        Assert.NotNull(dto.Forensics);
        Assert.True(dto.Forensics.AutoExtracted);
        Assert.Equal("LocalPdfTextExtractor", dto.Forensics.ExtractionSource);
        Assert.NotNull(dto.ExtractedDocument);
        Assert.Equal("FAC-202640", dto.ExtractedDocument["numeroFactura"]);
        Assert.Equal("1556789-1-700123", dto.ExtractedDocument["rucEmisor"]);
        Assert.Equal(validDv, dto.ExtractedDocument["dv"]);
        Assert.Equal(107.00m, dto.ExtractedDocument["total"]);
        Assert.Equal("USD", dto.ExtractedDocument["moneda"]);
        Assert.Equal(cufe, dto.ExtractedDocument["cufe"]);
    }

    /// <summary>
    /// Integración completa Fase 3 + Fase 4: PDF nativo con texto seleccionable y QR embebido,
    /// enviado con formulario vacío (como hace DemoClient) -> autocompleta y valida cruce QR/CUFE.
    /// </summary>
    [Fact]
    public async Task LocalPdfTextExtractor_NativePdfWithEmbeddedQrPassesCrossCheckWithoutManualJson()
    {
        ValidationsController controller = CreateController();
        Assert.True(PanamaRucDvValidator.TryCalculateDv("1556789-1-700123", out string validDv));
        string cufe = BuildSyntheticSfepCufe("15567891700123", validDv, "20260611", "202641");
        string qrUrl = $"https://dgi-fep.mef.gob.pa/Consultas/FacturasPorCUFE?chFE={cufe}&dVTot=107.00";

        byte[] nativePdfWithQr = BuildNativeTextPdf(
            [
                "No. Factura: FAC-202641",
                $"RUC: 1556789-1-700123 DV {validDv}",
                "Receptor: Distribuidora Canal S.A.",
                "Fecha de Emision: 11/06/2026",
                "Subtotal: B/. 100.00",
                "ITBMS: B/. 7.00",
                "Total: B/. 107.00",
                $"CUFE: {cufe}"
            ],
            embeddedQrPayload: qrUrl);

        // Simula formulario vacío enviado por Veridoc.DemoClient
        string emptyFormJson = """
        {
          "documentType": "factura_comercial",
          "document": {
            "numeroFactura": "",
            "rucEmisor": "",
            "subtotal": null,
            "itbms": null,
            "total": null
          }
        }
        """;

        IActionResult result = await controller.ValidateDocumentWithFile(
            new ValidationWithFileRequestDto
            {
                DocumentType = "factura_comercial",
                DocumentJson = emptyFormJson,
                File = CreateFormFile(nativePdfWithQr, "cafe_sfep.pdf", "application/pdf")
            },
            CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result);
        var dto = Assert.IsType<ValidationResponseDto>(ok.Value);
        Assert.True(dto.IsValid);
        Assert.NotNull(dto.Forensics);
        Assert.True(dto.Forensics.AutoExtracted);
        Assert.True(dto.Forensics.QrDecoded);
        Assert.True(dto.Forensics.CrossCheckMatched);
        Assert.Equal("PAB", dto.ExtractedDocument!["moneda"]);
    }

    /// <summary>
    /// Integración antifraude: PDF nativo sin JSON cuyo texto impreso contradice el total del QR embebido.
    /// </summary>
    [Fact]
    public async Task LocalPdfTextExtractor_NativePdfTextContradictingEmbeddedQrDetectsMismatch()
    {
        ValidationsController controller = CreateController();
        Assert.True(PanamaRucDvValidator.TryCalculateDv("1556789-1-700123", out string validDv));
        string cufe = BuildSyntheticSfepCufe("15567891700123", validDv, "20260612", "202642");
        string qrUrl = $"https://dgi-fep.mef.gob.pa/Consultas/FacturasPorCUFE?chFE={cufe}&dVTot=107.00";

        // Texto alterado a 214.00 mientras el QR dice 107.00
        byte[] tamperedPdf = BuildNativeTextPdf(
            [
                "No. Factura: FAC-202642",
                $"RUC: 1556789-1-700123 DV {validDv}",
                "Cliente: Distribuidora Canal S.A.",
                "Fecha de Emision: 2026-06-12",
                "Subtotal: $200.00",
                "ITBMS: $14.00",
                "Total: $214.00",
                "Moneda: USD"
            ],
            embeddedQrPayload: qrUrl);

        IActionResult result = await controller.ValidateDocumentWithFile(
            new ValidationWithFileRequestDto
            {
                DocumentType = "factura_comercial",
                DocumentJson = null,
                File = CreateFormFile(tamperedPdf, "cafe_alterada.pdf", "application/pdf")
            },
            CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result);
        var dto = Assert.IsType<ValidationResponseDto>(ok.Value);
        Assert.False(dto.IsValid);
        Assert.Equal("High", dto.RiskLevel);
        Assert.True(dto.Forensics!.AutoExtracted);
        Assert.True(dto.Forensics.QrDecoded);
        Assert.False(dto.Forensics.CrossCheckMatched);
        Assert.Contains(dto.Errors, e => e.Code == "QR_DATA_MISMATCH" && e.Field == "total");
    }

    /// <summary>
    /// Reglas aritméticas sobre PDF auto-extraído: total inconsistente con subtotal + itbms.
    /// </summary>
    [Fact]
    public async Task LocalPdfTextExtractor_AutoExtractedInconsistentTotalFailsValidation()
    {
        ValidationsController controller = CreateController();
        byte[] badMathPdf = BuildNativeTextPdf([
            "No. Factura: FAC-202643",
            "RUC: 1556789-1-700123",
            "Cliente: Comercial Istmo S.A.",
            "Fecha de Emision: 2026-06-12",
            "Subtotal: $100.00",
            "ITBMS: $7.00",
            "Total: $125.00",
            "Moneda: USD"
        ]);

        IActionResult result = await controller.ValidateDocumentWithFile(
            new ValidationWithFileRequestDto
            {
                DocumentType = "factura_comercial",
                DocumentJson = null,
                File = CreateFormFile(badMathPdf, "factura_suma_erronea.pdf", "application/pdf")
            },
            CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result);
        var dto = Assert.IsType<ValidationResponseDto>(ok.Value);
        Assert.False(dto.IsValid);
        Assert.True(dto.Forensics!.AutoExtracted);
        Assert.Contains(dto.Errors, e => e.Code == "INCONSISTENT_TOTAL");
    }

    /// <summary>
    /// Degradación limpia: PDF escaneado sin texto seleccionable (sin OCR configurado) emite advertencia informativa.
    /// </summary>
    [Fact]
    public async Task LocalPdfTextExtractor_ScannedPdfWithoutTextEmitsInfoWarning()
    {
        ValidationsController controller = CreateController();
        byte[] scannedEmptyPdf = BuildNativeTextPdf([]);

        IActionResult result = await controller.ValidateDocumentWithFile(
            new ValidationWithFileRequestDto
            {
                DocumentType = "factura_comercial",
                DocumentJson = null,
                File = CreateFormFile(scannedEmptyPdf, "factura_escaneada.pdf", "application/pdf")
            },
            CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result);
        var dto = Assert.IsType<ValidationResponseDto>(ok.Value);
        Assert.False(dto.IsValid);
        Assert.False(dto.Forensics!.AutoExtracted);
        Assert.Contains(dto.Warnings, w => w.Code == "PDF_NO_SELECTABLE_TEXT");
        Assert.Contains(dto.Errors, e => e.Code == "REQUIRED_FIELD");
    }

    /// <summary>
    /// Extensibilidad del puerto IOcrExtractionProvider: un proveedor externo conectado vía DI autocompleta imágenes escaneadas.
    /// </summary>
    [Fact]
    public async Task OcrPort_CustomProviderAutocompletesScannedImageWithoutChangingPipeline()
    {
        var ocrFields = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            ["numeroFactura"] = "FAC-202650",
            ["rucEmisor"] = "1556789-1-700123",
            ["nombreCliente"] = "Cliente Escaneado S.A.",
            ["fechaEmision"] = "2026-06-15",
            ["fechaVencimiento"] = "2026-07-15",
            ["subtotal"] = 100.00m,
            ["itbms"] = 7.00m,
            ["total"] = 107.00m,
            ["moneda"] = "USD"
        };

        ValidationsController controller = CreateController(ocrProvider: new StubOcrProvider(ocrFields));

        IActionResult result = await controller.ValidateDocumentWithFile(
            new ValidationWithFileRequestDto
            {
                DocumentType = "factura_comercial",
                DocumentJson = null,
                File = CreateFormFile(BuildSimpleImageJpeg(), "factura_foto.jpg", "image/jpeg")
            },
            CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result);
        var dto = Assert.IsType<ValidationResponseDto>(ok.Value);
        Assert.True(dto.IsValid);
        Assert.True(dto.Forensics!.AutoExtracted);
        Assert.Equal("MockCloudOcr", dto.Forensics.ExtractionSource);
        Assert.Equal("FAC-202650", dto.ExtractedDocument!["numeroFactura"]);
    }

    /// <summary>
    /// Puerto IDgiVerificationClient: cliente por defecto devuelve NotConfigured y un PAC que responde NotFound invalida el CUFE.
    /// </summary>
    [Fact]
    public async Task DgiPort_NullClientReturnsNotConfiguredAndCustomPacNotFoundBlocksInvoice()
    {
        var nullClient = new NullDgiVerificationClient();
        string cufe = BuildSyntheticSfepCufe("15567891700123", "45", "20260615", "202655");

        Assert.False(nullClient.IsConfigured);
        DgiVerificationResult nullResult = await nullClient.VerifyCufeAsync(cufe);
        Assert.Equal(DgiVerificationStatus.NotConfigured, nullResult.Status);

        ValidationsController controller = CreateController(dgiClient: new StubDgiClient(DgiVerificationStatus.NotFound));
        byte[] nativePdf = BuildNativeTextPdf([
            "No. Factura: FAC-202655",
            "RUC: 1556789-1-700123",
            "Cliente: Comercial Istmo S.A.",
            "Fecha de Emision: 2026-06-15",
            "Subtotal: $100.00",
            "ITBMS: $7.00",
            "Total: $107.00",
            "Moneda: USD",
            $"CUFE: {cufe}"
        ]);

        IActionResult result = await controller.ValidateDocumentWithFile(
            new ValidationWithFileRequestDto
            {
                DocumentType = "factura_comercial",
                DocumentJson = null,
                File = CreateFormFile(nativePdf, "factura_cufe_anulado.pdf", "application/pdf")
            },
            CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result);
        var dto = Assert.IsType<ValidationResponseDto>(ok.Value);
        Assert.False(dto.IsValid);
        Assert.Equal("High", dto.RiskLevel);
        Assert.Contains(dto.Errors, e => e.Code == "DGI_CUFE_NOT_FOUND");
    }

    /// <summary>
    /// Cortocircuito de seguridad: un PDF con acción /JavaScript nunca ejecuta auto-extracción de texto.
    /// </summary>
    [Fact]
    public async Task LocalPdfTextExtractor_SkipsAutoExtractionWhenPdfHasActiveContent()
    {
        ValidationsController controller = CreateController();
        byte[] maliciousPdf = BuildNativeTextPdf(
            [
                "No. Factura: FAC-202660",
                "RUC: 1556789-1-700123",
                "Cliente: Comercial Istmo S.A.",
                "Fecha de Emision: 2026-06-15",
                "Subtotal: $100.00",
                "ITBMS: $7.00",
                "Total: $107.00",
                "Moneda: USD"
            ],
            extraCatalogAction: "/OpenAction << /S /JavaScript /JS (app.alert(1)) >>");

        IActionResult result = await controller.ValidateDocumentWithFile(
            new ValidationWithFileRequestDto
            {
                DocumentType = "factura_comercial",
                DocumentJson = null,
                File = CreateFormFile(maliciousPdf, "factura_js.pdf", "application/pdf")
            },
            CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result);
        var dto = Assert.IsType<ValidationResponseDto>(ok.Value);
        Assert.False(dto.IsValid);
        Assert.Contains(dto.Errors, e => e.Code == "SUSPICIOUS_PDF_ACTIVE_CONTENT");
        Assert.False(dto.Forensics!.AutoExtracted);
        Assert.Null(dto.ExtractedDocument);
    }
}
