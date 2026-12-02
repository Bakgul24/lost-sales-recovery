namespace LostSales.Core.ReadModels;

// Read models returned by the API and shown on the dashboard. Shapes are flat on purpose (JSON-friendly, n8n-friendly).

public sealed record DashboardSummary(
    int? RunId, DateTime? PeriodStart, DateTime? PeriodEnd,
    decimal LostRevenue, decimal LostUnits,
    decimal RecoveredRevenue, int ApprovedTransfers,
    int PendingRecommendations, decimal PendingExpectedRevenue,
    decimal AiCostUsd30d, int AiCalls30d,
    IReadOnlyList<SourceBreakdown> BySource);

public sealed record SourceBreakdown(string Source, decimal LostUnits, decimal LostRevenue);

public sealed record StoreLostSales(
    int StoreId, string StoreCode, string StoreName, string City, string RegionName,
    decimal? Latitude, decimal? Longitude, decimal LostRevenue, decimal LostUnits, decimal SalesRevenue)
{
    /// <summary>Lost revenue as a share of (sales + lost): "how much of real demand did we miss".</summary>
    public decimal LostSharePct => SalesRevenue + LostRevenue == 0 ? 0 : Math.Round(LostRevenue * 100 / (SalesRevenue + LostRevenue), 1);
}

public sealed record RegionLostSales(string RegionName, decimal LostRevenue, decimal LostUnits);

public sealed record SizeCurvePoint(string RegionName, string SizeCode, int SizeOrder, decimal SalesSharePct, decimal TrueDemandSharePct)
{
    /// <summary>Positive = demand for this size is under-served by current allocation.</summary>
    public decimal GapPct => TrueDemandSharePct - SalesSharePct;
}

public sealed record ProductLostSales(int ProductId, string ProductCode, string ProductName, string CategoryName,
                                      decimal LostRevenue, decimal LostUnits, int StoresAffected);

public sealed record DailyLostSales(DateTime Date, decimal LostRevenue, decimal SalesRevenue);

public sealed record RecommendationView(
    int RecommendationId, int RunId, DateTime CreatedAt, string Status,
    int FromStoreId, string FromStoreName, int ToStoreId, string ToStoreName,
    string ProductCode, string ProductName, string SizeCode,
    int Qty, decimal ExpectedRevenue, decimal PriorityScore, string? AiReasoning,
    string? DecidedBy, DateTime? DecidedAt);

public sealed record DetectionRunView(int RunId, DateTime StartedAt, DateTime? FinishedAt, DateTime PeriodStart, DateTime PeriodEnd,
                                      string TriggeredBy, string Status, string? ErrorMessage);

public sealed record ComplaintSummary(string Category, int Count, int LastWeek);

public sealed record DemandGap(string NormalizedQuery, int SearchCount, int Sessions, DateTime LastSeen);

public sealed record AiUsageByFeature(string Feature, string Model, int Calls, long InputTokens, long OutputTokens,
                                      decimal CostUsd, int AvgLatencyMs, decimal SuccessRatePct);
