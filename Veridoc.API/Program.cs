using System.Reflection;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.OpenApi;
using Veridoc.API.Data;
using Veridoc.API.DTOs;
using Veridoc.API.Extraction;
using Veridoc.API.Feedback;
using Veridoc.API.Forensics;
using Veridoc.API.Middlewares;
using Veridoc.API.Services;
using Veridoc.API.Validators;

var builder = WebApplication.CreateBuilder(args);

// 1. Endurecimiento (Hardening) del servidor Kestrel: ocultar banner Server y limitar cuerpo máximo a ~20 MB para doble archivo
//    (cada archivo individual mantiene máximo 10 MB en FileForensicsService y POST /api/validations mantiene 64 KB).
builder.WebHost.ConfigureKestrel(kestrel =>
{
    kestrel.AddServerHeader = false;
    kestrel.Limits.MaxRequestBodySize = 21_102_592;
});

builder.Services.Configure<FormOptions>(options =>
{
    options.MultipartBodyLengthLimit = 21_102_592;
    options.ValueLengthLimit = 65_536;
});

builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
});

// 2. Configuración de controladores, límite de profundidad JSON (MaxDepth = 16) y respuesta 400 estandarizada
builder.Services
    .AddControllers()
    .AddJsonOptions(json =>
    {
        json.JsonSerializerOptions.MaxDepth = 16;
    })
    .ConfigureApiBehaviorOptions(options =>
    {
        options.InvalidModelStateResponseFactory = context =>
        {
            ApiErrorResponseDto errorResponse = ApiErrorFactory.Create(
                FeedbackCodes.InvalidRequestFormat,
                context.HttpContext.TraceIdentifier);

            return new BadRequestObjectResult(errorResponse);
        };
    });

// 3. Limitador de tasa de peticiones (Rate Limiting) por dirección IP para mitigar fuerza bruta y DoS
builder.Services.AddRateLimiter(rateLimiter =>
{
    rateLimiter.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

    rateLimiter.OnRejected = async (context, cancellationToken) =>
    {
        await ApiErrorFactory.WriteErrorAsync(
            context.HttpContext,
            StatusCodes.Status429TooManyRequests,
            FeedbackCodes.RateLimitExceeded,
            cancellationToken: cancellationToken);
    };

    rateLimiter.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(httpContext =>
    {
        string clientIp = httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        return RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: clientIp,
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 60,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
                AutoReplenishment = true
            });
    });

    // Política más estricta para subida y análisis de archivos en RAM (mitiga abuso de CPU/memoria)
    rateLimiter.AddPolicy("WithFileUpload", httpContext =>
    {
        string clientIp = httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        return RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: $"upload:{clientIp}",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 15,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
                AutoReplenishment = true
            });
    });
});

// 4. Configuración de Entity Framework Core con PostgreSQL (soporta URL directa de Supabase o formato Host=...)
string? rawPostgreSqlConnection = builder.Configuration.GetConnectionString("PostgreSqlConnection");
if (!string.IsNullOrWhiteSpace(rawPostgreSqlConnection))
{
    string normalizedConnection = PostgresConnectionStringHelper.Normalize(rawPostgreSqlConnection);
    builder.Services.AddDbContext<VeridocDbContext>(options =>
        options.UseNpgsql(normalizedConnection));
    builder.Services.AddScoped<IDocumentFingerprintStore, EfDocumentFingerprintStore>();
}

// 5. Registro de validadores de documentos, servicio de huellas, escáner de malware, motor forense y orquestador
builder.Services.AddSingleton<IFingerprintService, FingerprintService>();
if (builder.Configuration.GetValue("MalwareScanning:Enabled", true))
{
    string malwareProvider = builder.Configuration["MalwareScanning:Provider"] ?? "EicarDemo";
    if (string.Equals(malwareProvider, "ClamAv", StringComparison.OrdinalIgnoreCase))
    {
        builder.Services.AddScoped<IMalwareScannerService, ClamAvMalwareScannerService>();
    }
    else if (string.Equals(malwareProvider, "EicarDemo", StringComparison.OrdinalIgnoreCase))
    {
        builder.Services.AddSingleton<IMalwareScannerService, EicarDemoMalwareScannerService>();
    }
}
builder.Services.AddScoped<IFileForensicsService, FileForensicsService>();
builder.Services.AddSingleton<IDocumentRelevanceInspector, DocumentRelevanceInspector>();
builder.Services.AddSingleton<IQrAndMrzExtractorService, QrAndMrzExtractorService>();
builder.Services.AddSingleton<ICrossCheckService, CrossCheckService>();
builder.Services.AddSingleton<ILocalPdfTextExtractor, LocalPdfTextExtractor>();
if (builder.Configuration.GetValue("Ocr:Enabled", true))
{
    builder.Services.AddSingleton<IOcrExtractionProvider, TesseractOcrExtractionProvider>();
}
else
{
    builder.Services.AddSingleton<IOcrExtractionProvider, NullOcrExtractionProvider>();
}
builder.Services.AddSingleton<IDgiVerificationClient, NullDgiVerificationClient>();
builder.Services.AddSingleton<IDocumentValidator, CedulaIdentidadValidator>();
builder.Services.AddSingleton<IDocumentValidator, FacturaComercialValidator>();
builder.Services.AddScoped<IValidationService, ValidationService>();

