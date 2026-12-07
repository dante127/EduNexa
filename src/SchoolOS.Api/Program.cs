using System.Net;
using System.Text;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.IdentityModel.Tokens;
using SchoolOS.Api.ErrorHandling;
using SchoolOS.Application;
using SchoolOS.Infrastructure;
using SchoolOS.Infrastructure.Identity;
using Serilog;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSerilog(configuration => configuration
    .ReadFrom.Configuration(builder.Configuration)
    .Enrich.FromLogContext()
    .WriteTo.Console());

builder.Services.AddControllers();
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<SchoolOS.Application.Common.IAuditContext, SchoolOS.Api.ErrorHandling.HttpAuditContext>();
builder.Services.AddScoped<SchoolOS.Application.Common.IAuditEventWriter, SchoolOS.Infrastructure.Persistence.AuditEventWriter>();
builder.Services.AddScoped<SchoolOS.Application.Attendance.IAttendanceActor, SchoolOS.Api.ErrorHandling.HttpAttendanceActor>();
builder.Services.AddScoped<SchoolOS.Application.Academics.IAcademicsActor, SchoolOS.Api.ErrorHandling.HttpAcademicsActor>();
builder.Services.AddScoped<SchoolOS.Application.Finance.IFinanceActor, SchoolOS.Api.ErrorHandling.HttpFinanceActor>();
builder.Services.AddScoped<SchoolOS.Application.Portals.IPortalActor, SchoolOS.Api.ErrorHandling.HttpPortalActor>();
builder.Services.AddScoped<SchoolOS.Application.Portals.PortalScopeResolver>();

// Antiforgery protects the only cookie-authenticated endpoints (refresh, logout). The token
// is issued by GET /api/auth/csrf and echoed in the X-CSRF-TOKEN header
// (docs/security-plan.md §2).
builder.Services.AddAntiforgery(options =>
{
    options.HeaderName = "X-CSRF-TOKEN";
    options.Cookie.Name = "schoolos_csrf";
    options.Cookie.HttpOnly = false; // the frontend must read it to echo it back
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
});

// Multipart upload limits: maximum document size plus a 1 MB cushion (Storage:MaxFileSizeBytes).
var maxDocumentBytes = builder.Configuration.GetValue("Storage:MaxFileSizeBytes", 10L * 1024 * 1024);
builder.Services.Configure<FormOptions>(options =>
    options.MultipartBodyLengthLimit = maxDocumentBytes + (1024 * 1024));
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();

builder.Services.AddOpenApi();
builder.Services.AddHealthChecks();

// The API runs behind the Next.js container and Caddy in production, so the socket address
// is the proxy's. Without this, every client would share one rate-limit bucket (10 logins
// per minute for the whole school) and the audit trail would record the container IP
// instead of the user's. Enabled explicitly, because trusting X-Forwarded-* from an
// arbitrary caller lets anyone spoof their IP.
var forwardedHeadersEnabled = builder.Configuration.GetValue("ForwardedHeaders:Enabled", false);
if (forwardedHeadersEnabled)
{
    builder.Services.Configure<ForwardedHeadersOptions>(options =>
    {
        options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;

        // Container addresses are assigned by Docker and change on every recreate, so a
        // fixed proxy list is not practical. `TrustAnyProxy` is only set in the production
        // compose file, where the API publishes no host port and is reachable exclusively
        // from the proxy containers on the private network (docs/deployment.md §1).
        if (builder.Configuration.GetValue("ForwardedHeaders:TrustAnyProxy", false))
        {
            options.KnownIPNetworks.Clear();
            options.KnownProxies.Clear();
        }
        else
        {
            foreach (var proxy in builder.Configuration.GetSection("ForwardedHeaders:KnownProxies").Get<string[]>() ?? [])
            {
                if (IPAddress.TryParse(proxy, out var address))
                {
                    options.KnownProxies.Add(address);
                }
            }
        }
    });
}

// Rate limiting: named policy "auth", partitioned per client IP, limits configurable.
var authPermitLimit = builder.Configuration.GetValue("RateLimiting:Auth:PermitLimit", 10);
var authWindowSeconds = builder.Configuration.GetValue("RateLimiting:Auth:WindowSeconds", 60);

