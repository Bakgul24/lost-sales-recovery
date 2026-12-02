using System.Text.RegularExpressions;

namespace LostSales.Core.Ai;

/// <summary>
/// Rule-based baseline classifier. Used when no LLM is configured, as a fallback on LLM errors,
/// and as the baseline the LLM classifier is evaluated against.
/// </summary>
public sealed partial class KeywordComplaintClassifier : IComplaintClassifier
{
    private static readonly (string Category, string[] Keywords)[] Rules =
    [
        (ComplaintCategory.SizeUnavailable, ["beden yok", "bedeni", "bedenim", "beden bulamadım", "beden gelmiyor", "büyük beden"]),
        (ComplaintCategory.GiftCard,        ["hediye kart", "bakiye"]),
        // Quality before Return: "ilk yıkamada çekti, iade almıyorlar" is a quality problem first
        (ComplaintCategory.Quality,         ["yıkama", "çekti", "söküldü", "tüylen", "soldu", "eridi"]),
        (ComplaintCategory.Return,          ["iade", "ücreti", "para iadesi"]),
        (ComplaintCategory.Delivery,        ["kargo", "sipariş", "teslim", "yanlış beden gönder"]),
        (ComplaintCategory.Loyalty,         ["doğum günü", "indirim"]),
        (ComplaintCategory.Stockout,        ["stok", "tükendi", "kalmadı"]),
    ];

    private static readonly string[] Unavailable = ["yok", "bulamad", "gelmiyor", "gelmedi", "kalmad", "tüken"];

    public Task<ComplaintClassification> ClassifyAsync(string complaintText, CancellationToken ct = default)
    {
        var text = complaintText.ToLower(new System.Globalization.CultureInfo("tr-TR"));

        // "yanlış beden gönderildi" is a delivery problem, not missing stock
        var category = text.Contains("yanlış beden") ? ComplaintCategory.Delivery
            // "42 beden bir türlü gelmiyor": a size plus a "not available" phrase anywhere in the text
            : SizePattern().IsMatch(text) && Unavailable.Any(text.Contains) ? ComplaintCategory.SizeUnavailable
            : Rules.FirstOrDefault(r => r.Keywords.Any(text.Contains)).Category ?? ComplaintCategory.Other;

        string? size = ComplaintCategory.IsLostDemand(category) ? SizePattern().Match(text).Groups[1].Value : null;
        return Task.FromResult(new ComplaintClassification(category, null, string.IsNullOrEmpty(size) ? null : size, FromLlm: false));
    }

    [GeneratedRegex(@"\b(3[2-9]|4[0-8]|xs|s|m|l|xl)\s*beden", RegexOptions.IgnoreCase)]
    private static partial Regex SizePattern();
}
