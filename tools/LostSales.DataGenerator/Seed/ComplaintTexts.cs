namespace LostSales.DataGenerator.Seed;

/// <summary>Free-text complaint templates shared by the historical seed and the live stream.</summary>
internal static class ComplaintTexts
{
    /// <summary>{0} = store name, {1} = product name, {2} = size.</summary>
    public static readonly string[] SizeUnavailable =
    [
        "{0} mağazasına {1} için gittim, {2} beden yokmuş. İki haftadır bekliyorum hâlâ gelmedi.",
        "{1} ürününü çok beğendim ama {2} bedeni {0} mağazasında bulamadım. Başka mağazadan getirtmek mümkün mü?",
        "{0} mağazasındaki çalışan {1} için {2} bedenin depoda da kalmadığını söyledi. Gelince haber verir misiniz?",
        "Her hafta {0} mağazasına uğruyorum, {1} {2} beden bir türlü gelmiyor. Büyük bedenleri neden az gönderiyorsunuz?",
    ];

    public static readonly string[] Other =
    [
        "Hediye kartımı kasada kullanmak istedim, bakiyesi sıfır görünüyor.",
        "İade ettiğim ürünün ücreti 15 gündür kartıma yatmadı.",
        "Siparişim 10 gündür kargoya verilmedi, müşteri hizmetlerine ulaşamıyorum.",
        "Aldığım gömlek ilk yıkamada çekti, iade almıyorlar.",
        "Doğum günü indirimim hesabıma tanımlanmadı.",
        "Online siparişte yanlış beden gönderildi.",
    ];
}
