using System.Text.Json.Serialization;
using LostSales.Api.Auth;
using LostSales.Infrastructure;
using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddLostSales(builder.Configuration);
builder.Services.AddControllers()
    .AddJsonOptions(o => o.JsonSerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull);
builder.Services.AddOpenApi();
builder.Services.AddProblemDetails();

var app = builder.Build();

app.UseExceptionHandler();
app.MapOpenApi();                                   // /openapi/v1.json
app.MapScalarApiReference(o => o.WithTitle("Lost Sales Recovery API"));   // /scalar
app.MapGet("/health", () => Results.Ok(new { status = "ok" }));

app.UseMiddleware<CallerIdentityMiddleware>();
app.MapControllers();

app.Run();
