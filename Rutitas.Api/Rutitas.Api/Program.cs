
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.IdentityModel.Tokens;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Bson.Serialization.Serializers;
using MongoDB.Driver;
using Rutitas.Application.Interfaces;
using Rutitas.Domain.Entities;
using Rutitas.Infrastructure.Repositories;

// ========================================
// INICIALIZACION
// ========================================

var builder = WebApplication.CreateBuilder(args);

// Registro seguro del mapeo BSON.
// Evita registros duplicados cuando xUnit
// inicia varias instancias de la API.
BsonClassMap.TryRegisterClassMap<Rutitas.Domain.Entities.Route>(cm =>
{
    cm.AutoMap();

    cm.MapIdMember(x => x.Id)
        .SetSerializer(
            new StringSerializer(BsonType.ObjectId));
});

// ========================================
// 1. CONTROLADORES Y OPENAPI
// ========================================

builder.Services.AddSingleton<TimeProvider>(TimeProvider.System);
builder.Services.AddControllers();
builder.Services.AddSingleton<MongoPublicationQueries>();
builder.Services.AddSingleton<Rutitas.Api.Services.RecurringTripQueries>();
builder.Services.AddSingleton<Rutitas.Infrastructure.Repositories.MongoVehicleEligibilityAuthority>();
builder.Services.AddSingleton<Rutitas.Application.Interfaces.IVehicleEligibilityAuthority>(
    sp => sp.GetRequiredService<Rutitas.Infrastructure.Repositories.MongoVehicleEligibilityAuthority>());
builder.Services.AddSingleton<Rutitas.Application.Interfaces.IVehicleRegistry>(
    sp => sp.GetRequiredService<Rutitas.Infrastructure.Repositories.MongoVehicleEligibilityAuthority>());
builder.Services.AddSingleton<Rutitas.Api.Services.MongoRecurringTripWriteStore>();
builder.Services.AddSingleton<Rutitas.Api.Services.MongoRecurringMutationStore>();
builder.Services.AddSingleton<Rutitas.Api.Services.MongoIdempotencyCredentialStore>();
builder.Services.AddSingleton<Rutitas.Api.Services.MongoIdempotencyRecoveryStore>();
builder.Services.AddSingleton<Rutitas.Api.Services.IdempotencyRecoveryService>();
builder.Services.AddOpenApi();

// ========================================
// 2. CONFIGURACION JWT
// ========================================

// WebApplicationFactory incorpora configuracion
// adicional durante la construccion del host.
// Los valores se validan despues de Build().

string jwtIssuer = string.Empty;
string jwtAudience = string.Empty;
byte[] jwtKeyBytes = Array.Empty<byte>();

// ========================================
// 3. CONFIGURACION MONGODB
// ========================================

// Resolver la configuracion mediante DI permite
// usar MongoDB Atlas en desarrollo y configuracion
// aislada en pruebas automatizadas.

builder.Services.AddSingleton<IMongoClient>(sp =>
{
    var configuration =
        sp.GetRequiredService<IConfiguration>();

    var connectionString =
        configuration["MongoDb:ConnectionString"];

    if (string.IsNullOrWhiteSpace(connectionString))
    {
        throw new InvalidOperationException(
            "MongoDB connection string is missing.");
    }

    return new MongoClient(connectionString);
});

builder.Services.AddSingleton<IMongoDatabase>(sp =>
{
    var configuration =
        sp.GetRequiredService<IConfiguration>();

    var databaseName =
        configuration["MongoDb:DatabaseName"];

    if (string.IsNullOrWhiteSpace(databaseName))
    {
        throw new InvalidOperationException(
            "MongoDB database name is missing.");
    }

    var client =
        sp.GetRequiredService<IMongoClient>();

    return client.GetDatabase(databaseName);
});

// ========================================
// 4. REPOSITORIOS
// ========================================

builder.Services.AddScoped<
    IUserRepository,
    MongoUserRepository>();

// Eliminacion programada de cuentas.
builder.Services.AddScoped<
    IAccountDeletionRepository,
    MongoAccountDeletionRepository>();

