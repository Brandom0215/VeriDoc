using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Veridoc.API.Controllers;
using Veridoc.API.DTOs;
using Veridoc.API.Feedback;
using Veridoc.API.Middlewares;
using Veridoc.API.Services;
using Veridoc.API.Validators;
using Xunit;

namespace Veridoc.Tests;

/// <summary>Pruebas del sistema centralizado de retroalimentación del backend.</summary>
public class FeedbackSystemTests
{
    /// <summary>Verifica que ApiErrorFactory complete categoría y acción sugerida desde el catálogo.</summary>
    [Fact]
    public void ApiErrorFactory_Create_ReturnsCategoryAndActionHintFromCatalog()
    {
        ApiErrorResponseDto dto = ApiErrorFactory.Create(FeedbackCodes.FileTooLarge, "corr-fb-01");

        Assert.Equal(FeedbackCodes.FileTooLarge, dto.ErrorCode);
        Assert.Equal("file", dto.Category);
        Assert.False(string.IsNullOrWhiteSpace(dto.Message));
        Assert.False(string.IsNullOrWhiteSpace(dto.ActionHint));
        Assert.Equal("corr-fb-01", dto.CorrelationId);
    }

    /// <summary>Verifica que un código desconocido devuelva un respaldo seguro y discreto.</summary>
    [Fact]
    public void FeedbackMessages_UnknownCode_ReturnsSafeFallbackEntry()
    {
        FeedbackEntry entry = FeedbackMessages.Get("UNEXPECTED_CODE_XYZ");

        Assert.Equal("system", entry.Category);
        Assert.False(string.IsNullOrWhiteSpace(entry.Message));
        Assert.False(string.IsNullOrWhiteSpace(entry.ActionHint));
    }

    /// <summary>Verifica que los mensajes de archivo usen etiquetas amigables y no nombres técnicos.</summary>
    [Theory]
    [InlineData("file", "adjunto")]
    [InlineData("backFile", "del reverso")]
    public void FeedbackMessages_FileMessages_UseFriendlySlotLabels(string fieldName, string expectedLabel)
    {
        string emptyMsg = FeedbackMessages.EmptyFileFor(fieldName);
        string tooLargeMsg = FeedbackMessages.FileTooLargeFor(fieldName);
        string badSigMsg = FeedbackMessages.UnsupportedSignatureFor(fieldName);

        Assert.Contains(expectedLabel, emptyMsg);
        Assert.Contains(expectedLabel, tooLargeMsg);
        Assert.Contains(expectedLabel, badSigMsg);
        Assert.DoesNotContain("backFile", emptyMsg);
    }

    /// <summary>Verifica que el historial sin base de datos responda HTTP 503 controlado.</summary>
    [Fact]
    public async Task GlobalExceptionMiddleware_HistoryWithoutDatabase_Returns503DatabaseUnavailable()
    {
        var service = new ValidationService(
            [new CedulaIdentidadValidator(), new FacturaComercialValidator()],
            NullLogger<ValidationService>.Instance,
            dbContext: null);

        var middleware = new GlobalExceptionMiddleware(
            async _ => await service.GetValidationHistoryAsync(20),
            NullLogger<GlobalExceptionMiddleware>.Instance);

        var context = new DefaultHttpContext();
        context.Request.Method = "GET";
        context.Request.Path = "/api/validations/history";
        context.Response.Body = new MemoryStream();

        await middleware.InvokeAsync(context);

        Assert.Equal(StatusCodes.Status503ServiceUnavailable, context.Response.StatusCode);

        context.Response.Body.Seek(0, SeekOrigin.Begin);
        using JsonDocument doc = await JsonDocument.ParseAsync(context.Response.Body);
        JsonElement root = doc.RootElement;

        Assert.Equal(FeedbackCodes.DatabaseUnavailable, root.GetProperty("errorCode").GetString());
        Assert.Equal("connection", root.GetProperty("category").GetString());
        Assert.False(string.IsNullOrWhiteSpace(root.GetProperty("actionHint").GetString()));
    }

    /// <summary>Verifica que un error 401 incluya categoría auth y sugerencia breve.</summary>
    [Fact]
    public async Task ApiKeyAuthMiddleware_MissingKey_ReturnsAuthCategoryAndActionHint()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Authentication:ApiKey"] = "dev-key" })
            .Build();

        var middleware = new ApiKeyAuthMiddleware(
            _ => Task.CompletedTask,
            config,
            NullLogger<ApiKeyAuthMiddleware>.Instance);

        var context = new DefaultHttpContext();
        context.Request.Path = "/api/validations";
        context.Response.Body = new MemoryStream();

        await middleware.InvokeAsync(context);

        Assert.Equal(StatusCodes.Status401Unauthorized, context.Response.StatusCode);

        context.Response.Body.Seek(0, SeekOrigin.Begin);
        using JsonDocument doc = await JsonDocument.ParseAsync(context.Response.Body);
        JsonElement root = doc.RootElement;

