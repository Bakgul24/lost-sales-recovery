using LostSales.Core.ReadModels;

namespace LostSales.Core.Reporting;

/// <summary>
/// Everything the weekly executive report shows. "This week" is the 7 days ending on the latest detection
/// run's last day; "previous week" is the 7 days before that. Built under the reader's identity, so a store
/// manager's report only covers their own stores.
/// </summary>
public sealed record WeeklyReport(
    string ScopeName,
    int StoreCount,
    DateTime WeekStart,
    DateTime WeekEnd,
    DateTime GeneratedAt,
    WeekTotals ThisWeek,
    WeekTotals PreviousWeek,
    IReadOnlyList<SourceBreakdown> BySource,
    IReadOnlyList<DailyLostSales> Daily,
    IReadOnlyList<StoreLostSales> TopStores,
    IReadOnlyList<ProductLostSales> TopProducts,
    IReadOnlyList<SizeCurvePoint> SizeGaps,
    IReadOnlyList<RecommendationView> TopRecommendations,
    int PendingRecommendations,
    decimal PendingExpectedRevenue,
    int ApprovedThisWeek,
    decimal ApprovedRevenueThisWeek,
    IReadOnlyList<ComplaintSummary> Complaints,
    IReadOnlyList<DemandGap> DemandGaps,
    decimal AiCostUsd,
    int AiCalls)
{
    public decimal LostRevenueChangePct => PreviousWeek.LostRevenue == 0 ? 0
        : Math.Round((ThisWeek.LostRevenue - PreviousWeek.LostRevenue) * 100 / PreviousWeek.LostRevenue, 1);
}

public sealed record WeekTotals(decimal LostRevenue, decimal LostUnits, decimal SalesRevenue)
{
    /// <summary>Share of real demand (sales + lost) that could not be served.</summary>
    public decimal LostSharePct => SalesRevenue + LostRevenue == 0 ? 0 : Math.Round(LostRevenue * 100 / (SalesRevenue + LostRevenue), 1);
}
