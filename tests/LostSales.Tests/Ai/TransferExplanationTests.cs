using LostSales.Core.Ai;
using LostSales.Core.Domain;
using LostSales.Core.Planning;
using LostSales.Infrastructure.Ai;

namespace LostSales.Tests.Ai;

public class TransferExplanationTests
{
    private static readonly TransferRecommendationDraft Draft = new()
    {
        From = Position(2, "İstanbul Kadıköy", "MAR", onHand: 18, demand: 0.1m),
        To = Position(1, "Ankara Kızılay", "ICA", onHand: 0, demand: 1m, stockoutDays: 14),
        Qty = 16,
        ExpectedRevenue = 44_784m,
        TransferCost = 960m,
        ExpectedNetBenefit = 26_806m,
        PriorityScore = 296m,
    };

    private static StoreSkuPosition Position(int id, string name, string region, int onHand, decimal demand, int stockoutDays = 0) => new()
    {
        AsOfDate = new DateTime(2026, 12, 1), StoreId = id, StoreCode = $"S{id}", StoreName = name, RegionCode = region,
        VariantId = 7, ProductId = 1, ProductCode = "AW26-ELB-0001", ProductName = "Siyah Triko Elbise", SizeCode = "36",
        RetailPrice = 2799m, OnHandQty = onHand, AvgDailyDemand = demand, StockoutDays14 = stockoutDays,
    };

    [Fact]
    public void Template_explanation_contains_the_key_facts()
    {
        var text = TemplateTransferExplainer.Explain(Draft);

        Assert.Contains("Ankara Kızılay", text);
        Assert.Contains("İstanbul Kadıköy", text);
        Assert.Contains("16 adet", text);
        Assert.Contains("44.784 TL", text);   // Turkish thousands separator
        Assert.Contains("14 gününde stok yok", text);
    }

    [Fact]
    public void Llm_prompt_facts_include_every_number_the_model_may_use()
    {
        var facts = LlmTransferExplainer.BuildFacts(Draft);

        foreach (var expected in new[] { "Siyah Triko Elbise", "beden 36", "Ankara Kızılay", "İstanbul Kadıköy",
                                         "16 adet", "44.784 TL", "960 TL", "26.806 TL", "bölgeler arası", "stoksuz gün: 14" })
            Assert.Contains(expected, facts);
    }

    [Fact]
    public void System_prompt_forbids_inventing_numbers() =>
        Assert.Contains("uydurma", LlmTransferExplainer.SystemPrompt);
}
