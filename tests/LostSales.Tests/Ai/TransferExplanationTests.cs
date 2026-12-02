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

    private static StoreSkuPosition Position(int id, string name, string region, int onHand, decimal demand, int stockoutDays = 0,
                                             string product = "Siyah Triko Elbise", decimal price = 2799m) => new()
    {
        AsOfDate = new DateTime(2026, 12, 1), StoreId = id, StoreCode = $"S{id}", StoreName = name, RegionCode = region,
        VariantId = 7, ProductId = 1, ProductCode = "AW26-ELB-0001", ProductName = product, SizeCode = "36",
        RetailPrice = price, OnHandQty = onHand, AvgDailyDemand = demand, StockoutDays14 = stockoutDays,
    };

    [Fact]
    public void Template_reads_as_plain_turkish_for_a_slow_seller()
    {
        // Real case from the dashboard: one coat, a slow-selling size, a donor with no recent sales
        var draft = new TransferRecommendationDraft
        {
            From = Position(2, "Adana Seyhan", "AKD", onHand: 2, demand: 0m, product: "Zümrüt Trençkot Mont", price: 7199m),
            To = Position(1, "İzmir Karşıyaka", "EGE", onHand: 0, demand: 0.1m, stockoutDays: 14, product: "Zümrüt Trençkot Mont", price: 7199m),
            Qty = 1,
            ExpectedRevenue = 7199m,
            TransferCost = 60m,
            ExpectedNetBenefit = 4403.38m,
            PriorityScore = 72m,
        };

        Assert.Equal(
            "İzmir Karşıyaka mağazasında bu ürün 14 gündür stokta yok; normalde ayda yaklaşık 3 adet satıyor. " +
            "Adana Seyhan mağazasında 2 adet var ve son haftalarda hiç satılmamış. " +
            "1 mont gönderilirse önümüzdeki 3 haftada tahminen 7.199 TL satış getirir (adet fiyatı 7.199 TL); " +
            "ürün ve 60 TL taşıma maliyeti düşülünce kâra katkısı 4.403 TL.",
            TemplateTransferExplainer.Explain(draft));
    }

    [Fact]
    public void Template_explanation_contains_the_key_facts()
    {
        var text = TemplateTransferExplainer.Explain(Draft);

        Assert.Contains("Ankara Kızılay mağazasında bu ürün 14 gündür stokta yok", text);
        Assert.Contains("haftada 7 adet", text);
        Assert.Contains("İstanbul Kadıköy mağazasında 18 adet var", text);
        Assert.Contains("16 elbise gönderilirse", text);
        Assert.Contains("44.784 TL", text);   // Turkish thousands separator
        Assert.DoesNotContain("günlük", text);
        Assert.DoesNotContain("kurtarılır", text);
    }

    [Theory]
    [InlineData(0, 14, "bu ürün 14 gündür stokta yok")]
    [InlineData(0, 9, "bu ürün son 14 günde 9 gün stokta yoktu")]
    [InlineData(0, 0, "bu ürünün stoğu bitti")]
    [InlineData(1, 0, "bu üründen sadece 1 adet kaldı")]
    public void Shortage_phrase_matches_the_situation(int onHand, int stockoutDays, string expected) =>
        Assert.Equal(expected, TransferWording.ShortagePhrase(Position(1, "X", "MAR", onHand, 1m, stockoutDays)));

    [Theory]
    [InlineData("0.1", "ayda yaklaşık 3 adet")]
    [InlineData("0.01", "ayda yaklaşık 1 adet")]
    [InlineData("0.25", "haftada 1,8 adet")]
    [InlineData("2", "haftada 14 adet")]
    public void Demand_is_expressed_per_week_or_month(string daily, string expected) =>
        Assert.Equal(expected, TransferWording.DemandPhrase(
            Position(1, "X", "MAR", 0, decimal.Parse(daily, System.Globalization.CultureInfo.InvariantCulture))));

    [Theory]
    [InlineData("Zümrüt Trençkot Mont", "mont")]
    [InlineData("Siyah Balıkçı Yaka Triko", "triko")]
    [InlineData("", "ürün")]
    public void Product_noun_comes_from_the_category_word(string name, string expected) =>
        Assert.Equal(expected, TransferWording.ProductNoun(name));

    [Fact]
    public void Llm_prompt_facts_include_every_number_the_model_may_use()
    {
        var facts = LlmTransferExplainer.BuildFacts(Draft);

        foreach (var expected in new[] { "Siyah Triko Elbise", "beden 36", "ürün türü: elbise", "adet fiyatı 2.799 TL",
                                         "Ankara Kızılay", "İstanbul Kadıköy", "14 gündür stokta yok", "haftada 7 adet",
                                         "16 elbise", "önümüzdeki 3 hafta", "44.784 TL", "960 TL", "26.806 TL", "bölgeler arası" })
            Assert.Contains(expected, facts);
    }

    [Fact]
    public void System_prompt_forbids_inventing_numbers_and_daily_decimals()
    {
        Assert.Contains("uydurma", LlmTransferExplainer.SystemPrompt);
        Assert.Contains("günlük ondalık", LlmTransferExplainer.SystemPrompt);
    }
}
