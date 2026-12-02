using Dapper;
using LostSales.Core.ReadModels;

namespace LostSales.Infrastructure.Data;

/// <summary>
/// Read-side queries for the API and dashboard. Every query runs under the caller's identity,
/// so row-level security decides which stores the numbers include.
/// </summary>
public sealed class DashboardQueries(SqlConnectionFactory factory)
{
    private const string LatestRun =
        "(SELECT MAX(RunId) FROM analytics.DetectionRun WHERE Status = 'Succeeded')";

    public async Task<DashboardSummary> GetSummaryAsync(UserContext user, CancellationToken ct = default)
    {
        await using var cn = await factory.OpenAsync(user, ct);
        using var grid = await cn.QueryMultipleAsync($"""
            SELECT RunId, PeriodStart, PeriodEnd FROM analytics.DetectionRun WHERE RunId = {LatestRun};

            SELECT Source, SUM(LostUnits) AS LostUnits, SUM(LostRevenue) AS LostRevenue
            FROM analytics.LostSalesDaily WHERE RunId = {LatestRun}
            GROUP BY Source ORDER BY LostRevenue DESC;

            SELECT
                ISNULL(SUM(CASE WHEN Status IN ('Approved','Executed') THEN ExpectedRevenue END), 0) AS RecoveredRevenue,
                COUNT(CASE WHEN Status IN ('Approved','Executed') THEN 1 END)                        AS ApprovedTransfers,
                COUNT(CASE WHEN Status = 'Pending' THEN 1 END)                                     AS PendingRecommendations,
                ISNULL(SUM(CASE WHEN Status = 'Pending' THEN ExpectedRevenue END), 0)               AS PendingExpectedRevenue
            FROM analytics.TransferRecommendation;

            SELECT ISNULL(SUM(CostUsd), 0) AS Cost, COUNT(*) AS Calls
            FROM analytics.AiUsageLog WHERE CalledAt >= DATEADD(DAY, -30, SYSUTCDATETIME());
            """);

        var run = await grid.ReadFirstOrDefaultAsync<RunRow>();
        var bySource = (await grid.ReadAsync<SourceBreakdown>()).ToList();
        var reco = await grid.ReadFirstAsync<RecoRow>();
        var ai = await grid.ReadFirstAsync<AiRow>();

        return new DashboardSummary(
            run?.RunId, run?.PeriodStart, run?.PeriodEnd,
            bySource.Sum(s => s.LostRevenue), bySource.Sum(s => s.LostUnits),
            reco.RecoveredRevenue, reco.ApprovedTransfers, reco.PendingRecommendations, reco.PendingExpectedRevenue,
            ai.Cost, ai.Calls, bySource);
    }

    private sealed record RunRow(int RunId, DateTime PeriodStart, DateTime PeriodEnd);
    private sealed record RecoRow(decimal RecoveredRevenue, int ApprovedTransfers, int PendingRecommendations, decimal PendingExpectedRevenue);
    private sealed record AiRow(decimal Cost, int Calls);

    public async Task<IReadOnlyList<StoreLostSales>> GetLostSalesByStoreAsync(UserContext user, CancellationToken ct = default)
    {
        await using var cn = await factory.OpenAsync(user, ct);
        return (await cn.QueryAsync<StoreLostSales>($"""
            WITH lost AS (
                SELECT StoreId, SUM(LostRevenue) AS LostRevenue, SUM(LostUnits) AS LostUnits
                FROM analytics.LostSalesDaily WHERE RunId = {LatestRun} GROUP BY StoreId
            ),
            sales AS (
                SELECT sl.StoreId, SUM(sl.NetAmount) AS SalesRevenue
                FROM retail.SalesLine sl
                JOIN analytics.DetectionRun r ON r.RunId = {LatestRun}
                WHERE sl.SaleDate BETWEEN r.PeriodStart AND r.PeriodEnd
                GROUP BY sl.StoreId
            )
            SELECT s.StoreId, s.StoreCode, s.StoreName, s.City, rg.RegionName, s.Latitude, s.Longitude,
                   l.LostRevenue, l.LostUnits, ISNULL(sa.SalesRevenue, 0) AS SalesRevenue
            FROM lost l
            JOIN retail.Store s   ON s.StoreId = l.StoreId
            JOIN retail.Region rg ON rg.RegionId = s.RegionId
            LEFT JOIN sales sa    ON sa.StoreId = l.StoreId
            ORDER BY l.LostRevenue DESC
            """)).ToList();
    }

    public async Task<IReadOnlyList<RegionLostSales>> GetLostSalesByRegionAsync(UserContext user, CancellationToken ct = default)
    {
        await using var cn = await factory.OpenAsync(user, ct);
        return (await cn.QueryAsync<RegionLostSales>("""
            SELECT RegionName, SUM(LostRevenue) AS LostRevenue, SUM(LostUnits) AS LostUnits
            FROM analytics.vw_LostSalesDetail GROUP BY RegionName ORDER BY LostRevenue DESC
            """)).ToList();
    }

