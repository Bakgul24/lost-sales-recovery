using LostSales.Api.Auth;
using LostSales.Core.ReadModels;
using LostSales.Infrastructure.Data;
using Microsoft.AspNetCore.Mvc;

namespace LostSales.Api.Controllers;

/// <summary>Lost sales figures of the latest successful detection run, filtered to the caller's stores.</summary>
[ApiController]
[Route("api/dashboard")]
public sealed class DashboardController(DashboardQueries queries) : ControllerBase
{
    /// <summary>Headline numbers: lost revenue, recovered revenue, pending recommendations, AI cost.</summary>
    [HttpGet("summary")]
    public Task<DashboardSummary> Summary(CancellationToken ct) => queries.GetSummaryAsync(HttpContext.Caller().Context, ct);

    [HttpGet("stores")]
    public Task<IReadOnlyList<StoreLostSales>> Stores(CancellationToken ct) => queries.GetLostSalesByStoreAsync(HttpContext.Caller().Context, ct);

    [HttpGet("regions")]
    public Task<IReadOnlyList<RegionLostSales>> Regions(CancellationToken ct) => queries.GetLostSalesByRegionAsync(HttpContext.Caller().Context, ct);

    /// <summary>Sales share vs true demand share per size and region (reveals allocation gaps).</summary>
    [HttpGet("size-curve")]
    public Task<IReadOnlyList<SizeCurvePoint>> SizeCurve(CancellationToken ct) => queries.GetSizeCurveAsync(HttpContext.Caller().Context, ct);

    [HttpGet("products")]
    public Task<IReadOnlyList<ProductLostSales>> Products([FromQuery] int top = 10, CancellationToken ct = default) =>
        queries.GetTopProductsAsync(HttpContext.Caller().Context, Math.Clamp(top, 1, 100), ct);

    [HttpGet("trend")]
    public Task<IReadOnlyList<DailyLostSales>> Trend(CancellationToken ct) => queries.GetDailyTrendAsync(HttpContext.Caller().Context, ct);
}