builder.Services.AddScoped<
    ITokenRevocationRepository,
    MongoTokenRevocationRepository>();

builder.Services.AddScoped<
    IRouteRepository,
    MongoRouteRepository>();

// Autorizacion de escrituras recurrentes. Verifica cuenta activa y titularidad;
// elegibilidad de conductor/vehiculo sigue pendiente de decision de producto.
builder.Services.AddScoped<
    IPublicationAuthority,
    MongoPublicationAuthority>();

builder.Services.AddScoped<
    IPasswordHasher<User>,
    PasswordHasher<User>>();

// ========================================
// 5. AUTENTICACION JWT
// ========================================

builder.Services
    .AddAuthentication(
        JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.MapInboundClaims = false;

        options.TokenValidationParameters =
            new TokenValidationParameters
            {
                ValidateIssuer = true,
                ValidIssuer = jwtIssuer,

                ValidateAudience = true,
                ValidAudience = jwtAudience,

                ValidateIssuerSigningKey = true,
                IssuerSigningKey =
                    new SymmetricSecurityKey(jwtKeyBytes),

                ValidateLifetime = true,
                RequireExpirationTime = true,
                RequireSignedTokens = true,

                ValidAlgorithms =
                    [SecurityAlgorithms.HmacSha256],

                ClockSkew = TimeSpan.FromSeconds(30),

                NameClaimType = "sub",
                RoleClaimType = "role"
            };

        // Validar que el token no haya sido revocado.
        options.Events = new JwtBearerEvents
        {
            OnTokenValidated = async context =>
            {
                var jti = context.Principal?
                    .FindFirst("jti")?.Value;
                var subject = context.Principal?
                    .FindFirst("sub")?.Value;

                if (string.IsNullOrWhiteSpace(jti) ||
                    string.IsNullOrWhiteSpace(subject))
                {
                    context.Fail(
                        "Required token claims missing.");
                    return;
                }

                try
                {
                    var repository =
                        context.HttpContext.RequestServices
                            .GetRequiredService<
                                ITokenRevocationRepository>();
                    var users = context.HttpContext.RequestServices
                        .GetRequiredService<IUserRepository>();

                    var revoked =
                        await repository.IsRevokedAsync(
                            jti,
                            context.HttpContext.RequestAborted);

                    var user = await users.GetByIdAsync(
                        subject,
                        context.HttpContext.RequestAborted);

                    var versionClaim = context.Principal?
                        .FindFirst("sessionVersion")?.Value;

                    var versionValid =
                        long.TryParse(
                            versionClaim,
                            System.Globalization.NumberStyles.None,
                            System.Globalization.CultureInfo.InvariantCulture,
                            out var tokenVersion) &&
                        tokenVersion >= 1 &&
                        user is not null &&
                        tokenVersion == user.SessionVersion;

                    if (revoked ||
                        user is null ||
                        user.Status != "active" ||
                        !versionValid)
                    {
                        context.Fail(
                            "Token is no longer valid.");
                    }
                }
                catch (Exception ex)
                {
                    // Si falla la comprobacion, se deniega
                    // la autenticacion por seguridad.
                    var logger = context.HttpContext
                        .RequestServices
                        .GetRequiredService<ILoggerFactory>()
                        .CreateLogger("JwtRevocation");

                    logger.LogError(
                        "Revocation check failed: {ErrorType}",
                        ex.GetType().Name);

                    context.Fail(
                        "Unable to validate token status.");
                }
            }
        };
    });

builder.Services.AddAuthorization();

// ========================================
// 6. RATE LIMITING
// ========================================

builder.Services.AddScoped<
    Rutitas.Application.Interfaces.IRecoveryTokenRepository,
    Rutitas.Infrastructure.Repositories.MongoRecoveryTokenRepository>();
