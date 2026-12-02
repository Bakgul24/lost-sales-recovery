using System.Net.Http.Json;
using LostSales.Core.Detection;
using LostSales.Core.ReadModels;

namespace LostSales.Web.Services;

/// <summary>Selected demo user for this browser session (Blazor circuit). Drives the X-User header.</summary>
public sealed class UserSession
{
    public string UserName { get; private set; } = "hq.admin";
    public event Action? Changed;

    public void Switch(string userName)
    {
        if (userName == UserName) return;
        UserName = userName;
        Changed?.Invoke();
    }
}

public sealed record AppUserDto(int UserId, string UserName, string FullName, string Role);
public sealed record TriageResultDto(int Processed, int ByLlm, Dictionary<string, int> ByCategory);

/// <summary>Typed client for the Lost Sales Recovery API. The dashboard never talks to the database directly.</summary>
public sealed class ApiClient(HttpClient http, UserSession session)
{
    private async Task<T> Get<T>(string url, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Add("X-User", session.UserName);
        using var res = await http.SendAsync(req, ct);
        res.EnsureSuccessStatusCode();
        return (await res.Content.ReadFromJsonAsync<T>(ct))!;
    }

    private async Task<HttpResponseMessage> Post(string url, object? body, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(body ?? new { }) };
        req.Headers.Add("X-User", session.UserName);
        return await http.SendAsync(req, ct);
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
    public Task<List<AppUserDto>> Users(CancellationToken ct = default) => Get<List<AppUserDto>>("api/users", ct);

    /// <returns>null on success, otherwise a user-facing error message.</returns>
    public async Task<string?> Decide(int id, bool approve, CancellationToken ct = default)
    {
        using var res = await Post($"api/recommendations/{id}/{(approve ? "approve" : "reject")}", null, ct);
        return res.IsSuccessStatusCode ? null : res.StatusCode switch
        {
            System.Net.HttpStatusCode.Conflict => "Bu öneri zaten karara bağlanmış.",
            System.Net.HttpStatusCode.NotFound => "Bu öneri üzerinde yetkiniz yok.",
            _ => $"İşlem başarısız ({(int)res.StatusCode}).",
        };
    }

    public async Task<(DetectionResult? Result, string? Error)> RunDetection(CancellationToken ct = default)
    {
        using var res = await Post("api/detection/run", null, ct);
        return res.IsSuccessStatusCode
            ? (await res.Content.ReadFromJsonAsync<DetectionResult>(ct), null)
            : (null, res.StatusCode == System.Net.HttpStatusCode.Forbidden ? "Sadece genel merkez kullanıcıları çalıştırabilir." : $"Hata ({(int)res.StatusCode})");
    }

    /// <summary>Weekly executive report PDF for the current user's scope. Returns null when no detection run exists.</summary>
    public async Task<(byte[] Pdf, string FileName)?> WeeklyReport(CancellationToken ct = default)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, "api/reports/weekly");
        req.Headers.Add("X-User", session.UserName);
        using var res = await http.SendAsync(req, ct);
        if (!res.IsSuccessStatusCode) return null;
        var name = res.Content.Headers.ContentDisposition?.FileNameStar ?? res.Content.Headers.ContentDisposition?.FileName ?? "haftalik-rapor.pdf";
        return (await res.Content.ReadAsByteArrayAsync(ct), name.Trim('"'));
    }

    public async Task<(TriageResultDto? Result, string? Error)> ClassifyComplaints(CancellationToken ct = default)
    {
        using var res = await Post("api/complaints/classify?limit=500", null, ct);
        return res.IsSuccessStatusCode
            ? (await res.Content.ReadFromJsonAsync<TriageResultDto>(ct), null)
            : (null, res.StatusCode == System.Net.HttpStatusCode.Forbidden ? "Sadece genel merkez kullanıcıları çalıştırabilir." : $"Hata ({(int)res.StatusCode})");
    }
}
