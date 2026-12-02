using LostSales.Core.Planning;

namespace LostSales.Core.Ai;

/// <summary>Writes a short, manager-friendly explanation of why a transfer makes sense.</summary>
public interface ITransferExplainer
{
    Task<string> ExplainAsync(TransferRecommendationDraft draft, CancellationToken ct = default);
}

/// <summary>Reads a free-text customer complaint and extracts category, product and size.</summary>
public interface IComplaintClassifier
{
    Task<ComplaintClassification> ClassifyAsync(string complaintText, CancellationToken ct = default);
}

public static class ComplaintCategory
{
    public const string SizeUnavailable = "SIZE_UNAVAILABLE";
    public const string Stockout = "STOCKOUT";
    public const string Return = "RETURN";
    public const string GiftCard = "GIFT_CARD";
    public const string Quality = "QUALITY";
    public const string Delivery = "DELIVERY";
    public const string Loyalty = "LOYALTY";
    public const string Other = "OTHER";

    public static readonly string[] All = [SizeUnavailable, Stockout, Return, GiftCard, Quality, Delivery, Loyalty, Other];

    /// <summary>Categories that represent lost demand (customer wanted to buy and couldn't).</summary>
    public static bool IsLostDemand(string category) => category is SizeUnavailable or Stockout;
}

public sealed record ComplaintClassification(string Category, string? ProductHint, string? SizeHint, bool FromLlm);