builder.Services.AddRateLimiter(options =>
{
    // Registro: 5 solicitudes por minuto.
    options.AddPolicy("register", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?
                .ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 5,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
                AutoReplenishment = true
            }));

    // Login: 5 solicitudes por minuto.
    options.AddPolicy("login", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?
                .ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 5,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
                AutoReplenishment = true
            }));

    // Consultas de rutas: 60 por minuto.
    options.AddPolicy("routes", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            // Academic USB host (adb reverse): every phone arrives as 127.0.0.1, so a per-IP
            // window would be shared by all devices. With RateLimiting:RoutesPerAccount the
            // same 60/min applies per authenticated account (anonymous calls stay per IP),
            // as the moderation policies already do. Default: per IP, unchanged.
            context.RequestServices.GetRequiredService<IConfiguration>()
                .GetValue<bool>("RateLimiting:RoutesPerAccount") &&
            context.User.Identity?.IsAuthenticated == true &&
            context.User.FindFirst("sub") is { } routesSubject
                ? "user:" + routesSubject.Value
                : context.Connection.RemoteIpAddress?
                    .ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 60,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
                AutoReplenishment = true
            }));

        // Recuperacion restringida: 5 intentos por minuto por IP.
    options.AddPolicy("deletion-recovery", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?
                .ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 5,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
                AutoReplenishment = true
            }));
        // Consultas y cancelaciones con credencial restringida.
    // Limite por IP para reducir el abuso de estos endpoints.
    options.AddPolicy("deletion-token", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?
                .ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 30,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
                AutoReplenishment = true
            }));
    // DELETE-001: limite por usuario autenticado.
    options.AddPolicy("account-deletion", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.User.Identity?.IsAuthenticated == true &&
            context.User.FindFirst("sub") is { } subject
                ? "user:" + subject.Value
                : "ip:" + (context.Connection.RemoteIpAddress?
                    .ToString() ?? "unknown"),
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 5,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
                AutoReplenishment = true
            }));

    // CONTENT-SAFETY-001: candidate synthetic text limit.
    options.AddPolicy("moderation-text", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.User.Identity?.IsAuthenticated == true &&
            context.User.FindFirst("sub") is { } subject
                ? "user:" + subject.Value
                : "ip:" + (context.Connection.RemoteIpAddress?
                    .ToString() ?? "unknown"),
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 10,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
                AutoReplenishment = true
            }));

    // CONTENT-SAFETY-001: candidate synthetic image limit.
    options.AddPolicy("moderation-image", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.User.Identity?.IsAuthenticated == true &&
            context.User.FindFirst("sub") is { } subject
                ? "user:" + subject.Value
                : "ip:" + (context.Connection.RemoteIpAddress?
                    .ToString() ?? "unknown"),
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 5,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
                AutoReplenishment = true
            }));

    // C08 recovery: 30 consultas por minuto por cuenta autenticada.
    options.AddPolicy("idempotency-recovery", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.User.Identity?.IsAuthenticated == true &&
            context.User.FindFirst("sub") is { } subject
                ? "user:" + subject.Value
                : "ip:" + (context.Connection.RemoteIpAddress?
                    .ToString() ?? "unknown"),
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 30,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
                AutoReplenishment = true
            }));

    options.RejectionStatusCode = 429;

    options.OnRejected = async (context, token) =>
    {
        var response = context.HttpContext.Response;

        response.StatusCode = 429;
        response.ContentType = "application/problem+json";
        response.Headers.RetryAfter = "60";

        await response.WriteAsJsonAsync(
            new ProblemDetails
            {
                Title = "Too many requests.",
                Status = 429,
                Extensions =
                {
                    ["traceId"] =
                        context.HttpContext.TraceIdentifier
                }
            },
            options: null,
            contentType: "application/problem+json",
            cancellationToken: token);
    };
});

// ========================================
// 7. CONSTRUIR APLICACION
// ========================================

Rutitas.Api.Services.AccountDeletionWorkerRegistration
    .AddAccountDeletionExecution(builder);

builder.Services.AddSingleton<
    Rutitas.Api.Services.AccountDeletionReadiness>();

builder.Services.AddSingleton<
    Rutitas.Api.Services.IAccountDeletionAdmission>(
        sp => sp.GetRequiredService<
            Rutitas.Api.Services.AccountDeletionReadiness>());

builder.Services.AddScoped<
    Rutitas.Api.Services.AccountDeletionAdmissionFilter>();

