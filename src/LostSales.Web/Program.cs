using System.Globalization;
using System.Net;
using System.Security.Claims;
using LostSales.Web.Components;
using LostSales.Web.Services;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;

// SVG coordinates and CSS values must use "." as decimal separator. Turkish display formatting
// is always explicit (Fmt.Tr), so the process default stays invariant regardless of the server's locale.
CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.InvariantCulture;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddRazorComponents().AddInteractiveServerComponents();

// Sign-in: the API issues a JWT; the dashboard keeps it server-side inside an encrypted, HttpOnly cookie,
// so the token never reaches browser JavaScript.
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(o =>
    {
        o.LoginPath = "/login";
        o.Cookie.Name = "lsr.auth";
        o.Cookie.HttpOnly = true;
        o.Cookie.SameSite = SameSiteMode.Lax;
        o.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;   // local demo runs on http
        o.SlidingExpiration = false;                                // never outlive the API token
    });
builder.Services.AddAuthorization();
builder.Services.AddCascadingAuthenticationState();
builder.Services.AddHttpContextAccessor();

builder.Services.AddScoped<TokenSource>();
builder.Services.AddHttpClient<ApiClient>(c =>
    c.BaseAddress = new Uri(builder.Configuration["Api:BaseUrl"] ?? "http://localhost:5080/"));

var app = builder.Build();

if (!app.Environment.IsDevelopment())
    app.UseExceptionHandler("/Error", createScopeForErrors: true);

app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();
app.MapStaticAssets();
app.MapRazorComponents<App>().AddInteractiveServerRenderMode();

// ---- Account endpoints (plain HTTP form posts, outside the Blazor circuit; antiforgery-protected)

app.MapPost("/account/login", async ([FromForm] string userName, [FromForm] string password, [FromForm] string? returnUrl,
                                     ApiClient api, HttpContext http, CancellationToken ct) =>
{
    var (result, status) = await api.Login(userName, password, ct);
    if (result is null)
        return Results.Redirect($"/login?error={(status == HttpStatusCode.TooManyRequests ? "rate" : "1")}");

    var identity = new ClaimsIdentity(
    [
        new Claim(ClaimTypes.Name, result.User.UserName),
        new Claim(ClaimTypes.Role, result.User.Role),
        new Claim(WebClaims.FullName, result.User.FullName),
        new Claim(WebClaims.AccessToken, result.AccessToken),
    ], CookieAuthenticationDefaults.AuthenticationScheme);

    await http.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(identity),
        new AuthenticationProperties { ExpiresUtc = result.ExpiresAt, IsPersistent = false });

    return Results.LocalRedirect(IsSafeLocal(returnUrl) ? returnUrl! : "/");
});

app.MapPost("/account/logout", async (HttpContext http) =>
{
    await http.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
    return Results.Redirect("/login");
}).WithMetadata(new RequireAntiforgeryTokenAttribute());

// The API rejected the token (expired, or API restarted with a new key): clear the cookie and ask to sign in again
app.MapGet("/account/expired", async (HttpContext http) =>
{
    await http.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
    return Results.Redirect("/login?expired=1");
});

// PDF download for the signed-in user's scope
app.MapGet("/reports/weekly", async (ApiClient api, CancellationToken ct) =>
{
    try
    {
        var report = await api.WeeklyReport(ct);
        return report is { } r ? Results.File(r.Pdf, "application/pdf", r.FileName) : Results.NotFound();
    }
    catch (ApiUnauthorizedException)
    {
        return Results.Redirect("/account/expired");
    }
}).RequireAuthorization();

app.Run();

// Only same-site relative paths, never "//host" or "/\host" (open-redirect protection)
static bool IsSafeLocal(string? url) =>
    !string.IsNullOrEmpty(url) && url[0] == '/' && (url.Length == 1 || (url[1] != '/' && url[1] != '\\'));
