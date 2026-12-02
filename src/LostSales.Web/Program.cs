using System.Globalization;
using LostSales.Web.Components;
using LostSales.Web.Services;

// SVG coordinates and CSS values must use "." as decimal separator. Turkish display formatting
// is always explicit (Fmt.Tr), so the process default stays invariant regardless of the server's locale.
CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.InvariantCulture;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddRazorComponents().AddInteractiveServerComponents();

builder.Services.AddScoped<UserSession>();
builder.Services.AddHttpClient<ApiClient>(c =>
    c.BaseAddress = new Uri(builder.Configuration["Api:BaseUrl"] ?? "http://localhost:5080/"));

var app = builder.Build();

if (!app.Environment.IsDevelopment())
    app.UseExceptionHandler("/Error", createScopeForErrors: true);

app.UseAntiforgery();
app.MapStaticAssets();
app.MapRazorComponents<App>().AddInteractiveServerRenderMode();

// Plain HTTP download (outside the Blazor circuit): proxies the API's PDF under the user picked in the header
app.MapGet("/reports/weekly", async (string? user, UserSession session, ApiClient api, CancellationToken ct) =>
{
    if (user is not null && !System.Text.RegularExpressions.Regex.IsMatch(user, "^[a-z0-9._-]{1,50}$"))
        return Results.BadRequest();
    session.Switch(user ?? "hq.admin");
    var report = await api.WeeklyReport(ct);
    return report is { } r ? Results.File(r.Pdf, "application/pdf", r.FileName) : Results.NotFound();
});

app.Run();
