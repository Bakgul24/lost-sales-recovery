using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using LostSales.Core.Detection;
using LostSales.Core.ReadModels;
using Microsoft.AspNetCore.Components.Authorization;

namespace LostSales.Web.Services;

public sealed record TriageResultDto(int Processed, int ByLlm, Dictionary<string, int> ByCategory);
public sealed record LoginUserDto(string UserName, string FullName, string Role);
public sealed record LoginResultDto(string AccessToken, DateTime ExpiresAt, LoginUserDto User);

/// <summary>The API rejected the token (expired, or the API's signing key changed). The user has to sign in again.</summary>
public sealed class ApiUnauthorizedException() : Exception("API token rejected");

/// <summary>Claim names the dashboard stores in its sign-in cookie.</summary>
public static class WebClaims
{
    public const string AccessToken = "access_token";
    public const string FullName = "full_name";
}

/// <summary>
/// Finds the signed-in user's API token. Inside a Blazor circuit it comes from the authentication state;
/// in plain HTTP endpoints (sign-in, PDF download) from the current request.
/// </summary>
public sealed class TokenSource(AuthenticationStateProvider authState, IHttpContextAccessor http)
{
    public async Task<string?> GetAsync()
    {
        ClaimsPrincipal? user;
        try { user = (await authState.GetAuthenticationStateAsync()).User; }
        catch (InvalidOperationException) { user = http.HttpContext?.User; }   // outside a component render
        return user?.FindFirst(WebClaims.AccessToken)?.Value;
    }
}

/// <summary>Typed client for the Lost Sales Recovery API. The dashboard never talks to the database directly.</summary>
public sealed class ApiClient(HttpClient http, TokenSource tokens)
{
    private async Task<HttpResponseMessage> Send(HttpMethod method, string url, object? body, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(method, url);
        if (body is not null) req.Content = JsonContent.Create(body);
        if (await tokens.GetAsync() is { } token) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var res = await http.SendAsync(req, ct);
        if (res.StatusCode == HttpStatusCode.Unauthorized)
        {
            res.Dispose();
            throw new ApiUnauthorizedException();
        }
        return res;
    }

    private async Task<T> Get<T>(string url, CancellationToken ct)
    {
        using var res = await Send(HttpMethod.Get, url, null, ct);
        res.EnsureSuccessStatusCode();
        return (await res.Content.ReadFromJsonAsync<T>(ct))!;
    }

    /// <summary>Sign-in. Returns the token, or the HTTP status on failure (401 wrong credentials, 429 too many attempts).</summary>
    public async Task<(LoginResultDto? Result, HttpStatusCode Status)> Login(string userName, string password, CancellationToken ct = default)
    {
        using var res = await http.PostAsJsonAsync("api/auth/login", new { userName, password }, ct);
        return res.IsSuccessStatusCode
            ? (await res.Content.ReadFromJsonAsync<LoginResultDto>(ct), res.StatusCode)
            : (null, res.StatusCode);
    }

    public Task<DashboardSummary> Summary(CancellationToken ct = default) => Get<DashboardSummary>("api/dashboard/summary", ct);
    public Task<List<StoreLostSales>> Stores(CancellationToken ct = default) => Get<List<StoreLostSales>>("api/dashboard/stores", ct);
    public Task<List<SizeCurvePoint>> SizeCurve(CancellationToken ct = default) => Get<List<SizeCurvePoint>>("api/dashboard/size-curve", ct);
    public Task<List<ProductLostSales>> Products(int top, CancellationToken ct = default) => Get<List<ProductLostSales>>($"api/dashboard/products?top={top}", ct);
    public Task<List<DailyLostSales>> Trend(CancellationToken ct = default) => Get<List<DailyLostSales>>("api/dashboard/trend", ct);
    public Task<List<RecommendationView>> Recommendations(string? status, int top, CancellationToken ct = default) =>
        Get<List<RecommendationView>>($"api/recommendations?top={top}{(status is null ? "&status=" : $"&status={status}")}", ct);
    public Task<List<ComplaintSummary>> Complaints(CancellationToken ct = default) => Get<List<ComplaintSummary>>("api/complaints/summary", ct);
    public Task<List<DemandGap>> DemandGaps(int top, CancellationToken ct = default) => Get<List<DemandGap>>($"api/insights/demand-gaps?top={top}", ct);
    public Task<List<AiUsageByFeature>> AiUsage(int days, CancellationToken ct = default) => Get<List<AiUsageByFeature>>($"api/ai/usage?days={days}", ct);
    public Task<List<DetectionRunView>> Runs(CancellationToken ct = default) => Get<List<DetectionRunView>>("api/detection/runs?top=10", ct);

    /// <returns>null on success, otherwise a user-facing error message.</returns>
    public async Task<string?> Decide(int id, bool approve, CancellationToken ct = default)
    {
        using var res = await Send(HttpMethod.Post, $"api/recommendations/{id}/{(approve ? "approve" : "reject")}", new { }, ct);
        return res.IsSuccessStatusCode ? null : res.StatusCode switch
        {
            HttpStatusCode.Conflict => "Bu öneri zaten karara bağlanmış.",
            HttpStatusCode.NotFound => "Bu öneri üzerinde yetkiniz yok.",
            _ => $"İşlem başarısız ({(int)res.StatusCode}).",
        };
    }

    public async Task<(DetectionResult? Result, string? Error)> RunDetection(CancellationToken ct = default)
    {
        using var res = await Send(HttpMethod.Post, "api/detection/run", new { }, ct);
        return res.IsSuccessStatusCode
            ? (await res.Content.ReadFromJsonAsync<DetectionResult>(ct), null)
            : (null, res.StatusCode == HttpStatusCode.Forbidden ? "Sadece genel merkez kullanıcıları çalıştırabilir." : $"Hata ({(int)res.StatusCode})");
    }

    /// <summary>Weekly executive report PDF for the signed-in user's scope. Returns null when no detection run exists.</summary>
    public async Task<(byte[] Pdf, string FileName)?> WeeklyReport(CancellationToken ct = default)
    {
        using var res = await Send(HttpMethod.Get, "api/reports/weekly", null, ct);
        if (!res.IsSuccessStatusCode) return null;
        var name = res.Content.Headers.ContentDisposition?.FileNameStar ?? res.Content.Headers.ContentDisposition?.FileName ?? "haftalik-rapor.pdf";
        return (await res.Content.ReadAsByteArrayAsync(ct), name.Trim('"'));
    }

    public async Task<(TriageResultDto? Result, string? Error)> ClassifyComplaints(CancellationToken ct = default)
    {
        using var res = await Send(HttpMethod.Post, "api/complaints/classify?limit=500", new { }, ct);
        return res.IsSuccessStatusCode
            ? (await res.Content.ReadFromJsonAsync<TriageResultDto>(ct), null)
            : (null, res.StatusCode == HttpStatusCode.Forbidden ? "Sadece genel merkez kullanıcıları çalıştırabilir." : $"Hata ({(int)res.StatusCode})");
    }
}
