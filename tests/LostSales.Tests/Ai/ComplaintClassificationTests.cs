using LostSales.Core.Ai;
using LostSales.Infrastructure.Ai;

namespace LostSales.Tests.Ai;

public class ComplaintClassificationTests
{
    [Theory]
    [InlineData("""{"category": "SIZE_UNAVAILABLE", "product": "Siyah Triko Elbise", "size": "36"}""", "SIZE_UNAVAILABLE", "Siyah Triko Elbise", "36")]
    [InlineData("""Tabii! {"category":"gift_card","product":null,"size":null} umarım yardımcı olur""", "GIFT_CARD", null, null)]
    [InlineData("```json\n{\"category\": \"DELIVERY\", \"product\": \"null\", \"size\": \"\"}\n```", "DELIVERY", null, null)]
    public void Llm_output_is_parsed_tolerantly(string raw, string category, string? product, string? size)
    {
        var result = LlmComplaintClassifier.Parse(raw);

        Assert.NotNull(result);
        Assert.Equal(category, result.Category);
        Assert.Equal(product, result.ProductHint);
        Assert.Equal(size, result.SizeHint);
        Assert.True(result.FromLlm);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Bu şikâyet iade ile ilgili.")]
    [InlineData("""{"category": "MADE_UP_CATEGORY"}""")]
    [InlineData("""{"category": "RETURN" """)]
    public void Invalid_llm_output_returns_null_so_the_fallback_is_used(string raw) =>
        Assert.Null(LlmComplaintClassifier.Parse(raw));

    [Theory]
    [InlineData("Ankara Kızılay mağazasına gittim, 36 beden yokmuş.", ComplaintCategory.SizeUnavailable, "36")]
    [InlineData("Her hafta uğruyorum, Siyah Triko Elbise 42 beden bir türlü gelmiyor.", ComplaintCategory.SizeUnavailable, "42")]
    [InlineData("Hediye kartımı kasada kullanmak istedim, bakiyesi sıfır görünüyor.", ComplaintCategory.GiftCard, null)]
    [InlineData("İade ettiğim ürünün ücreti 15 gündür kartıma yatmadı.", ComplaintCategory.Return, null)]
    [InlineData("Online siparişte yanlış beden gönderildi.", ComplaintCategory.Delivery, null)]
    [InlineData("Aldığım gömlek ilk yıkamada çekti.", ComplaintCategory.Quality, null)]
    [InlineData("Aldığım gömlek ilk yıkamada çekti, iade almıyorlar.", ComplaintCategory.Quality, null)]
    [InlineData("Doğum günü indirimim hesabıma tanımlanmadı.", ComplaintCategory.Loyalty, null)]
    [InlineData("Mağaza çalışanları çok ilgiliydi, teşekkürler.", ComplaintCategory.Other, null)]
    public async Task Keyword_classifier_handles_common_complaints(string text, string category, string? size)
    {
        var result = await new KeywordComplaintClassifier().ClassifyAsync(text);

        Assert.Equal(category, result.Category);
        Assert.Equal(size, result.SizeHint);
        Assert.False(result.FromLlm);
    }

    [Fact]
    public void Lost_demand_categories_are_identified()
    {
        Assert.True(ComplaintCategory.IsLostDemand(ComplaintCategory.SizeUnavailable));
        Assert.True(ComplaintCategory.IsLostDemand(ComplaintCategory.Stockout));
        Assert.False(ComplaintCategory.IsLostDemand(ComplaintCategory.GiftCard));
    }
}