Rutitas.Api.Maps.MapsRegistration.Add(builder.Services, builder.Configuration);
Rutitas.Api.Services.ContentSafetyAzureRegistration.Add(builder.Services);
Rutitas.Api.Services.ProfilePhotoRuntime.Add(builder.Services);

builder.Services.AddSingleton<
    Rutitas.Api.Services.ContentSafetyRuntime>(sp =>
{
    var configuration =
        sp.GetRequiredService<IConfiguration>();

    var environment =
        sp.GetRequiredService<IHostEnvironment>();

    return Rutitas.Api.Services.ContentSafetyRuntime.Create(
        configuration.GetValue<bool>("ContentSafety:Enabled"),
        environment.EnvironmentName,
        configuration["ContentSafety:Provider"],
        sp.GetRequiredService<TimeProvider>(),
        enableText: configuration.GetValue<bool?>("ContentSafety:EnableText"),
        enableImage: configuration.GetValue<bool?>("ContentSafety:EnableImage"),
        azureProvider: () => Rutitas.Api.Services.ContentSafetyAzureRegistration.Create(sp, configuration));
});

builder.Services.AddSingleton<
    Rutitas.Api.Services.TextWriteModeration>();

// Academic PUSH (Testing + Push:Academic:Enabled only); absent in Release and Production.
Rutitas.Api.Services.AcademicPushRegistration.Add(builder.Services, builder.Configuration);

Rutitas.Api.Recommendations.LabRecommendations.Add(builder.Services);
Rutitas.Api.Services.SecurityHardening.AddServices(builder);
var app = builder.Build();
Rutitas.Api.Recommendations.LabRecommendations.Map(app);

// Fail closed before database initialization.
_ = app.Services.GetRequiredService<
    Rutitas.Api.Maps.MapsRuntime>();

// Validate isolation before the existing database startup.
_ = app.Services.GetRequiredService<
    Rutitas.Api.Services.ContentSafetyRuntime>();

// Per-account routes limiting is an academic USB-host option: refused outside Testing,
// so Release/Production always keep the per-IP window.
if (app.Configuration.GetValue<bool>("RateLimiting:RoutesPerAccount") &&
    !app.Environment.IsEnvironment("Testing"))
    throw new InvalidOperationException("RateLimiting:RoutesPerAccount is restricted to Testing.");

// Academic PUSH configuration is validated before serving (fails closed outside Testing).
_ = app.Services.GetRequiredService<
    Rutitas.Api.Services.AcademicPushHolder>();

// Mandatory text write moderation must be resolvable before serving.
_ = app.Services.GetRequiredService<
    Rutitas.Api.Services.TextWriteModeration>();

// ========================================
// 8. VALIDAR CONFIGURACION
// ========================================

// En este punto ya puede estar incorporada la
// configuracion de WebApplicationFactory.

var connectionString =
    app.Configuration["MongoDb:ConnectionString"];

var databaseName =
    app.Configuration["MongoDb:DatabaseName"];

if (string.IsNullOrWhiteSpace(connectionString))
{
    throw new InvalidOperationException(
        "MongoDB connection string is missing.");
}

if (string.IsNullOrWhiteSpace(databaseName))
{
    throw new InvalidOperationException(
        "MongoDB database name is missing.");
}

jwtIssuer =
    app.Configuration["Jwt:Issuer"] ?? string.Empty;

jwtAudience =
    app.Configuration["Jwt:Audience"] ?? string.Empty;

var jwtSigningKey =
    app.Configuration["Jwt:SigningKey"];

if (string.IsNullOrWhiteSpace(jwtIssuer) ||
    string.IsNullOrWhiteSpace(jwtAudience) ||
    string.IsNullOrWhiteSpace(jwtSigningKey))
{
    throw new InvalidOperationException(
        "JWT configuration is missing.");
}

try
{
    jwtKeyBytes =
        Convert.FromBase64String(jwtSigningKey);
}
catch (FormatException ex)
{
    throw new InvalidOperationException(
        "JWT signing key must be valid Base64.", ex);
}

