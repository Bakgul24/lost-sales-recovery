using System.Globalization;
using LostSales.Core.Ai;
using LostSales.Core.Planning;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace LostSales.Infrastructure.Ai;

/// <summary>
/// Asks the LLM to turn the planner's numbers into a short plain-Turkish explanation a store manager can
/// approve with confidence. All figures come from the planner; the model only writes, it never decides.
/// </summary>
public sealed class LlmTransferExplainer(IChatClient chat, AiOptions options, ILogger<LlmTransferExplainer> logger)
    : ITransferExplainer
{
    internal const string SystemPrompt = """
        Sen bir moda perakende zincirinde stok planlama asistanısın.
        Görevin: mağazalar arası transfer önerisini, onaylayacak mağaza müdürü için 2-3 cümlede Türkçe açıklamak.

        Kurallar:
        - SADECE verilen rakam ve ifadeleri kullan. Yeni rakam, yüzde veya hesap uydurma.
        - Sıra: önce sorun (alıcı mağazada ne kadar süredir stok yok, normalde ne kadar satıyor),
          sonra neden verici mağaza (kaç adet var, neden fazla), sonra kazanç.
        - Talebi verilen haftalık/aylık ifadeyle söyle; "günlük 0,1 adet" gibi günlük ondalık sayı yazma.
        - Gönderilecek miktarı ürün türüyle söyle ("1 mont gönderilirse"), tek başına "1 adet transfer" yazma.
        - Satış tutarını tahmin olarak ve süresiyle ver ("önümüzdeki 3 haftada tahminen ... TL satış"),
          yanında adet fiyatını belirt. "Kurtarılır" gibi kesin ifadeler kullanma.
        - Net katkıyı "ürün ve taşıma maliyeti düşülünce kâra katkısı" diye açıkla; ciro ile karıştırma.
        - Para birimini "TL" yaz, binlik ayırıcı nokta olsun (örn. 12.500 TL).
        - Sade ve profesyonel ol. Emoji, madde işareti, başlık kullanma.
        - En fazla 70 kelime.
        """;

    private static readonly CultureInfo Tr = CultureInfo.GetCultureInfo("tr-TR");

    public async Task<string> ExplainAsync(TransferRecommendationDraft d, CancellationToken ct = default)
    {
        try
        {
            var response = await chat.GetResponseAsync(
                [new ChatMessage(ChatRole.System, SystemPrompt), new ChatMessage(ChatRole.User, BuildFacts(d))],
                new ChatOptions
                {
                    MaxOutputTokens = options.MaxOutputTokens,
                    Temperature = 0.3f,
                    AdditionalProperties = new() { [MeteredChatClient.FeatureKey] = "TRANSFER_REASONING" },
                }, ct);

            var text = response.Text.Trim();
            return string.IsNullOrWhiteSpace(text) ? TemplateTransferExplainer.Explain(d) : text;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "LLM explanation failed, falling back to template");
            return TemplateTransferExplainer.Explain(d);
        }
    }

    internal static string BuildFacts(TransferRecommendationDraft d) => string.Create(Tr, $"""
        Ürün: {d.To.ProductName} ({d.To.ProductCode}), beden {d.To.SizeCode}, ürün türü: {TransferWording.ProductNoun(d.To.ProductName)}, adet fiyatı {d.To.RetailPrice:N0} TL
        Alıcı mağaza: {d.To.StoreName} | durum: {TransferWording.ShortagePhrase(d.To)} | normal satış: {TransferWording.DemandPhrase(d.To)}
        Verici mağaza: {d.From.StoreName} | stok {d.From.OnHandQty} adet | {TransferWording.DonorPhrase(d.From)}
        Önerilen transfer: {d.Qty} {TransferWording.ProductNoun(d.To.ProductName)} ({(d.IsCrossRegion ? "bölgeler arası" : "aynı bölge içi")})
        Satış süresi: önümüzdeki {TransferWording.Weeks(d)} hafta
        Tahmini satış: {d.ExpectedRevenue:N0} TL | taşıma maliyeti: {d.TransferCost:N0} TL | ürün ve taşıma maliyeti düşülünce kâra katkı: {d.ExpectedNetBenefit:N0} TL
        """);
}
