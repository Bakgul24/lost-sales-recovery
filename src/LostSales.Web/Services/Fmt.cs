using System.Globalization;

namespace LostSales.Web.Services;

/// <summary>Turkish number formatting for the dashboard.</summary>
public static class Fmt
{
    public static readonly CultureInfo Tr = CultureInfo.GetCultureInfo("tr-TR");

    /// <summary>28.428.109 -> "28,4 Mn TL"; 33.588 -> "33,6 bin TL"; 950 -> "950 TL"</summary>
    public static string Money(decimal value) => Math.Abs(value) switch
    {
        >= 1_000_000_000 => (value / 1_000_000_000m).ToString("0.#", Tr) + " Mr TL",
        >= 1_000_000 => (value / 1_000_000m).ToString("0.#", Tr) + " Mn TL",
        >= 10_000 => (value / 1_000m).ToString("0.#", Tr) + " bin TL",
        _ => value.ToString("N0", Tr) + " TL",
    };

    public static string MoneyFull(decimal value) => value.ToString("N0", Tr) + " TL";
    public static string Int(decimal value) => value.ToString("N0", Tr);
    public static string Pct(decimal value, string format = "0.#") => "%" + value.ToString(format, Tr);
    public static string Usd(decimal value) =>
        value == 0 ? "$0" : "$" + value.ToString(value < 1 ? "0.0000" : "N2", CultureInfo.InvariantCulture);
    public static string Date(DateTime d) => d.ToString("d MMM", Tr);

    public static string SourceName(string source) => source switch
    {
        "STOCKOUT" => "Mağazada stok yok",
        "SIZE_UNAVAILABLE" => "Online: beden yok",
        "CART_ABANDON" => "Online: sepette tükendi",
        _ => source,
    };

    public static string ComplaintName(string category) => category switch
    {
        "SIZE_UNAVAILABLE" => "Beden bulunamadı",
        "STOCKOUT" => "Ürün tükendi",
        "RETURN" => "İade",
        "GIFT_CARD" => "Hediye kartı",
        "QUALITY" => "Ürün kalitesi",
        "DELIVERY" => "Kargo / teslimat",
        "LOYALTY" => "Sadakat / kampanya",
        "UNCLASSIFIED" => "Sınıflandırılmadı",
        _ => "Diğer",
    };

    public static string FeatureName(string feature) => feature switch
    {
        "TRANSFER_REASONING" => "Transfer gerekçesi",
        "COMPLAINT_CLASSIFIER" => "Şikâyet sınıflandırma",
        _ => feature,
    };

    public static string StatusName(string status) => status switch
    {
        "Pending" => "Onay bekliyor",
        "Approved" => "Onaylandı",
        "Rejected" => "Reddedildi",
        "Expired" => "Süresi doldu",
        "Executed" => "Tamamlandı",
        _ => status,
    };

    public static string RoleName(string role) => role switch
    {
        "HQ" => "Genel Merkez",
        "RegionalManager" => "Bölge Müdürü",
        "StoreManager" => "Mağaza Müdürü",
        _ => role,
    };
}
