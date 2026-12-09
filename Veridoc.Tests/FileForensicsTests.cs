using System.Globalization;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Metadata.Profiles.Exif;
using SixLabors.ImageSharp.PixelFormats;
using Veridoc.API.Controllers;
using Veridoc.API.Data;
using Veridoc.API.DTOs;
using Veridoc.API.Forensics;
using Veridoc.API.Models;
using Veridoc.API.Services;
using Veridoc.API.Validators;
using Xunit;

namespace Veridoc.Tests;

/// <summary>
/// Suite de pruebas de Fase 2 (v2.0): Validación multipart en RAM (<c>POST /api/validations/with-file</c>),
/// Magic Bytes, límite de 10 MB, SHA-256, análisis de metadatos EXIF/PDF, pHash (distancia de Hamming) y RiskScore.
/// Cubre los casos #52 a #58 de la Matriz de Casos de Prueba.
/// </summary>
public class FileForensicsTests
{
    private const string ValidInvoiceJson = """
        {
          "numeroFactura": "FAC-202601",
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

    private const string ValidCedulaWrappedJson = """
        {
          "documentType": "cedula_identidad",
          "document": {
            "numeroCedula": "8-888-8888",
            "nombreCompleto": "Juan Carlos Pérez Gómez",
            "fechaNacimiento": "1995-05-15",
            "fechaExpedicion": "2022-06-01",
            "fechaExpiracion": "2032-06-01",
            "nacionalidad": "Panameña"
          }
        }
        """;

    private sealed class InMemoryFingerprintStore : IDocumentFingerprintStore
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

    private static (ValidationsController Controller, InMemoryFingerprintStore Store) CreateControllerWithInMemoryStore(
        IMalwareScannerService? malwareScanner = null,
        bool failClosedOnScannerError = false)
    {
        var store = new InMemoryFingerprintStore();
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Security:FingerprintHmacKey"] = "veridoc-phase2-unit-test-hmac-key",
                ["MalwareScanning:FailClosed"] = failClosedOnScannerError.ToString()
            })
            .Build();

        var fingerprintService = new FingerprintService(config);
        var forensicsService = new FileForensicsService(
            fingerprintService,
            NullLogger<FileForensicsService>.Instance,
            store,
            config,
            malwareScanner ?? new EicarDemoMalwareScannerService());

        var validationService = new ValidationService(
            [new CedulaIdentidadValidator(), new FacturaComercialValidator()],
            NullLogger<ValidationService>.Instance,
            dbContext: null,
            configuration: config,
            fingerprintService: fingerprintService,
            fingerprintStore: store,
            fileForensicsService: forensicsService);

        var controller = new ValidationsController(validationService)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { TraceIdentifier = "corr-phase2-test" }
            }
        };

        return (controller, store);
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

    private static byte[] BuildSyntheticPdf(string producer, string creator = "VeriDoc Test Suite")
    {
        var sb = new StringBuilder();
        var offsets = new List<int>();

        sb.Append("%PDF-1.4\n");

        offsets.Add(Encoding.ASCII.GetByteCount(sb.ToString()));
        sb.Append("1 0 obj\n<< /Type /Catalog /Pages 2 0 R >>\nendobj\n");

        offsets.Add(Encoding.ASCII.GetByteCount(sb.ToString()));
        sb.Append("2 0 obj\n<< /Type /Pages /Kids [3 0 R] /Count 1 >>\nendobj\n");

        offsets.Add(Encoding.ASCII.GetByteCount(sb.ToString()));
        sb.Append("3 0 obj\n<< /Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] >>\nendobj\n");

        offsets.Add(Encoding.ASCII.GetByteCount(sb.ToString()));
        sb.Append($"4 0 obj\n<< /Producer ({producer}) /Creator ({creator}) >>\nendobj\n");

        int xrefOffset = Encoding.ASCII.GetByteCount(sb.ToString());
        sb.Append("xref\n");
        sb.Append("0 5\n");
        sb.Append("0000000000 65535 f \n");
        foreach (int offset in offsets)
        {
            sb.Append(offset.ToString("D10", CultureInfo.InvariantCulture));
            sb.Append(" 00000 n \n");
        }

        sb.Append("trailer\n<< /Size 5 /Root 1 0 R /Info 4 0 R >>\n");
        sb.Append("startxref\n");
        sb.Append(xrefOffset.ToString(CultureInfo.InvariantCulture));
        sb.Append("\n%%EOF\n");

        return Encoding.ASCII.GetBytes(sb.ToString());
    }

    private static byte[] BuildPatternJpeg(int quality, string? exifSoftware = null)
    {
        using var image = new Image<Rgba32>(128, 128);
        for (int y = 0; y < image.Height; y++)
        {
            for (int x = 0; x < image.Width; x++)
            {
                byte r = (byte)((x * 2 + (y / 8) * 15) % 256);
                byte g = (byte)((y * 2 + (x / 16) * 20) % 256);
                byte b = (byte)(((x + y) / 2) % 256);
                image[x, y] = new Rgba32(r, g, b);
            }
        }

        if (!string.IsNullOrWhiteSpace(exifSoftware))
        {
            var exifProfile = new ExifProfile();
            exifProfile.SetValue(ExifTag.Software, exifSoftware);
            image.Metadata.ExifProfile = exifProfile;
        }

        using var ms = new MemoryStream();
        image.SaveAsJpeg(ms, new SixLabors.ImageSharp.Formats.Jpeg.JpegEncoder { Quality = quality });
        return ms.ToArray();
    }

    /// <summary>
    /// Caso 52: Verifica que un archivo .pdf falso con bytes ejecutables (MZ) sea rechazado con HTTP 415 UNSUPPORTED_FILE_SIGNATURE.
    /// </summary>
    [Fact]
    public async Task FileUpload_RejectsFakePdfWithInvalidMagicBytes()
    {
        var (controller, _) = CreateControllerWithInMemoryStore();
        byte[] fakeExecutableBytes = Encoding.ASCII.GetBytes("MZ\x90\x00This is not a real PDF file");
        IFormFile fakePdf = CreateFormFile(fakeExecutableBytes, "factura_falsa.pdf", "application/pdf");

        IActionResult result = await controller.ValidateDocumentWithFile(
            new ValidationWithFileRequestDto
            {
                DocumentType = "factura_comercial",
                DocumentJson = ValidInvoiceJson,
                File = fakePdf
            },
            CancellationToken.None);

        var statusResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status415UnsupportedMediaType, statusResult.StatusCode);
        var errorDto = Assert.IsType<ApiErrorResponseDto>(statusResult.Value);
        Assert.Equal("UNSUPPORTED_FILE_SIGNATURE", errorDto.ErrorCode);
    }

    /// <summary>
    /// Caso 53: Verifica que un archivo de 11 MB sea rechazado con HTTP 413 Payload Too Large controlado.
    /// </summary>
    [Fact]
    public async Task FileUpload_RejectsOversizedFileOver10Mb()
    {
        var (controller, _) = CreateControllerWithInMemoryStore();
        byte[] oversizedPdf = new byte[11 * 1024 * 1024];
        "%PDF-1.4"u8.CopyTo(oversizedPdf);
        IFormFile largeFile = CreateFormFile(oversizedPdf, "factura_gigante.pdf", "application/pdf");

        IActionResult result = await controller.ValidateDocumentWithFile(
            new ValidationWithFileRequestDto
            {
                DocumentType = "factura_comercial",
                DocumentJson = ValidInvoiceJson,
                File = largeFile
            },
            CancellationToken.None);

        var statusResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status413PayloadTooLarge, statusResult.StatusCode);
        var errorDto = Assert.IsType<ApiErrorResponseDto>(statusResult.Value);
        Assert.Equal("FILE_TOO_LARGE", errorDto.ErrorCode);
    }

    /// <summary>
    /// Caso 54: Verifica que subir exactamente el mismo archivo dos veces bloquee la segunda carga con DUPLICATE_EXACT_FILE (SHA-256).
    /// </summary>
    [Fact]
    public async Task FileForensics_DuplicateExactSha256Blocked()
    {
        var (controller, store) = CreateControllerWithInMemoryStore();
        byte[] pdfBytes = BuildSyntheticPdf("VeriDoc Generator 1.0");

        IActionResult firstResult = await controller.ValidateDocumentWithFile(
            new ValidationWithFileRequestDto
            {
                DocumentType = "factura_comercial",
                DocumentJson = ValidInvoiceJson,
                File = CreateFormFile(pdfBytes, "factura_1.pdf", "application/pdf")
            },
            CancellationToken.None);

        var firstOk = Assert.IsType<OkObjectResult>(firstResult);
        var firstDto = Assert.IsType<ValidationResponseDto>(firstOk.Value);
        Assert.True(firstDto.IsValid);
        Assert.Contains(store.Records, r => r.TipoHuella == "FILE_SHA256");

        string secondInvoiceJson = ValidInvoiceJson.Replace("FAC-202601", "FAC-202602");
        IActionResult secondResult = await controller.ValidateDocumentWithFile(
            new ValidationWithFileRequestDto
            {
                DocumentType = "factura_comercial",
                DocumentJson = secondInvoiceJson,
                File = CreateFormFile(pdfBytes, "factura_renombrada.pdf", "application/pdf")
            },
            CancellationToken.None);

        var secondOk = Assert.IsType<OkObjectResult>(secondResult);
        var secondDto = Assert.IsType<ValidationResponseDto>(secondOk.Value);
        Assert.False(secondDto.IsValid);
        Assert.Contains(secondDto.Errors, e => e.Code == "DUPLICATE_EXACT_FILE");
    }

    /// <summary>
    /// Caso 55: Verifica que una imagen JPEG con tag EXIF 'Adobe Photoshop' emita alerta forense High.
    /// </summary>
    [Fact]
    public async Task FileForensics_DetectsPhotoshopInExifMetadata()
    {
        var (controller, _) = CreateControllerWithInMemoryStore();
        byte[] photoshopJpeg = BuildPatternJpeg(quality: 92, exifSoftware: "Adobe Photoshop CC 2025 (Windows)");

        IActionResult result = await controller.ValidateDocumentWithFile(
            new ValidationWithFileRequestDto
            {
                DocumentType = "cedula_identidad",
                DocumentJson = ValidCedulaWrappedJson,
                File = CreateFormFile(photoshopJpeg, "cedula_frente.jpg", "image/jpeg")
            },
            CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result);
        var dto = Assert.IsType<ValidationResponseDto>(ok.Value);
        Assert.True(dto.IsValid);
        Assert.Equal("High", dto.RiskLevel);
        Assert.True(dto.RiskScore >= 50);
        Assert.NotNull(dto.Forensics);
        Assert.Contains("Photoshop", dto.Forensics.DetectedSoftware ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(dto.Warnings, w => w.Code == "FORENSIC_EDITING_SOFTWARE_DETECTED" && w.Severity == "High");
    }

    /// <summary>
    /// Caso 56: Verifica que un PDF válido con Producer 'iLovePDF' conserve isValid=true pero emita alerta Medium (sin falso positivo duro).
    /// </summary>
    [Fact]
    public async Task FileForensics_DetectsILovePdfAsMediumWarning()
    {
        var (controller, _) = CreateControllerWithInMemoryStore();
        byte[] ilovePdfBytes = BuildSyntheticPdf("iLovePDF");

        IActionResult result = await controller.ValidateDocumentWithFile(
            new ValidationWithFileRequestDto
            {
                DocumentType = "factura_comercial",
                DocumentJson = ValidInvoiceJson,
                File = CreateFormFile(ilovePdfBytes, "factura_comprimida.pdf", "application/pdf")
            },
            CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result);
        var dto = Assert.IsType<ValidationResponseDto>(ok.Value);
        Assert.True(dto.IsValid);
        Assert.Empty(dto.Errors);
        Assert.Equal("Medium", dto.RiskLevel);
        Assert.Equal(35, dto.RiskScore);
        Assert.NotNull(dto.Forensics);
        Assert.Equal("iLovePDF", dto.Forensics.DetectedSoftware);
        Assert.Contains(dto.Warnings, w => w.Code == "FORENSIC_EDITING_SOFTWARE_DETECTED" && w.Severity == "Medium");
    }

    /// <summary>
    /// Caso 57: Verifica que la misma imagen recomprimida (distinto SHA-256, distancia Hamming &lt;= 5) sea detectada como DUPLICATE_VISUAL_DOCUMENT.
    /// </summary>
    [Fact]
    public async Task FileForensics_DetectsVisualDuplicateViaPHash()
    {
        var (controller, store) = CreateControllerWithInMemoryStore();
        byte[] jpegHighQuality = BuildPatternJpeg(quality: 95);
        byte[] jpegRecompressed = BuildPatternJpeg(quality: 70);

        IActionResult firstResult = await controller.ValidateDocumentWithFile(
            new ValidationWithFileRequestDto
            {
                DocumentType = "cedula_identidad",
                DocumentJson = ValidCedulaWrappedJson,
                File = CreateFormFile(jpegHighQuality, "cedula_original.jpg", "image/jpeg")
            },
            CancellationToken.None);

        var firstOk = Assert.IsType<OkObjectResult>(firstResult);
        var firstDto = Assert.IsType<ValidationResponseDto>(firstOk.Value);
        Assert.True(firstDto.IsValid);
        Assert.Contains(store.Records, r => r.TipoHuella == "IMAGE_PHASH");

        string secondCedulaJson = ValidCedulaWrappedJson.Replace("8-888-8888", "8-999-9999");
        IActionResult secondResult = await controller.ValidateDocumentWithFile(
            new ValidationWithFileRequestDto
            {
                DocumentType = "cedula_identidad",
                DocumentJson = secondCedulaJson,
                File = CreateFormFile(jpegRecompressed, "cedula_recomprimida.jpg", "image/jpeg")
            },
            CancellationToken.None);

        var secondOk = Assert.IsType<OkObjectResult>(secondResult);
        var secondDto = Assert.IsType<ValidationResponseDto>(secondOk.Value);
        Assert.NotEqual(firstDto.Forensics!.FileSha256, secondDto.Forensics!.FileSha256);
        Assert.False(secondDto.IsValid);
        Assert.Contains(secondDto.Errors, e => e.Code == "DUPLICATE_VISUAL_DOCUMENT");
    }

    /// <summary>
    /// Caso 58: Verifica que un PDF limpio sin software sospechoso ni duplicados obtenga Low Risk (riskScore = 0) y no persista archivos en disco.
    /// </summary>
    [Fact]
    public async Task FileForensics_CleanOriginalPdfLowRisk()
    {
        var (controller, _) = CreateControllerWithInMemoryStore();
        byte[] cleanPdfBytes = BuildSyntheticPdf("DGI Facturacion Electronica PA", "Sistema Contable Istmo");

        IActionResult result = await controller.ValidateDocumentWithFile(
            new ValidationWithFileRequestDto
            {
                DocumentType = "factura_comercial",
                DocumentJson = ValidInvoiceJson,
                File = CreateFormFile(cleanPdfBytes, "factura_original.pdf", "application/pdf")
            },
            CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result);
        var dto = Assert.IsType<ValidationResponseDto>(ok.Value);
        Assert.True(dto.IsValid);
        Assert.Equal("Low", dto.RiskLevel);
        Assert.Equal(0, dto.RiskScore);
        Assert.Empty(dto.Warnings);
        Assert.NotNull(dto.Forensics);
        Assert.Equal("application/pdf", dto.Forensics.DetectedMimeType);
        Assert.Equal(64, dto.Forensics.FileSha256.Length);
        Assert.Equal("Clean", dto.Forensics.MalwareScanStatus);
    }

    private static byte[] BuildPdfWithCatalogActionAndOptionalText(string? catalogExtra, string? pageTextStream = null)
    {
        var sb = new StringBuilder();
        var offsets = new List<int>();

        sb.Append("%PDF-1.4\n");

        offsets.Add(Encoding.ASCII.GetByteCount(sb.ToString()));
        string catalogBody = string.IsNullOrWhiteSpace(catalogExtra)
            ? "<< /Type /Catalog /Pages 2 0 R >>"
            : $"<< /Type /Catalog /Pages 2 0 R {catalogExtra} >>";
        sb.Append($"1 0 obj\n{catalogBody}\nendobj\n");

        offsets.Add(Encoding.ASCII.GetByteCount(sb.ToString()));
        sb.Append("2 0 obj\n<< /Type /Pages /Kids [3 0 R] /Count 1 >>\nendobj\n");

        offsets.Add(Encoding.ASCII.GetByteCount(sb.ToString()));
        string pageContentsRef = string.IsNullOrWhiteSpace(pageTextStream)
            ? string.Empty
            : " /Resources << /Font << /F1 << /Type /Font /Subtype /Type1 /BaseFont /Helvetica >> >> >> /Contents 5 0 R";
        sb.Append($"3 0 obj\n<< /Type /Page /Parent 2 0 R /MediaBox [0 0 200 200]{pageContentsRef} >>\nendobj\n");

        offsets.Add(Encoding.ASCII.GetByteCount(sb.ToString()));
        sb.Append("4 0 obj\n<< /Producer (DGI Facturacion Electronica PA) /Creator (VeriDoc Test) >>\nendobj\n");

        if (!string.IsNullOrWhiteSpace(pageTextStream))
        {
            offsets.Add(Encoding.ASCII.GetByteCount(sb.ToString()));
            int streamLen = Encoding.ASCII.GetByteCount(pageTextStream);
            sb.Append($"5 0 obj\n<< /Length {streamLen} >>\nstream\n{pageTextStream}\nendstream\nendobj\n");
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

        sb.Append($"trailer\n<< /Size {objCount} /Root 1 0 R /Info 4 0 R >>\n");
        sb.Append("startxref\n");
        sb.Append(xrefOffset.ToString(CultureInfo.InvariantCulture));
        sb.Append("\n%%EOF\n");

        return Encoding.ASCII.GetBytes(sb.ToString());
    }

    private sealed class UnavailableScannerStub : IMalwareScannerService
    {
        public Task<MalwareScanResult> ScanAsync(ReadOnlyMemory<byte> fileBytes, CancellationToken cancellationToken = default) =>
            Task.FromResult(new MalwareScanResult(false, false, null, "ClamAV", IsSimulated: false));
    }

    /// <summary>
    /// Seguridad: Verifica que el modo demostración EICAR bloquee un PDF que contiene la firma estándar de prueba EICAR.
    /// </summary>
    [Fact]
    public async Task Security_EicarDemoScannerBlocksPdfWithEicarTestSignature()
    {
        var (controller, _) = CreateControllerWithInMemoryStore(new EicarDemoMalwareScannerService());
        byte[] pdfBytes = BuildSyntheticPdf("VeriDoc Generator");
        byte[] payloadWithEicar = [.. pdfBytes, .. Encoding.ASCII.GetBytes("\n% " + EicarDemoMalwareScannerService.EicarTestSignature)];

        IActionResult result = await controller.ValidateDocumentWithFile(
            new ValidationWithFileRequestDto
            {
                DocumentType = "factura_comercial",
                DocumentJson = ValidInvoiceJson,
                File = CreateFormFile(payloadWithEicar, "factura_eicar.pdf", "application/pdf")
            },
            CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result);
        var dto = Assert.IsType<ValidationResponseDto>(ok.Value);
        Assert.False(dto.IsValid);
        Assert.Equal("High", dto.RiskLevel);
        Assert.Equal(100, dto.RiskScore);
        Assert.NotNull(dto.Forensics);
        Assert.Equal("Malicious", dto.Forensics.MalwareScanStatus);
        Assert.Equal("EicarDemo (Simulated)", dto.Forensics.MalwareScanProvider);
        Assert.Contains(dto.Errors, e => e.Code == "MALWARE_DETECTED");
    }

    /// <summary>
    /// Seguridad: Verifica que un PDF con acciones /OpenAction y /JavaScript sea bloqueado con SUSPICIOUS_PDF_ACTIVE_CONTENT.
    /// </summary>
    [Fact]
    public async Task Security_PdfWithEmbeddedJavaScriptActionIsBlocked()
    {
        var (controller, _) = CreateControllerWithInMemoryStore();
        byte[] maliciousPdf = BuildPdfWithCatalogActionAndOptionalText(
            "/OpenAction << /S /JavaScript /JS (app.alert('demo')) >>");

        IActionResult result = await controller.ValidateDocumentWithFile(
            new ValidationWithFileRequestDto
            {
                DocumentType = "factura_comercial",
                DocumentJson = ValidInvoiceJson,
                File = CreateFormFile(maliciousPdf, "factura_js.pdf", "application/pdf")
            },
            CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result);
        var dto = Assert.IsType<ValidationResponseDto>(ok.Value);
        Assert.False(dto.IsValid);
        Assert.Equal("High", dto.RiskLevel);
        Assert.Equal(100, dto.RiskScore);
        Assert.Contains(dto.Errors, e => e.Code == "SUSPICIOUS_PDF_ACTIVE_CONTENT");
    }

    /// <summary>
    /// Seguridad: Verifica que un PDF pasivo cuyo texto visible menciona la palabra 'JavaScript' no genere falsos positivos.
    /// </summary>
    [Fact]
    public async Task Security_CleanPdfWithJavaScriptInBodyTextProducesNoFalsePositive()
    {
        var (controller, _) = CreateControllerWithInMemoryStore();
        byte[] benignPdf = BuildPdfWithCatalogActionAndOptionalText(
            null,
            "BT /F1 12 Tf (Libro de JavaScript Moderno) Tj ET");

        IActionResult result = await controller.ValidateDocumentWithFile(
            new ValidationWithFileRequestDto
            {
                DocumentType = "factura_comercial",
                DocumentJson = ValidInvoiceJson,
                File = CreateFormFile(benignPdf, "factura_libro.pdf", "application/pdf")
            },
            CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result);
        var dto = Assert.IsType<ValidationResponseDto>(ok.Value);
        Assert.True(dto.IsValid);
        Assert.Equal("Low", dto.RiskLevel);
        Assert.Equal(0, dto.RiskScore);
        Assert.Empty(dto.Errors);
    }

    /// <summary>
    /// Seguridad: Verifica que si el escáner real no está disponible y FailClosed=true, se rechace con HTTP 503 controlado.
    /// </summary>
    [Fact]
    public async Task Security_UnavailableScannerWithFailClosedReturns503()
    {
        var (controller, _) = CreateControllerWithInMemoryStore(
            new UnavailableScannerStub(),
            failClosedOnScannerError: true);
        byte[] cleanPdf = BuildSyntheticPdf("DGI Facturacion Electronica PA");

        IActionResult result = await controller.ValidateDocumentWithFile(
            new ValidationWithFileRequestDto
            {
                DocumentType = "factura_comercial",
                DocumentJson = ValidInvoiceJson,
                File = CreateFormFile(cleanPdf, "factura.pdf", "application/pdf")
            },
            CancellationToken.None);

        var statusResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, statusResult.StatusCode);
        var errorDto = Assert.IsType<ApiErrorResponseDto>(statusResult.Value);
        Assert.Equal("MALWARE_SCANNER_UNAVAILABLE", errorDto.ErrorCode);
    }
}