        Assert.Equal(FeedbackCodes.MissingApiKey, root.GetProperty("errorCode").GetString());
        Assert.Equal("auth", root.GetProperty("category").GetString());
        Assert.False(string.IsNullOrWhiteSpace(root.GetProperty("actionHint").GetString()));
    }

    /// <summary>Verifica que un archivo vacío (0 bytes) devuelva 400 EMPTY_FILE con categoría y sugerencia.</summary>
    [Fact]
    public async Task ValidateDocumentWithFile_EmptyFile_Returns400WithFriendlyFeedback()
    {
        ValidationsController controller = CreateController();
        IFormFile emptyFile = CreateFormFile([], "vacio.pdf", "application/pdf");

        IActionResult result = await controller.ValidateDocumentWithFile(
            new ValidationWithFileRequestDto { DocumentType = "factura_comercial", File = emptyFile },
            CancellationToken.None);

        var objResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status400BadRequest, objResult.StatusCode);

        var dto = Assert.IsType<ApiErrorResponseDto>(objResult.Value);
        Assert.Equal(FeedbackCodes.EmptyFile, dto.ErrorCode);
        Assert.Equal("file", dto.Category);
        Assert.False(string.IsNullOrWhiteSpace(dto.ActionHint));
    }

    /// <summary>Verifica que un archivo de texto renombrado a PDF devuelva 415 UNSUPPORTED_FILE_SIGNATURE.</summary>
    [Fact]
    public async Task ValidateDocumentWithFile_SpoofedPdf_Returns415WithFriendlyFeedback()
    {
        ValidationsController controller = CreateController();
        byte[] fakeBytes = Encoding.UTF8.GetBytes("Esto no es un PDF real");
        IFormFile spoofedFile = CreateFormFile(fakeBytes, "falso.pdf", "application/pdf");

        IActionResult result = await controller.ValidateDocumentWithFile(
            new ValidationWithFileRequestDto { DocumentType = "factura_comercial", File = spoofedFile },
            CancellationToken.None);

        var objResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status415UnsupportedMediaType, objResult.StatusCode);

        var dto = Assert.IsType<ApiErrorResponseDto>(objResult.Value);
        Assert.Equal(FeedbackCodes.UnsupportedFileSignature, dto.ErrorCode);
        Assert.Equal("file", dto.Category);
        Assert.False(string.IsNullOrWhiteSpace(dto.ActionHint));
    }

    /// <summary>Verifica que un PDF con cabecera válida pero dañado devuelva 400 CORRUPT_FILE.</summary>
    [Fact]
    public async Task ValidateDocumentWithFile_CorruptPdf_Returns400WithFriendlyFeedback()
    {
        ValidationsController controller = CreateController();
        byte[] corruptPdfBytes = Encoding.ASCII.GetBytes("%PDF-1.7\ncorrupt-body-without-xref");
        IFormFile corruptFile = CreateFormFile(corruptPdfBytes, "danado.pdf", "application/pdf");

        IActionResult result = await controller.ValidateDocumentWithFile(
            new ValidationWithFileRequestDto { DocumentType = "factura_comercial", File = corruptFile },
            CancellationToken.None);

        var objResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status400BadRequest, objResult.StatusCode);

        var dto = Assert.IsType<ApiErrorResponseDto>(objResult.Value);
        Assert.Equal(FeedbackCodes.CorruptFile, dto.ErrorCode);
        Assert.Equal("file", dto.Category);
        Assert.False(string.IsNullOrWhiteSpace(dto.ActionHint));
    }

    /// <summary>Verifica que un archivo superior a 10 MB devuelva 413 FILE_TOO_LARGE.</summary>
    [Fact]
    public async Task ValidateDocumentWithFile_OversizedFile_Returns413WithFriendlyFeedback()
    {
        ValidationsController controller = CreateController();
        byte[] oversizedBytes = new byte[(10 * 1024 * 1024) + 1];
        IFormFile bigFile = CreateFormFile(oversizedBytes, "grande.pdf", "application/pdf");

        IActionResult result = await controller.ValidateDocumentWithFile(
            new ValidationWithFileRequestDto { DocumentType = "factura_comercial", File = bigFile },
            CancellationToken.None);

        var objResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status413PayloadTooLarge, objResult.StatusCode);

        var dto = Assert.IsType<ApiErrorResponseDto>(objResult.Value);
        Assert.Equal(FeedbackCodes.FileTooLarge, dto.ErrorCode);
        Assert.Equal("file", dto.Category);
        Assert.False(string.IsNullOrWhiteSpace(dto.ActionHint));
    }

    /// <summary>Verifica que un JSON mal formado en documentJson devuelva 400 INVALID_JSON_FORMAT.</summary>
    [Fact]
    public async Task ValidateDocumentWithFile_MalformedDocumentJson_Returns400WithFriendlyFeedback()
    {
        ValidationsController controller = CreateController();
        byte[] fakeBytes = Encoding.UTF8.GetBytes("placeholder");
        IFormFile file = CreateFormFile(fakeBytes, "doc.pdf", "application/pdf");

        IActionResult result = await controller.ValidateDocumentWithFile(
            new ValidationWithFileRequestDto
            {
                DocumentType = "cedula_identidad",
                DocumentJson = "{ \"numeroCedula\": ",
                File = file
            },
            CancellationToken.None);

        var objResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status400BadRequest, objResult.StatusCode);

        var dto = Assert.IsType<ApiErrorResponseDto>(objResult.Value);
        Assert.Equal(FeedbackCodes.InvalidJsonFormat, dto.ErrorCode);
        Assert.Equal("data", dto.Category);
        Assert.False(string.IsNullOrWhiteSpace(dto.ActionHint));
    }

    private static ValidationsController CreateController()
    {
        var service = new ValidationService(
            [new CedulaIdentidadValidator(), new FacturaComercialValidator()],
            NullLogger<ValidationService>.Instance);

        return new ValidationsController(service)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { TraceIdentifier = "corr-fb-controller" }
            }
        };
    }

    private static IFormFile CreateFormFile(byte[] content, string fileName, string contentType)
    {
        var stream = new MemoryStream(content);
        return new FormFile(stream, 0, content.Length, "file", fileName)
        {
            Headers = new HeaderDictionary(),
            ContentType = contentType
        };
    }
}