// Uploads are expensive (disk + sniffing) and user-triggered, so they get their own bucket
// partitioned by the authenticated user rather than the shared IP
// (docs/security-plan.md §5).
var uploadPermitLimit = builder.Configuration.GetValue("RateLimiting:Uploads:PermitLimit", 20);
var uploadWindowSeconds = builder.Configuration.GetValue("RateLimiting:Uploads:WindowSeconds", 60);

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("auth", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = authPermitLimit,
                Window = TimeSpan.FromSeconds(authWindowSeconds),
                QueueLimit = 0
            }));

    options.AddPolicy("uploads", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: httpContext.User.Identity?.Name
                ?? httpContext.Connection.RemoteIpAddress?.ToString()
                ?? "unknown",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = uploadPermitLimit,
                Window = TimeSpan.FromSeconds(uploadWindowSeconds),
                QueueLimit = 0
            }));
});

// Authentication: JWT bearer (HS256); access tokens are issued by the auth endpoints.
// A missing/weak signing key is a configuration error, not a reason to silently disable
// signature validation (docs/security-plan.md §6).
var jwtIssuer = builder.Configuration["Jwt:Issuer"] ?? "SchoolOS";
var jwtAudience = builder.Configuration["Jwt:Audience"] ?? "SchoolOS.Client";
var jwtSigningKey = builder.Configuration["Jwt:SigningKey"] ?? string.Empty;
const string KnownDevSigningKey = "dev-only-signing-key-change-me-0123456789abcdef";

if (jwtSigningKey.Length < 32)
{
    throw new InvalidOperationException(
        "Jwt:SigningKey must be configured with at least 32 characters. " +
        "Set Jwt__SigningKey (environment) or Jwt:SigningKey (user-secrets).");
}

if (builder.Environment.IsProduction() && jwtSigningKey == KnownDevSigningKey)
{
    throw new InvalidOperationException(
        "The development JWT signing key is not allowed in Production. Configure a unique Jwt:SigningKey.");
}

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidIssuer = jwtIssuer,
            ValidAudience = jwtAudience,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtSigningKey)),
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateIssuerSigningKey = true,
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromSeconds(30)
        };
    });

// One policy per permission code ("perm:<code>"); endpoints require the matching policy.
// The fallback policy denies any endpoint that forgets to declare its own policy
// (docs/security-plan.md §3): anonymous access must be explicit via [AllowAnonymous].
builder.Services.AddAuthorization(options =>
{
    options.FallbackPolicy = new AuthorizationPolicyBuilder()
        .RequireAuthenticatedUser()
        .Build();

    foreach (var permission in SchoolOsPermissions.All)
    {
        options.AddPolicy($"perm:{permission.Code}", policy =>
            policy.RequireAuthenticatedUser().RequireClaim("permission", permission.Code));
    }
});

// CORS: explicit origin allowlist from configuration (no wildcard, credentials only for
// the refresh cookie). Unset in local dev because the Next.js rewrite proxy makes the
// browser calls same-origin.
var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
if (allowedOrigins.Length > 0)
{
    builder.Services.AddCors(options => options.AddDefaultPolicy(policy => policy
        .WithOrigins(allowedOrigins)
        .AllowAnyHeader()
        .AllowAnyMethod()
        .AllowCredentials()));
}

builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddApplication();

var app = builder.Build();

// Must run before anything that reads the client IP or scheme: rate limiting, audit
// context, HTTPS redirection and HSTS all key off it.
if (forwardedHeadersEnabled)
{
    app.UseForwardedHeaders();
}

app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseSerilogRequestLogging();

if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
    app.UseHttpsRedirection();
}

// Security headers for API responses (docs/security-plan.md §5). The frontend serves its
// own CSP; the API only guarantees it is never sniffed or framed.
app.Use(async (context, next) =>
{
    var headers = context.Response.Headers;
    headers["X-Content-Type-Options"] = "nosniff";
    headers["X-Frame-Options"] = "DENY";
    headers["Referrer-Policy"] = "no-referrer";
    headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
    await next();
});

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi().AllowAnonymous();
}

app.UseRateLimiter();
app.UseMiddleware<AccessDeniedAuditMiddleware>();
app.UseAuthentication();
app.UseAuthorization();

if (allowedOrigins.Length > 0)
{
    app.UseCors();
}

app.MapControllers();
app.MapHealthChecks("/health/live").AllowAnonymous();
app.MapHealthChecks("/health/ready").AllowAnonymous();

// Dev-only bootstrap (no-op unless Seed:DevAdmin:Enabled; refuses in Production).
try
{
    using var scope = app.Services.CreateScope();
    var seeder = scope.ServiceProvider.GetRequiredService<DevAdminSeeder>();
    await seeder.SeedAsync();
}
catch (Exception ex)
{
    Log.Warning(ex, "Dev admin seeding failed; continuing without seeding.");
}

app.Run();

public partial class Program { }