// 6. Configuración segura de CORS por lista blanca (sin AllowAnyOrigin en Producción)
string[] configuredOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>()
    ?? ["http://localhost:5500", "http://127.0.0.1:5500", "http://localhost:5197"];

builder.Services.AddCors(options =>
{
    options.AddPolicy("DemoClientPolicy", policy =>
    {
        if (builder.Environment.IsDevelopment())
        {
            policy.SetIsOriginAllowed(origin =>
                string.Equals(origin, "null", StringComparison.OrdinalIgnoreCase) ||
                configuredOrigins.Contains(origin, StringComparer.OrdinalIgnoreCase) ||
                (Uri.TryCreate(origin, UriKind.Absolute, out Uri? uri) && uri.IsLoopback))
                  .AllowAnyMethod()
                  .WithHeaders("Content-Type", ApiKeyAuthMiddleware.ApiKeyHeaderName, "X-Correlation-Id")
                  .WithExposedHeaders("X-Correlation-Id");
        }
        else
        {
            policy.WithOrigins(configuredOrigins)
                  .AllowAnyMethod()
                  .WithHeaders("Content-Type", ApiKeyAuthMiddleware.ApiKeyHeaderName, "X-Correlation-Id")
                  .WithExposedHeaders("X-Correlation-Id");
        }
    });
});

// 7. Configuración de OpenAPI / Swagger incluyendo comentarios XML y esquema de seguridad X-Api-Key
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "Veridoc API",
        Version = "v1",
        Description = "Servicio RESTful para validación de documentos estructurados en JSON mediante reglas de negocio programadas."
    });

    options.AddSecurityDefinition("ApiKey", new OpenApiSecurityScheme
    {
        Description = "Ingrese su clave de acceso en la cabecera X-Api-Key (rol Validator para GET/POST o rol Admin para PATCH/DELETE).",
        Name = ApiKeyAuthMiddleware.ApiKeyHeaderName,
        In = ParameterLocation.Header,
        Type = SecuritySchemeType.ApiKey
    });

    options.AddSecurityRequirement(document => new OpenApiSecurityRequirement
    {
        [new OpenApiSecuritySchemeReference("ApiKey", document)] = new List<string>()
    });

    var xmlFilename = $"{Assembly.GetExecutingAssembly().GetName().Name}.xml";
    var xmlPath = Path.Combine(AppContext.BaseDirectory, xmlFilename);
    if (File.Exists(xmlPath))
    {
        options.IncludeXmlComments(xmlPath);
    }
});

var app = builder.Build();

// Validación fail-fast de secretos obligatorios fuera de Development
if (!app.Environment.IsDevelopment())
{
    string? prodApiKey = app.Configuration["Authentication:ApiKey"];
    string? prodAdminKey = app.Configuration["Authentication:AdminApiKey"];
    string? prodHmacKey = app.Configuration["Security:FingerprintHmacKey"];
    if (string.IsNullOrWhiteSpace(prodApiKey) || prodApiKey.Length < 16)
    {
        throw new InvalidOperationException("En producción debe configurarse 'Authentication:ApiKey' con al menos 16 caracteres.");
    }

    if (!string.IsNullOrWhiteSpace(prodAdminKey) &&
        (prodAdminKey.Length < 16 || string.Equals(prodAdminKey, prodApiKey, StringComparison.Ordinal)))
    {
        throw new InvalidOperationException("En producción 'Authentication:AdminApiKey' debe tener al menos 16 caracteres y ser distinta de 'Authentication:ApiKey'.");
    }

    if (string.IsNullOrWhiteSpace(prodHmacKey) || prodHmacKey.Length < 32)
    {
        throw new InvalidOperationException("En producción debe configurarse 'Security:FingerprintHmacKey' con al menos 32 caracteres.");
    }
}

// 8. Inicialización resiliente del esquema y catálogo de reglas en PostgreSQL / Supabase
await DbInitializer.TryInitializeAsync(app.Services);

// 9. Tubería (Pipeline) de procesamiento HTTP y Seguridad
app.UseForwardedHeaders();
app.UseMiddleware<GlobalExceptionMiddleware>();
app.UseMiddleware<SecurityHeadersMiddleware>();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}
else
{
    app.UseHttpsRedirection();
}

app.UseCors("DemoClientPolicy");

// Limitador de tasa antes de evaluar autenticación y controladores
app.UseRateLimiter();

// Autenticación por cabecera X-Api-Key para proteger los endpoints de la API
app.UseMiddleware<ApiKeyAuthMiddleware>();

app.UseAuthorization();

app.MapControllers();

app.Run();
