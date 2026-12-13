using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Veridoc.API.Feedback;

namespace Veridoc.API.Middlewares;

/// <summary>
/// Middleware encargado de autenticar solicitudes mediante <c>X-Api-Key</c> y aplicar autorización por roles
/// (<c>Validator</c> para consultas/validaciones y <c>Admin</c> para operaciones administrativas <c>PATCH</c>/<c>DELETE</c>).
/// </summary>
public class ApiKeyAuthMiddleware
{
    /// <summary>Nombre de la cabecera HTTP donde el cliente envía su clave de acceso.</summary>
    public const string ApiKeyHeaderName = "X-Api-Key";

    /// <summary>Rol estándar habilitado para validar documentos y consultar catálogo/historial.</summary>
    public const string ValidatorRole = "Validator";

    /// <summary>Rol administrativo habilitado para modificar catálogo de reglas y eliminar registros.</summary>
    public const string AdminRole = "Admin";

    private readonly RequestDelegate _next;
    private readonly IConfiguration _configuration;
    private readonly ILogger<ApiKeyAuthMiddleware> _logger;

    /// <summary>
    /// Inicializa una nueva instancia de <see cref="ApiKeyAuthMiddleware"/>.
    /// </summary>
    /// <param name="next">Siguiente delegado en el pipeline HTTP.</param>
    /// <param name="configuration">Configuración de la aplicación para obtener las claves esperadas.</param>
    /// <param name="logger">Servicio de registro de intentos de acceso no autorizados.</param>
    public ApiKeyAuthMiddleware(
        RequestDelegate next,
        IConfiguration configuration,
        ILogger<ApiKeyAuthMiddleware> logger)
    {
        _next = next;
        _configuration = configuration;
        _logger = logger;
    }

    /// <summary>
    /// Evalúa la autenticación por <c>X-Api-Key</c> y verifica que el rol asignado pueda ejecutar la operación solicitada.
    /// </summary>
    /// <param name="context">Contexto HTTP actual.</param>
    public async Task InvokeAsync(HttpContext context)
    {
        // Permitir preflight CORS (OPTIONS) y rutas públicas como /api/health o Swagger
        if (HttpMethods.IsOptions(context.Request.Method) || IsPublicEndpoint(context.Request.Path))
        {
            await _next(context);
            return;
        }

        string? validatorKey = _configuration["Authentication:ApiKey"];
        string? adminKey = _configuration["Authentication:AdminApiKey"];

        if (string.IsNullOrWhiteSpace(validatorKey) && string.IsNullOrWhiteSpace(adminKey))
        {
            _logger.LogWarning(
                "No existen claves configuradas en 'Authentication'. CorrelationId: {CorrelationId}",
                context.TraceIdentifier);

            await ApiErrorFactory.WriteErrorAsync(
                context,
                (int)HttpStatusCode.Unauthorized,
                FeedbackCodes.ServiceAuthNotConfigured);
            return;
        }

        if (!context.Request.Headers.TryGetValue(ApiKeyHeaderName, out var extractedApiKey) ||
            string.IsNullOrWhiteSpace(extractedApiKey))
        {
            await ApiErrorFactory.WriteErrorAsync(
                context,
                (int)HttpStatusCode.Unauthorized,
                FeedbackCodes.MissingApiKey);
            return;
        }

        string providedKey = extractedApiKey.ToString();
        bool hasSeparateAdminKey = !string.IsNullOrWhiteSpace(adminKey);
        bool matchesAdmin = hasSeparateAdminKey && FixedTimeEquals(adminKey!, providedKey);
        bool matchesValidator = !string.IsNullOrWhiteSpace(validatorKey) && FixedTimeEquals(validatorKey, providedKey);

        if (!matchesAdmin && !matchesValidator)
        {
            _logger.LogWarning(
                "Intento de acceso con API Key inválida a {Path}. CorrelationId: {CorrelationId}",
                context.Request.Path,
                context.TraceIdentifier);

            await ApiErrorFactory.WriteErrorAsync(
                context,
                (int)HttpStatusCode.Unauthorized,
                FeedbackCodes.InvalidApiKey);
            return;
        }

        string assignedRole = matchesAdmin || !hasSeparateAdminKey ? AdminRole : ValidatorRole;

        // Operaciones administrativas (PATCH/DELETE) requieren rol Admin cuando existe clave administrativa configurada
        if (hasSeparateAdminKey && IsAdminOnlyOperation(context.Request.Method) && assignedRole != AdminRole)
        {
            _logger.LogWarning(
                "Acceso denegado por rol insuficiente ({Role}) en {Method} {Path}. CorrelationId: {CorrelationId}",
                assignedRole,
                context.Request.Method,
                context.Request.Path,
                context.TraceIdentifier);

            await ApiErrorFactory.WriteErrorAsync(
                context,
                (int)HttpStatusCode.Forbidden,
                FeedbackCodes.InsufficientPermissions);
            return;
        }

        var claims = new[]
        {
            new Claim(ClaimTypes.Name, assignedRole == AdminRole ? "veridoc-admin" : "veridoc-client"),
            new Claim(ClaimTypes.Role, assignedRole)
        };
        context.User = new ClaimsPrincipal(new ClaimsIdentity(claims, "ApiKey"));

        await _next(context);
    }

    private static bool IsPublicEndpoint(PathString path) =>
        path.StartsWithSegments("/swagger", StringComparison.OrdinalIgnoreCase) ||
        path.StartsWithSegments("/api/health", StringComparison.OrdinalIgnoreCase);

    private static bool IsAdminOnlyOperation(string httpMethod) =>
        HttpMethods.IsPatch(httpMethod) || HttpMethods.IsDelete(httpMethod);

    // Comparación en tiempo constante para mitigar ataques de temporización (timing attacks)
    private static bool FixedTimeEquals(string expected, string provided)
    {
        byte[] expectedBytes = Encoding.UTF8.GetBytes(expected);
        byte[] providedBytes = Encoding.UTF8.GetBytes(provided);

        return CryptographicOperations.FixedTimeEquals(expectedBytes, providedBytes);
    }
}
