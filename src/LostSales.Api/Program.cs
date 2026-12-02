using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using LostSales.Api.Auth;
using LostSales.Infrastructure;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.OpenApi.Models;
using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddLostSales(builder.Configuration);
builder.Services.AddControllers()
    .AddJsonOptions(o => o.JsonSerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull);
builder.Services.AddProblemDetails();

// ---- Authentication: JWT bearer tokens issued by POST /api/auth/login
using var startupLog = LoggerFactory.Create(l => l.AddConsole());
var jwt = JwtOptions.FromEnvironment(startupLog.CreateLogger("Auth"));
builder.Services.AddSingleton(jwt);
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<TokenService>();
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(o =>
    {
        o.MapInboundClaims = false;
        o.TokenValidationParameters = jwt.ValidationParameters();
    });

// ---- Brute-force protection on sign-in: 5 attempts per minute per client IP
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy("login", http => RateLimitPartition.GetFixedWindowLimiter(
        http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 5, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
});

// ---- OpenAPI with the bearer scheme, so Scalar can send the token
builder.Services.AddOpenApi(o => o.AddDocumentTransformer((doc, _, _) =>
{
    var scheme = new OpenApiSecurityScheme
    {
        Type = SecuritySchemeType.Http, Scheme = "bearer", BearerFormat = "JWT",
        Description = "Token from POST /api/auth/login",
        Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "Bearer" },
    };
    doc.Components ??= new OpenApiComponents();
    doc.Components.SecuritySchemes["Bearer"] = scheme;
    doc.SecurityRequirements.Add(new OpenApiSecurityRequirement { [scheme] = [] });
    return Task.CompletedTask;
}));

var app = builder.Build();

app.UseExceptionHandler();
app.MapOpenApi();                                   // /openapi/v1.json
app.MapScalarApiReference(o => o.WithTitle("Lost Sales Recovery API"));   // /scalar
app.MapGet("/health", () => Results.Ok(new { status = "ok" }));

app.UseRateLimiter();
app.UseAuthentication();
app.UseMiddleware<CallerIdentityMiddleware>();
app.MapControllers();

app.Run();
