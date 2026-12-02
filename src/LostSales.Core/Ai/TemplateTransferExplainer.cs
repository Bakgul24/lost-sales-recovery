using System.Globalization;
using LostSales.Core.Planning;

namespace LostSales.Core.Ai;

/// <summary>Deterministic, zero-cost explanation. Used beyond the LLM budget and as a fallback.</summary>
public sealed class TemplateTransferExplainer : ITransferExplainer
{
    private static readonly CultureInfo Tr = CultureInfo.GetCultureInfo("tr-TR");

    public Task<string> ExplainAsync(TransferRecommendationDraft d, CancellationToken ct = default) =>
        Task.FromResult(Explain(d));

    public static string Explain(TransferRecommendationDraft d)
    {
        var to = d.To;
        var from = d.From;
        var stockout = to.OnHandQty == 0
            ? $"{to.StoreName} mağazasında son 14 günün {to.StockoutDays14} gününde stok yok"
            : $"{to.StoreName} mağazasında sadece {to.OnHandQty} adet kaldı";
        var donorCover = from.WeeksOfCover is { } w ? $"{w.ToString("0", Tr)} haftalık" : "satışı durmuş";

        return string.Create(Tr,
            $"{stockout}; günlük talep {to.AvgDailyDemand:0.#} adet. " +
            $"{from.StoreName} mağazasında {from.OnHandQty} adet {donorCover} stok bekliyor. " +
            $"{d.Qty} adet transfer ile tahmini {d.ExpectedRevenue:N0} TL ciro kurtarılır " +
            $"(transfer maliyeti {d.TransferCost:N0} TL, net katkı {d.ExpectedNetBenefit:N0} TL).");
    }
}
