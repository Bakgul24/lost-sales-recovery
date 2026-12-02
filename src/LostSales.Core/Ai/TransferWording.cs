using System.Globalization;
using LostSales.Core.Domain;
using LostSales.Core.Planning;

namespace LostSales.Core.Ai;

/// <summary>
/// Plain-Turkish building blocks for transfer explanations, shared by the template and the LLM prompt so both
/// describe the same facts the same way. Written for a store manager reading on the shop floor:
/// demand per week or month (never "0,1 per day"), the product type instead of a bare "adet",
/// the unit price behind the revenue figure, and a time window for the expected sale.
/// </summary>
public static class TransferWording
{
    private static readonly CultureInfo Tr = CultureInfo.GetCultureInfo("tr-TR");

    /// <summary>"mont", "elbise", "pantolon"... taken from the product name's last word (the category).</summary>
    public static string ProductNoun(string productName)
    {
        var last = productName.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).LastOrDefault();
        return string.IsNullOrEmpty(last) ? "ürün" : last.ToLower(Tr);
    }

    /// <summary>"14 gündür stokta yok" / "son 14 günde 9 gün stokta yoktu" / "sadece 1 adet kaldı".</summary>
    public static string ShortagePhrase(StoreSkuPosition to) => to switch
    {
        { OnHandQty: > 0 } => $"bu üründen sadece {to.OnHandQty} adet kaldı",
        { StockoutDays14: >= 14 } => "bu ürün 14 gündür stokta yok",
        { StockoutDays14: > 0 } => $"bu ürün son 14 günde {to.StockoutDays14} gün stokta yoktu",
        _ => "bu ürünün stoğu bitti",
    };

    /// <summary>Normal selling pace in human units: "haftada 3 adet", "haftada 1,5 adet", "ayda yaklaşık 3 adet".</summary>
    public static string DemandPhrase(StoreSkuPosition p)
    {
        var weekly = p.WeeklyDemand;
        if (weekly >= 1) return $"haftada {weekly.ToString(weekly >= 10 ? "0" : "0.#", Tr)} adet";
        var monthly = Math.Max(1, (int)Math.Round(p.AvgDailyDemand * 30m));
        return $"ayda yaklaşık {monthly} adet";
    }

    /// <summary>Why the donor can spare it: "son haftalarda hiç satılmamış" or "mevcut satış hızıyla 9 hafta yeter".</summary>
    public static string DonorPhrase(StoreSkuPosition from) => from.WeeksOfCover switch
    {
        null => "son haftalarda hiç satılmamış",
        > 52 => "mevcut satış hızıyla bir yıldan uzun yeter",
        { } w => $"mevcut satış hızıyla {w.ToString("0", Tr)} hafta yeter",
    };

    public static string Weeks(TransferRecommendationDraft d) => d.SellWindowWeeks.ToString("0.#", Tr);
}
