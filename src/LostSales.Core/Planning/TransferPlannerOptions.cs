namespace LostSales.Core.Planning;

public sealed class TransferPlannerOptions
{
    /// <summary>A receiving store is short when it holds less than this many weeks of stock.</summary>
    public decimal ShortageWeeksOfCover { get; init; } = 1m;

    /// <summary>Stock level (weeks) the receiving store is topped up to.</summary>
    public decimal TargetWeeksOfCover { get; init; } = 3m;

    /// <summary>A store can donate only when it holds more than this many weeks of cover.</summary>
    public decimal MinWeeksOfCoverDonor { get; init; } = 6m;

    /// <summary>Weeks of stock a donor always keeps for itself.</summary>
    public decimal DonorKeepWeeks { get; init; } = 2m;

    /// <summary>Handling and shipping cost per unit.</summary>
    public decimal CostPerUnitSameRegion { get; init; } = 25m;
    public decimal CostPerUnitCrossRegion { get; init; } = 60m;

    /// <summary>Gross margin used to check that a transfer pays for itself.</summary>
    public decimal GrossMarginRate { get; init; } = 0.62m;

    /// <summary>Regions that cannot exchange stock with other regions (e.g. customs borders).</summary>
    public IReadOnlySet<string> IsolatedRegions { get; init; } = new HashSet<string> { "GCC" };

    /// <summary>Regions that never send or receive store-to-store transfers.</summary>
    public IReadOnlySet<string> ExcludedRegions { get; init; } = new HashSet<string> { "ONL" };

    public int MaxRecommendations { get; init; } = 250;
}
