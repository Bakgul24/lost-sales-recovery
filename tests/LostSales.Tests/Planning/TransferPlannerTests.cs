using LostSales.Core.Domain;
using LostSales.Core.Planning;

namespace LostSales.Tests.Planning;

public class TransferPlannerTests
{
    private static StoreSkuPosition Pos(
        int storeId, string region, int onHand, decimal dailyDemand,
        int variantId = 1, decimal price = 2000m, int stockoutDays = 0) => new()
    {
        AsOfDate = new DateTime(2026, 12, 1),
        StoreId = storeId,
        StoreCode = $"S{storeId:D2}",
        StoreName = $"Store {storeId}",
        RegionCode = region,
        VariantId = variantId,
        ProductId = variantId,
        ProductCode = $"P{variantId}",
        ProductName = "Siyah Triko Elbise",
        SizeCode = "36",
        RetailPrice = price,
        OnHandQty = onHand,
        AvgDailyDemand = dailyDemand,
        StockoutDays14 = stockoutDays,
    };

    [Fact]
    public void Moves_stock_from_overstocked_store_to_stocked_out_store()
    {
        var receiver = Pos(1, "ICA", onHand: 0, dailyDemand: 1.0m, stockoutDays: 14);
        var donor = Pos(2, "MAR", onHand: 20, dailyDemand: 0.1m);

        var plan = new TransferPlanner().Plan([receiver, donor]);

        var t = Assert.Single(plan);
        Assert.Equal(2, t.From.StoreId);
        Assert.Equal(1, t.To.StoreId);
        // Receiver needs 3 weeks x 7 units = 21, donor can give 20 - ceil(0.7 x 2) = 18
        Assert.Equal(18, t.Qty);
        Assert.True(t.IsCrossRegion);
    }

    [Fact]
    public void Donor_keeps_two_weeks_of_its_own_demand()
    {
        var receiver = Pos(1, "ICA", onHand: 0, dailyDemand: 3m);
        var donor = Pos(2, "ICA", onHand: 30, dailyDemand: 0.5m);   // 8.6 weeks of cover

        var t = Assert.Single(new TransferPlanner().Plan([receiver, donor]));

        // keeps ceil(3.5 x 2) = 7
        Assert.Equal(23, t.Qty);
    }

    [Fact]
    public void Store_below_donor_threshold_does_not_give_stock()
    {
        var receiver = Pos(1, "ICA", onHand: 0, dailyDemand: 1m);
        var donor = Pos(2, "ICA", onHand: 20, dailyDemand: 1m);     // ~2.9 weeks, below the 6-week threshold

        Assert.Empty(new TransferPlanner().Plan([receiver, donor]));
    }

    [Fact]
    public void Same_region_donor_is_preferred_over_cross_region_donor()
    {
        var receiver = Pos(1, "ICA", onHand: 0, dailyDemand: 0.5m);
        var farDonor = Pos(2, "MAR", onHand: 40, dailyDemand: 0m);
        var nearDonor = Pos(3, "ICA", onHand: 15, dailyDemand: 0m);

        var plan = new TransferPlanner().Plan([receiver, farDonor, nearDonor]);

        var t = Assert.Single(plan);   // 11 units needed, near donor has 14 spare
        Assert.Equal(3, t.From.StoreId);
        Assert.False(t.IsCrossRegion);
    }

    [Fact]
    public void Shortage_is_split_across_donors_when_one_is_not_enough()
    {
        var receiver = Pos(1, "ICA", onHand: 0, dailyDemand: 1m);   // needs 21
        var donorA = Pos(2, "ICA", onHand: 9, dailyDemand: 0m);     // 8 spare
        var donorB = Pos(3, "ICA", onHand: 14, dailyDemand: 0m);    // 13 spare -> used first (largest)

        var plan = new TransferPlanner().Plan([receiver, donorA, donorB]);

        Assert.Equal(2, plan.Count);
        Assert.Equal(21, plan.Sum(t => t.Qty));
    }

    [Fact]
    public void Donor_stock_is_not_promised_twice()
    {
        var receiverA = Pos(1, "ICA", onHand: 0, dailyDemand: 1m, price: 3000m);
        var receiverB = Pos(2, "ICA", onHand: 0, dailyDemand: 1m, price: 3000m);
        var donor = Pos(3, "ICA", onHand: 11, dailyDemand: 0m);     // only 10 spare

        var plan = new TransferPlanner().Plan([receiverA, receiverB, donor]);

        Assert.Equal(10, plan.Sum(t => t.Qty));
    }

    [Fact]
    public void No_transfers_across_the_gulf_border()
    {
        var gulfReceiver = Pos(1, "GCC", onHand: 0, dailyDemand: 2m);
        var turkishDonor = Pos(2, "MAR", onHand: 50, dailyDemand: 0m);

        Assert.Empty(new TransferPlanner().Plan([gulfReceiver, turkishDonor]));
    }

    [Fact]
    public void Online_store_is_not_part_of_store_transfers()
    {
        var receiver = Pos(1, "ICA", onHand: 0, dailyDemand: 1m);
        var online = Pos(2, "ONL", onHand: 100, dailyDemand: 0m);

        Assert.Empty(new TransferPlanner().Plan([receiver, online]));
    }

    [Fact]
    public void Transfer_is_skipped_when_cost_exceeds_margin()
    {
        // Cheap item, tiny demand: 60 TL/unit cross-region cost is more than the margin it earns
        var receiver = Pos(1, "ICA", onHand: 0, dailyDemand: 0.05m, price: 80m);
        var donor = Pos(2, "MAR", onHand: 10, dailyDemand: 0m, price: 80m);

        Assert.Empty(new TransferPlanner().Plan([receiver, donor]));
    }

    [Fact]
    public void Biggest_revenue_loss_is_served_first_when_stock_is_scarce()
    {
        var smallLoss = Pos(1, "ICA", onHand: 0, dailyDemand: 0.3m);
        var bigLoss = Pos(2, "ICA", onHand: 0, dailyDemand: 2m);
        var donor = Pos(3, "ICA", onHand: 6, dailyDemand: 0m);       // 5 spare units

        var plan = new TransferPlanner().Plan([smallLoss, bigLoss, donor]);

        var t = Assert.Single(plan);
        Assert.Equal(2, t.To.StoreId);
        Assert.Equal(5, t.Qty);
    }

    [Fact]
    public void Store_with_enough_cover_is_not_short()
    {
        var planner = new TransferPlanner();
        Assert.False(planner.IsShort(Pos(1, "ICA", onHand: 10, dailyDemand: 1m)));   // 1.4 weeks
        Assert.True(planner.IsShort(Pos(1, "ICA", onHand: 3, dailyDemand: 1m)));     // 0.4 weeks
        Assert.False(planner.IsShort(Pos(1, "ICA", onHand: 0, dailyDemand: 0m)));    // no demand, no shortage
    }

    [Fact]
    public void Different_skus_are_never_mixed()
    {
        var receiver = Pos(1, "ICA", onHand: 0, dailyDemand: 1m, variantId: 1);
        var donorOtherSize = Pos(2, "ICA", onHand: 50, dailyDemand: 0m, variantId: 2);

        Assert.Empty(new TransferPlanner().Plan([receiver, donorOtherSize]));
    }
}