    public async Task<IReadOnlyList<SizeCurvePoint>> GetSizeCurveAsync(UserContext user, CancellationToken ct = default)
    {
        await using var cn = await factory.OpenAsync(user, ct);
        return (await cn.QueryAsync<SizeCurvePoint>("""
            SELECT RegionName, SizeCode, CAST(SizeOrder AS INT) AS SizeOrder, SalesSharePct, TrueDemandSharePct
            FROM analytics.vw_RegionalSizeCurve ORDER BY RegionName, SizeOrder
            """)).ToList();
    }

    public async Task<IReadOnlyList<ProductLostSales>> GetTopProductsAsync(UserContext user, int top, CancellationToken ct = default)
    {
        await using var cn = await factory.OpenAsync(user, ct);
        return (await cn.QueryAsync<ProductLostSales>("""
            SELECT TOP (@top) ProductId, ProductCode, ProductName, CategoryName,
                   SUM(LostRevenue) AS LostRevenue, SUM(LostUnits) AS LostUnits, COUNT(DISTINCT StoreId) AS StoresAffected
            FROM analytics.vw_LostSalesDetail
            GROUP BY ProductId, ProductCode, ProductName, CategoryName
            ORDER BY LostRevenue DESC
            """, new { top })).ToList();
    }

    public async Task<IReadOnlyList<DailyLostSales>> GetDailyTrendAsync(UserContext user, CancellationToken ct = default)
    {
        await using var cn = await factory.OpenAsync(user, ct);
        return (await cn.QueryAsync<DailyLostSales>($"""
            WITH lost AS (
                SELECT SaleDate, SUM(LostRevenue) AS LostRevenue FROM analytics.LostSalesDaily
                WHERE RunId = {LatestRun} GROUP BY SaleDate
            )
            SELECT l.SaleDate AS [Date], l.LostRevenue, ISNULL(SUM(sl.NetAmount), 0) AS SalesRevenue
            FROM lost l LEFT JOIN retail.SalesLine sl ON sl.SaleDate = l.SaleDate
            GROUP BY l.SaleDate, l.LostRevenue
            ORDER BY l.SaleDate
            """)).ToList();
    }

    public async Task<IReadOnlyList<ComplaintSummary>> GetComplaintSummaryAsync(CancellationToken ct = default)
    {
        await using var cn = await factory.OpenAsync(UserContext.System, ct);
        return (await cn.QueryAsync<ComplaintSummary>("""
            DECLARE @weekStart DATETIME2(0) = DATEADD(DAY, -7, (SELECT MAX(ReceivedAt) FROM cx.CustomerComplaint));
            SELECT ISNULL(AiCategory, 'UNCLASSIFIED') AS Category, COUNT(*) AS [Count],
                   COUNT(CASE WHEN ReceivedAt >= @weekStart THEN 1 END) AS LastWeek
            FROM cx.CustomerComplaint GROUP BY ISNULL(AiCategory, 'UNCLASSIFIED') ORDER BY [Count] DESC
            """)).ToList();
    }

    public async Task<IReadOnlyList<DemandGap>> GetDemandGapsAsync(int top, CancellationToken ct = default)
    {
        await using var cn = await factory.OpenAsync(UserContext.System, ct);
        return (await cn.QueryAsync<DemandGap>(
            "SELECT TOP (@top) NormalizedQuery, SearchCount, Sessions, LastSeen FROM analytics.vw_DemandGapSearch ORDER BY SearchCount DESC",
            new { top })).ToList();
    }

    public async Task<IReadOnlyList<AiUsageByFeature>> GetAiUsageAsync(int days, CancellationToken ct = default)
    {
        await using var cn = await factory.OpenAsync(UserContext.System, ct);
        return (await cn.QueryAsync<AiUsageByFeature>("""
            SELECT Feature, Model, COUNT(*) AS Calls, SUM(CAST(InputTokens AS BIGINT)) AS InputTokens,
                   SUM(CAST(OutputTokens AS BIGINT)) AS OutputTokens, SUM(CostUsd) AS CostUsd,
                   AVG(LatencyMs) AS AvgLatencyMs,
                   CAST(AVG(CAST(Succeeded AS DECIMAL(5,2))) * 100 AS DECIMAL(5,1)) AS SuccessRatePct
            FROM analytics.AiUsageLog
            WHERE CalledAt >= DATEADD(DAY, -@days, SYSUTCDATETIME())
            GROUP BY Feature, Model ORDER BY CostUsd DESC
            """, new { days })).ToList();
    }

    public async Task<IReadOnlyList<DetectionRunView>> GetRunsAsync(int top, CancellationToken ct = default)
    {
        await using var cn = await factory.OpenAsync(UserContext.System, ct);
        return (await cn.QueryAsync<DetectionRunView>(
            "SELECT TOP (@top) RunId, StartedAt, FinishedAt, PeriodStart, PeriodEnd, TriggeredBy, Status, ErrorMessage FROM analytics.DetectionRun ORDER BY RunId DESC",
            new { top })).ToList();
    }
}
