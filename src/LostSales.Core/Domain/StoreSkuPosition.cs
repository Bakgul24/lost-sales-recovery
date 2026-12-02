namespace LostSales.Core.Domain;

/// <summary>Current stock and demand of one SKU in one store (from analytics.vw_StoreSkuPosition).</summary>
public sealed record StoreSkuPosition
{
    public required DateTime AsOfDate { get; init; }
    public required int StoreId { get; init; }
    public required string StoreCode { get; init; }
    public required string StoreName { get; init; }
    public required string RegionCode { get; init; }
    public required int VariantId { get; init; }
    public required int ProductId { get; init; }
    public required string ProductCode { get; init; }
    public required string ProductName { get; init; }
    public required string SizeCode { get; init; }
    public required decimal RetailPrice { get; init; }
    public required int OnHandQty { get; init; }
    /// <summary>Baseline units per day, measured on in-stock days.</summary>
    public required decimal AvgDailyDemand { get; init; }
    public required int StockoutDays14 { get; init; }
    public int UnitsSold14 { get; init; }

    public decimal WeeklyDemand => AvgDailyDemand * 7m;

    /// <summary>Weeks the current stock lasts; null when there is no demand.</summary>
    public decimal? WeeksOfCover => AvgDailyDemand > 0 ? OnHandQty / WeeklyDemand : null;

    /// <summary>Revenue lost per day while this SKU is out of stock.</summary>
    public decimal DailyRevenueAtRisk => AvgDailyDemand * RetailPrice;
}