if (jwtKeyBytes.Length < 32)
{
    throw new InvalidOperationException(
        "JWT signing key must contain at least 32 bytes.");
}

// ========================================
// 9. CREAR INDICES MONGODB
// ========================================

// Las pruebas actuales de WebApplicationFactory
// usan repositorios simulados y no necesitan
// crear indices en Atlas.
//
// En Development y Production se mantienen.

if (!app.Environment.IsEnvironment("Testing"))
{
    using var scope = app.Services.CreateScope();

    var database = scope.ServiceProvider
        .GetRequiredService<IMongoDatabase>();

    // Indice unico para correos.
    var users =
        database.GetCollection<User>("users");

    var emailIndex = new CreateIndexModel<User>(
        Builders<User>.IndexKeys
            .Ascending(x => x.Email),
        new CreateIndexOptions
        {
            Unique = true,
            Name = "ux_users_email"
        });

    await users.Indexes.CreateOneAsync(emailIndex);

    // Indice TTL para tokens revocados.
    var revokedTokens =
        database.GetCollection<RevokedToken>(
            "revoked_tokens");

    var ttlIndex = new CreateIndexModel<RevokedToken>(
        Builders<RevokedToken>.IndexKeys
            .Ascending(x => x.ExpiresAt),
        new CreateIndexOptions
        {
            Name = "ttl_revoked_tokens_expiration",
            ExpireAfter = TimeSpan.Zero
        });

    await revokedTokens.Indexes.CreateOneAsync(
        ttlIndex);
}

// ========================================
// 10. HERRAMIENTAS DE DESARROLLO
// ========================================

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();

    app.MapGet("/api/test/mongodb",
        async (
            IMongoDatabase database,
            ILogger<Program> logger,
            CancellationToken cancellationToken) =>
        {
            try
            {
                await database.RunCommandAsync<BsonDocument>(
                    new BsonDocument("ping", 1),
                    cancellationToken: cancellationToken);

                return Results.Ok(new
                {
                    connected = true,

                    database =
                        database.DatabaseNamespace.DatabaseName,

                    message =
                        "Rutitas connected to MongoDB Atlas"
                });
            }
            catch (Exception ex)
            {
                logger.LogError(
                    "MongoDB connection failed: {ErrorType}",
                    ex.GetType().Name);

                return Results.Problem(
                    title: "Database connection failed",
                    statusCode: 503);
            }
        })
        .ExcludeFromDescription()
        .RequireHost("localhost:*");
}

// ========================================
// 11. MIDDLEWARE
// ========================================

Rutitas.Api.Services.SecurityHardening.UseSecurityHeaders(app);
app.UseHttpsRedirection();
app.UseRouting();
Rutitas.Api.Maps.MapsRegistration.Use(app);
// Authorization can return 401 before the profile action executes.
app.Use(async (context, next) =>
{
    if (HttpMethods.IsGet(context.Request.Method) &&
        string.Equals(context.Request.Path.Value?.TrimEnd('/'), "/api/v1/users/me", StringComparison.OrdinalIgnoreCase))
    {
        context.Response.Headers.CacheControl = "no-store";
    }

    await next(context);
});
app.UseWhen(context => string.Equals(context.Request.Path.Value?.TrimEnd('/'),
    "/api/v1/users/me/photo", StringComparison.OrdinalIgnoreCase), photos =>
    photos.Use(async (context, next) =>
    {
        context.Response.OnStarting(() =>
        {
            context.Response.Headers.CacheControl = "no-store";
            return Task.CompletedTask;
        });
        await next(context);
    }));
app.UseAuthentication();
app.UseRateLimiter();
app.UseAuthorization();

app.UseMiddleware<
    Rutitas.Api.Services.ModerationBodyLimitMiddleware>();

// ========================================
// 12. ENDPOINTS
// ========================================

app.MapControllers();
Rutitas.Api.Services.SecurityHardening.MapHealth(app);
Rutitas.Api.Services.PushP1LabEndpoints.Map(app);

// ========================================
// 13. INICIAR BACKEND
// ========================================

app.Run();

// Permite crear el host desde
// WebApplicationFactory<Program>.
public partial class Program { }
