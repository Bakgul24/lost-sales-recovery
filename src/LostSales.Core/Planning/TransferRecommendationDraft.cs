using LostSales.Core.Domain;

namespace LostSales.Core.Planning;

/// <summary>A proposed store-to-store transfer, before it is explained by the LLM and saved.</summary>
public sealed record TransferRecommendationDraft
{
    public required StoreSkuPosition From { get; init; }
    public required StoreSkuPosition To { get; init; }
    public required int Qty { get; init; }

    /// <summary>Revenue the receiving store is expected to make from the transferred units.</summary>
    public required decimal ExpectedRevenue { get; init; }

    /// <summary>Expected gross margin minus transfer cost.</summary>
    public required decimal ExpectedNetBenefit { get; init; }

    public required decimal TransferCost { get; init; }
    public required decimal PriorityScore { get; init; }

    /// <summary>Horizon (weeks) over which <see cref="ExpectedRevenue"/> is expected to be sold.</summary>
    public decimal SellWindowWeeks { get; init; } = 3m;
    public bool IsCrossRegion => From.RegionCode != To.RegionCode;
}
