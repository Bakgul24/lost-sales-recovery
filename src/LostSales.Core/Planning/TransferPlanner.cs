using LostSales.Core.Domain;

namespace LostSales.Core.Planning;

/// <summary>
/// Matches stores that are losing sales on a SKU with stores that hold excess of the same SKU.
///
/// Greedy by value: the shortages that lose the most revenue per day are served first, each from the
/// cheapest donors (same region first, then the donor with the most excess). A transfer is only
/// proposed when its expected margin covers its handling cost.
/// </summary>
public sealed class TransferPlanner(TransferPlannerOptions? options = null)
{
    private readonly TransferPlannerOptions _o = options ?? new TransferPlannerOptions();

    public IReadOnlyList<TransferRecommendationDraft> Plan(IEnumerable<StoreSkuPosition> positions)
    {
        var eligible = positions.Where(p => !_o.ExcludedRegions.Contains(p.RegionCode)).ToList();
        var result = new List<TransferRecommendationDraft>();

        foreach (var sku in eligible.GroupBy(p => p.VariantId))
        {
            // Remaining units each donor can give, tracked as we allocate
            var donorAvailable = sku
                .Select(p => (Position: p, Available: DonorAvailable(p)))
                .Where(d => d.Available > 0)
                .ToDictionary(d => d.Position.StoreId, d => d);

            if (donorAvailable.Count == 0) continue;

            var receivers = sku
                .Where(IsShort)
                .OrderByDescending(p => p.DailyRevenueAtRisk)
                .ThenByDescending(p => p.StockoutDays14);

            foreach (var to in receivers)
            {
                var need = UnitsNeeded(to);

                var donors = donorAvailable.Values
                    .Where(d => d.Position.StoreId != to.StoreId && CanShip(d.Position, to))
                    .OrderBy(d => d.Position.RegionCode == to.RegionCode ? 0 : 1)
                    .ThenByDescending(d => d.Available)
                    .ToList();

                foreach (var donor in donors)
                {
                    if (need <= 0) break;
                    var qty = Math.Min(need, donor.Available);
                    var draft = Evaluate(donor.Position, to, qty);
                    if (draft is null) continue;

                    result.Add(draft);
                    need -= qty;
                    donorAvailable[donor.Position.StoreId] = donor with { Available = donor.Available - qty };
                }
            }
        }

        return result
            .OrderByDescending(r => r.PriorityScore)
            .Take(_o.MaxRecommendations)
            .ToList();
    }

    public bool IsShort(StoreSkuPosition p) =>
        p.AvgDailyDemand > 0 && p.WeeksOfCover < _o.ShortageWeeksOfCover;

    public int UnitsNeeded(StoreSkuPosition p) =>
        Math.Max(0, (int)Math.Ceiling(p.WeeklyDemand * _o.TargetWeeksOfCover) - p.OnHandQty);

    public int DonorAvailable(StoreSkuPosition p)
    {
        if (p.OnHandQty <= 0) return 0;

        // A store that has stopped selling the SKU keeps one unit for display and gives the rest
        if (p.AvgDailyDemand == 0) return Math.Max(0, p.OnHandQty - 1);

        if (p.WeeksOfCover <= _o.MinWeeksOfCoverDonor) return 0;
        var keep = (int)Math.Ceiling(p.WeeklyDemand * _o.DonorKeepWeeks);
        return Math.Max(0, p.OnHandQty - Math.Max(keep, 1));
    }

    private bool CanShip(StoreSkuPosition from, StoreSkuPosition to)
    {
        if (from.RegionCode == to.RegionCode) return true;
        return !_o.IsolatedRegions.Contains(from.RegionCode) && !_o.IsolatedRegions.Contains(to.RegionCode);
    }

    private TransferRecommendationDraft? Evaluate(StoreSkuPosition from, StoreSkuPosition to, int qty)
    {
        // Units the receiver can realistically sell within the target horizon
        var sellable = Math.Min(qty, to.WeeklyDemand * _o.TargetWeeksOfCover);
        var expectedRevenue = Math.Round(sellable * to.RetailPrice, 2);

        var costPerUnit = from.RegionCode == to.RegionCode ? _o.CostPerUnitSameRegion : _o.CostPerUnitCrossRegion;
        var cost = qty * costPerUnit;
        var netBenefit = Math.Round(expectedRevenue * _o.GrossMarginRate - cost, 2);
        if (netBenefit <= 0) return null;

        // Value first, with a bonus for long-running stockouts (customers already disappointed)
        var priority = Math.Round(netBenefit / 100m + to.StockoutDays14 * 2m, 2);

        return new TransferRecommendationDraft
        {
            From = from,
            To = to,
            Qty = qty,
            ExpectedRevenue = expectedRevenue,
            ExpectedNetBenefit = netBenefit,
            TransferCost = cost,
            PriorityScore = priority,
            SellWindowWeeks = _o.TargetWeeksOfCover,
        };
    }
}
