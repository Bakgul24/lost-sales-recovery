using System.Globalization;
using LostSales.Core.Planning;
using static LostSales.Core.Ai.TransferWording;

namespace LostSales.Core.Ai;

/// <summary>Deterministic, zero-cost explanation. Used beyond the LLM budget and as a fallback.</summary>
/// <example>
/// İzmir Karşıyaka mağazasında bu ürün 14 gündür stokta yok; normalde ayda yaklaşık 3 adet satıyor.
/// Adana Seyhan mağazasında 2 adet var ve son haftalarda hiç satılmamış.
/// 1 mont gönderilirse önümüzdeki 3 haftada tahminen 7.199 TL satış getirir (adet fiyatı 7.199 TL);
/// ürün ve 60 TL taşıma maliyeti düşülünce kâra katkısı 4.403 TL.
/// </example>
public sealed class TemplateTransferExplainer : ITransferExplainer
{
    private static readonly CultureInfo Tr = CultureInfo.GetCultureInfo("tr-TR");

    public Task<string> ExplainAsync(TransferRecommendationDraft d, CancellationToken ct = default) =>
        Task.FromResult(Explain(d));

    public static string Explain(TransferRecommendationDraft d)
    {
        var to = d.To;
        var from = d.From;

        return string.Create(Tr,
            $"{to.StoreName} mağazasında {ShortagePhrase(to)}; normalde {DemandPhrase(to)} satıyor. " +
            $"{from.StoreName} mağazasında {from.OnHandQty} adet var ve {DonorPhrase(from)}. " +
            $"{d.Qty} {ProductNoun(to.ProductName)} gönderilirse önümüzdeki {Weeks(d)} haftada tahminen {d.ExpectedRevenue:N0} TL satış getirir " +
            $"(adet fiyatı {to.RetailPrice:N0} TL); ürün ve {d.TransferCost:N0} TL taşıma maliyeti düşülünce kâra katkısı {d.ExpectedNetBenefit:N0} TL.");
    }
}
