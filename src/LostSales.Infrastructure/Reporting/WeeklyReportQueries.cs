using Dapper;
using LostSales.Core.ReadModels;
using LostSales.Core.Reporting;
using LostSales.Infrastructure.Data;

namespace LostSales.Infrastructure.Reporting;

/// <summary>Collects the weekly report data in one round trip, under the reader's identity (row-level security applies).</summary>
public sealed class WeeklyReportQueries(SqlConnectionFactory factory, RecommendationStore recommendations)
{
    private const string LatestRun = "(SELECT MAX(RunId) FROM analytics.DetectionRun WHERE Status = 'Succeeded')";

    public async Task<WeeklyReport?> BuildAsync(UserContext user, string scopeName, CancellationToken ct = default)
    {
        await using var cn = await factory.OpenAsync(user, ct);

        var weekEnd = await cn.ExecuteScalarAsync<DateTime?>($"SELECT PeriodEnd FROM analytics.DetectionRun WHERE RunId = {LatestRun}");
        if (weekEnd is null) return null;
        var p = new { weekStart = weekEnd.Value.AddDays(-6), weekEnd = weekEnd.Value, prevStart = weekEnd.Value.AddDays(-13) };

        using var grid = await cn.QueryMultipleAsync($"""
            -- 1. totals: this week / previous week
            WITH lost AS (
                SELECT CASE WHEN SaleDate >= @weekStart THEN 1 ELSE 0 END AS IsThisWeek,
                       SUM(LostRevenue) AS LostRevenue, SUM(LostUnits) AS LostUnits
                FROM analytics.LostSalesDaily
                WHERE RunId = {LatestRun} AND SaleDate BETWEEN @prevStart AND @weekEnd
                GROUP BY CASE WHEN SaleDate >= @weekStart THEN 1 ELSE 0 END
            ),
            sales AS (
                SELECT CASE WHEN SaleDate >= @weekStart THEN 1 ELSE 0 END AS IsThisWeek, SUM(NetAmount) AS SalesRevenue
                FROM retail.SalesLine WHERE SaleDate BETWEEN @prevStart AND @weekEnd
                GROUP BY CASE WHEN SaleDate >= @weekStart THEN 1 ELSE 0 END
            )
            SELECT w.IsThisWeek, ISNULL(l.LostRevenue, 0) AS LostRevenue, ISNULL(l.LostUnits, 0) AS LostUnits,
                   ISNULL(s.SalesRevenue, 0) AS SalesRevenue
            FROM (VALUES (0), (1)) w(IsThisWeek)
            LEFT JOIN lost l  ON l.IsThisWeek = w.IsThisWeek
            LEFT JOIN sales s ON s.IsThisWeek = w.IsThisWeek;

            -- 2. sources this week
            SELECT Source, SUM(LostUnits) AS LostUnits, SUM(LostRevenue) AS LostRevenue
            FROM analytics.LostSalesDaily
            WHERE RunId = {LatestRun} AND SaleDate BETWEEN @weekStart AND @weekEnd
            GROUP BY Source ORDER BY LostRevenue DESC;

            -- 3. daily, both weeks
            WITH lost AS (
                SELECT SaleDate, SUM(LostRevenue) AS LostRevenue FROM analytics.LostSalesDaily
                WHERE RunId = {LatestRun} AND SaleDate BETWEEN @prevStart AND @weekEnd GROUP BY SaleDate
            ),
            sales AS (
                SELECT SaleDate, SUM(NetAmount) AS SalesRevenue FROM retail.SalesLine
                WHERE SaleDate BETWEEN @prevStart AND @weekEnd GROUP BY SaleDate
            )
            SELECT l.SaleDate AS [Date], l.LostRevenue, ISNULL(s.SalesRevenue, 0) AS SalesRevenue
            FROM lost l LEFT JOIN sales s ON s.SaleDate = l.SaleDate ORDER BY l.SaleDate;

            -- 4. top stores this week
            WITH lost AS (
                SELECT StoreId, SUM(LostRevenue) AS LostRevenue, SUM(LostUnits) AS LostUnits FROM analytics.LostSalesDaily
                WHERE RunId = {LatestRun} AND SaleDate BETWEEN @weekStart AND @weekEnd GROUP BY StoreId
            ),
            sales AS (
                SELECT StoreId, SUM(NetAmount) AS SalesRevenue FROM retail.SalesLine
                WHERE SaleDate BETWEEN @weekStart AND @weekEnd GROUP BY StoreId
            )
            SELECT TOP (8) s.StoreId, s.StoreCode, s.StoreName, s.City, rg.RegionName, s.Latitude, s.Longitude,
                   l.LostRevenue, l.LostUnits, ISNULL(sa.SalesRevenue, 0) AS SalesRevenue
            FROM lost l
            JOIN retail.Store s   ON s.StoreId = l.StoreId
            JOIN retail.Region rg ON rg.RegionId = s.RegionId
            LEFT JOIN sales sa    ON sa.StoreId = l.StoreId
            ORDER BY l.LostRevenue DESC;

            -- 5. top products this week
            SELECT TOP (8) ProductId, ProductCode, ProductName, CategoryName,
                   SUM(LostRevenue) AS LostRevenue, SUM(LostUnits) AS LostUnits, COUNT(DISTINCT StoreId) AS StoresAffected
            FROM analytics.vw_LostSalesDetail
            WHERE SaleDate BETWEEN @weekStart AND @weekEnd
            GROUP BY ProductId, ProductCode, ProductName, CategoryName
            ORDER BY LostRevenue DESC;

            -- 6. most under-served sizes (allocation advice)
            SELECT TOP (5) RegionName, SizeCode, CAST(SizeOrder AS INT) AS SizeOrder, SalesSharePct, TrueDemandSharePct
            FROM analytics.vw_RegionalSizeCurve
            WHERE RegionName <> 'Online' AND TrueDemandSharePct - SalesSharePct >= 0.3
            ORDER BY TrueDemandSharePct - SalesSharePct DESC;

            -- 7. recommendations: pending backlog and approvals in the last 7 days
            SELECT COUNT(CASE WHEN Status = 'Pending' THEN 1 END) AS Pending,
                   ISNULL(SUM(CASE WHEN Status = 'Pending' THEN ExpectedRevenue END), 0) AS PendingRevenue,
                   COUNT(CASE WHEN Status IN ('Approved','Executed') AND DecidedAt >= DATEADD(DAY, -7, SYSUTCDATETIME()) THEN 1 END) AS Approved,
                   ISNULL(SUM(CASE WHEN Status IN ('Approved','Executed') AND DecidedAt >= DATEADD(DAY, -7, SYSUTCDATETIME())
                                   THEN ExpectedRevenue END), 0) AS ApprovedRevenue
            FROM analytics.TransferRecommendation;

            -- 8. complaints received this week (store-less complaints are visible to HQ only)
            SELECT ISNULL(AiCategory, 'UNCLASSIFIED') AS Category, COUNT(*) AS [Count], COUNT(*) AS LastWeek
            FROM cx.CustomerComplaint c
            WHERE c.ReceivedAt >= @weekStart AND c.ReceivedAt < DATEADD(DAY, 1, @weekEnd)
              AND (c.StoreId IS NULL AND (SESSION_CONTEXT(N'IsSystem') = 1 OR EXISTS (
                       SELECT 1 FROM security.AppUser u WHERE u.UserId = CAST(SESSION_CONTEXT(N'UserId') AS INT) AND u.Role = 'HQ'))
                   OR EXISTS (SELECT 1 FROM retail.InventoryDaily i WHERE i.StoreId = c.StoreId AND i.SnapshotDate = @weekEnd))
            GROUP BY ISNULL(AiCategory, 'UNCLASSIFIED') ORDER BY [Count] DESC;

            -- 9. zero-result searches this week
            SELECT TOP (5) LOWER(LTRIM(RTRIM(QueryText))) AS NormalizedQuery, COUNT(*) AS SearchCount,
                   COUNT(DISTINCT SessionId) AS Sessions, MAX(OccurredAt) AS LastSeen
            FROM ecom.SearchEvent
            WHERE ResultCount = 0 AND OccurredAt >= @weekStart AND OccurredAt < DATEADD(DAY, 1, @weekEnd)
            GROUP BY LOWER(LTRIM(RTRIM(QueryText))) ORDER BY SearchCount DESC;

            -- 10. AI usage in the last 7 days
            SELECT ISNULL(SUM(CostUsd), 0) AS Cost, COUNT(*) AS Calls
            FROM analytics.AiUsageLog WHERE CalledAt >= DATEADD(DAY, -7, SYSUTCDATETIME());

            -- 11. stores in scope
            SELECT COUNT(DISTINCT StoreId) FROM retail.InventoryDaily WHERE SnapshotDate = @weekEnd;
            """, p, commandTimeout: 120);

        var totals = (await grid.ReadAsync<TotalsRow>()).ToDictionary(r => r.IsThisWeek);
        var bySource = (await grid.ReadAsync<SourceBreakdown>()).ToList();
        var daily = (await grid.ReadAsync<DailyLostSales>()).ToList();
        var stores = (await grid.ReadAsync<StoreLostSales>()).ToList();
        var products = (await grid.ReadAsync<ProductLostSales>()).ToList();
        var sizeGaps = (await grid.ReadAsync<SizeCurvePoint>()).ToList();
        var reco = await grid.ReadFirstAsync<RecoRow>();
        var complaints = (await grid.ReadAsync<ComplaintSummary>()).ToList();
        var gaps = (await grid.ReadAsync<DemandGap>()).ToList();
        var ai = await grid.ReadFirstAsync<AiRow>();
        var storeCount = await grid.ReadFirstAsync<int>();

        var top = await recommendations.ListAsync(user, "Pending", null, 8, ct);

        return new WeeklyReport(
            scopeName, storeCount, p.weekStart, p.weekEnd, DateTime.Now,
            totals[1].ToTotals(), totals[0].ToTotals(),
            bySource, daily, stores, products, sizeGaps, top,
            reco.Pending, reco.PendingRevenue, reco.Approved, reco.ApprovedRevenue,
            complaints, gaps, ai.Cost, ai.Calls);
    }

    private sealed record TotalsRow(int IsThisWeek, decimal LostRevenue, decimal LostUnits, decimal SalesRevenue)
    {
        public WeekTotals ToTotals() => new(LostRevenue, LostUnits, SalesRevenue);
    }

    private sealed record RecoRow(int Pending, decimal PendingRevenue, int Approved, decimal ApprovedRevenue);
    private sealed record AiRow(decimal Cost, int Calls);
}
