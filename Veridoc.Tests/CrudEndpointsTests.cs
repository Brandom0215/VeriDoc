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

#pragma warning disable CS1591
/// <summary>
/// Pruebas de los endpoints REST CRUD (consulta por ID, actualización parcial de reglas, eliminación)
/// y de la autorización por roles (Validator vs Admin) en <see cref="ApiKeyAuthMiddleware"/>.
/// </summary>
public class CrudEndpointsTests
{
    private static ValidationsController CreateControllerWithoutDb()
    {
        var service = new ValidationService(
            [new CedulaIdentidadValidator(), new FacturaComercialValidator()],
            NullLogger<ValidationService>.Instance,
            dbContext: null);

        return new ValidationsController(service)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { TraceIdentifier = "corr-crud-test" }
            }
        };
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public async Task GetValidationById_NonPositiveId_Returns400BadRequest(int invalidId)
    {
        ValidationsController controller = CreateControllerWithoutDb();

        ActionResult<ValidationDetailDto> actionResult = await controller.GetValidationById(invalidId);

        BadRequestObjectResult badRequest = Assert.IsType<BadRequestObjectResult>(actionResult.Result);
        ApiErrorResponseDto payload = Assert.IsType<ApiErrorResponseDto>(badRequest.Value);
        Assert.Equal(FeedbackCodes.InvalidRequestFormat, payload.ErrorCode);
        Assert.Equal("corr-crud-test", payload.CorrelationId);
    }

    [Fact]
    public async Task GetValidationById_WithoutDatabase_ThrowsDatabaseUnavailable()
    {
        ValidationsController controller = CreateControllerWithoutDb();

        await Assert.ThrowsAsync<DatabaseUnavailableException>(() => controller.GetValidationById(1));
    }

    [Fact]
    public async Task UpdateRuleMetadata_EmptyPayload_Returns400BadRequest()
    {
        ValidationsController controller = CreateControllerWithoutDb();

        ActionResult<RuleCatalogItemDto> actionResult = await controller.UpdateRuleMetadata(
            "cedula_identidad",
            "DOCUMENT_EXPIRED",
            new UpdateRuleRequestDto { Active = null, Description = "   " });

        BadRequestObjectResult badRequest = Assert.IsType<BadRequestObjectResult>(actionResult.Result);
        ApiErrorResponseDto payload = Assert.IsType<ApiErrorResponseDto>(badRequest.Value);
        Assert.Equal(FeedbackCodes.InvalidRequestFormat, payload.ErrorCode);
    }

    [Fact]
    public async Task UpdateRuleMetadata_OversizedDescription_Returns400BadRequest()
    {
        ValidationsController controller = CreateControllerWithoutDb();

        ActionResult<RuleCatalogItemDto> actionResult = await controller.UpdateRuleMetadata(
            "cedula_identidad",
            "DOCUMENT_EXPIRED",
            new UpdateRuleRequestDto { Description = new string('A', 501) });

        BadRequestObjectResult badRequest = Assert.IsType<BadRequestObjectResult>(actionResult.Result);
        ApiErrorResponseDto payload = Assert.IsType<ApiErrorResponseDto>(badRequest.Value);
        Assert.Equal(FeedbackCodes.InvalidRequestFormat, payload.ErrorCode);
    }

    [Fact]
    public async Task UpdateRuleMetadata_WithoutDatabase_ThrowsDatabaseUnavailable()
    {
        ValidationsController controller = CreateControllerWithoutDb();

        await Assert.ThrowsAsync<DatabaseUnavailableException>(() =>
            controller.UpdateRuleMetadata(
                "cedula_identidad",
                "DOCUMENT_EXPIRED",
                new UpdateRuleRequestDto { Active = false }));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task DeleteValidation_NonPositiveId_Returns400BadRequest(int invalidId)
    {
        ValidationsController controller = CreateControllerWithoutDb();

        IActionResult actionResult = await controller.DeleteValidation(invalidId);

        BadRequestObjectResult badRequest = Assert.IsType<BadRequestObjectResult>(actionResult);
        ApiErrorResponseDto payload = Assert.IsType<ApiErrorResponseDto>(badRequest.Value);
        Assert.Equal(FeedbackCodes.InvalidRequestFormat, payload.ErrorCode);
    }

    [Fact]
    public async Task DeleteValidation_WithoutDatabase_ThrowsDatabaseUnavailable()
    {
        ValidationsController controller = CreateControllerWithoutDb();

        await Assert.ThrowsAsync<DatabaseUnavailableException>(() => controller.DeleteValidation(1));
    }

    [Fact]
    public async Task GetSupportedDocumentTypesAsync_WithoutDatabase_ReturnsInMemoryCatalog()
    {
        ValidationsController controller = CreateControllerWithoutDb();

        ActionResult<IReadOnlyList<DocumentTypeMetadataDto>> result = await controller.GetSupportedDocumentTypes();

        OkObjectResult ok = Assert.IsType<OkObjectResult>(result.Result);
        IReadOnlyList<DocumentTypeMetadataDto> catalog = Assert.IsAssignableFrom<IReadOnlyList<DocumentTypeMetadataDto>>(ok.Value);
        Assert.Equal(2, catalog.Count);
        Assert.All(catalog, item => Assert.All(item.Rules, r => Assert.True(r.Active)));
    }

    [Theory]
    [InlineData("DELETE", "validator-key", StatusCodes.Status403Forbidden)]
    [InlineData("PATCH", "validator-key", StatusCodes.Status403Forbidden)]
    [InlineData("POST", "validator-key", StatusCodes.Status200OK)]
    [InlineData("DELETE", "admin-key", StatusCodes.Status200OK)]
    [InlineData("PATCH", "admin-key", StatusCodes.Status200OK)]
    public async Task ApiKeyAuthMiddleware_RoleAuthorization_EnforcesAdminForPatchAndDelete(
        string method,
        string providedKey,
        int expectedStatusCode)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Authentication:ApiKey"] = "validator-key",
                ["Authentication:AdminApiKey"] = "admin-key"
            })
            .Build();

        var middleware = new ApiKeyAuthMiddleware(
            ctx =>
            {
                ctx.Response.StatusCode = StatusCodes.Status200OK;
                return Task.CompletedTask;
            },
            config,
            NullLogger<ApiKeyAuthMiddleware>.Instance);

        var context = new DefaultHttpContext();
        context.Request.Method = method;
        context.Request.Path = "/api/validations/1";
        context.Request.Headers[ApiKeyAuthMiddleware.ApiKeyHeaderName] = providedKey;
        context.Response.Body = new MemoryStream();

        await middleware.InvokeAsync(context);

        Assert.Equal(expectedStatusCode, context.Response.StatusCode);
    }
}
