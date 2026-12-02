namespace LostSales.DataGenerator.Seed;

public sealed record RegionDef(string Code, string Name, double[] TrueSizeCurve);

public sealed record StoreDef(
    string Code, string Name, string City, string RegionCode, string Type,
    int AreaSqm, decimal Lat, decimal Lon, double Traffic, DateOnly OpenedOn);

public sealed record CategoryDef(string Code, string Name, decimal MinPrice, decimal MaxPrice, string[] Styles);

/// <summary>
/// Fictional reference data. Store names are generic "City District" labels.
///
/// Hidden scenario #1 (systemic): HQ allocates every store with the same size curve (<see cref="HqSizeCurve"/>),
/// while real demand skews to larger sizes in Central Anatolia, the South-East and the Gulf.
/// </summary>
public static class ReferenceData
{
    public static readonly string[] Sizes = ["34", "36", "38", "40", "42"];

    /// <summary>Shared password of the demo accounts (shown on the login page; stored only as a PBKDF2 hash).</summary>
    public const string DemoPassword = "Demo2026!";

    /// <summary>Size curve HQ uses for allocation and replenishment - identical for all stores.</summary>
    public static readonly double[] HqSizeCurve = [0.10, 0.25, 0.30, 0.22, 0.13];

    public static readonly RegionDef[] Regions =
    [
        new("MAR", "Marmara",              [0.14, 0.30, 0.30, 0.17, 0.09]),
        new("EGE", "Ege",                  [0.11, 0.26, 0.31, 0.21, 0.11]),
        new("ICA", "İç Anadolu",           [0.06, 0.17, 0.28, 0.28, 0.21]),
        new("AKD", "Akdeniz",              [0.08, 0.20, 0.29, 0.26, 0.17]),
        new("KAR", "Karadeniz",            [0.07, 0.19, 0.29, 0.27, 0.18]),
        new("GDA", "Güneydoğu Anadolu",    [0.06, 0.16, 0.28, 0.29, 0.21]),
        new("GCC", "Körfez",               [0.05, 0.14, 0.26, 0.30, 0.25]),
        new("ONL", "Online",               [0.10, 0.25, 0.30, 0.22, 0.13]),
    ];

    public static readonly StoreDef[] Stores =
    [
        new("IST01", "İstanbul Nişantaşı",    "İstanbul",  "MAR", "Street", 420, 41.0522m, 28.9946m, 1.6, new(2012, 3, 1)),
        new("IST02", "İstanbul Kadıköy",      "İstanbul",  "MAR", "Street", 380, 40.9909m, 29.0270m, 1.4, new(2010, 9, 1)),
        new("IST03", "İstanbul Bağdat Caddesi","İstanbul", "MAR", "Street", 450, 40.9640m, 29.0630m, 1.5, new(2011, 4, 1)),
        new("IST04", "İstanbul Levent",       "İstanbul",  "MAR", "Mall",   350, 41.0790m, 29.0110m, 1.3, new(2014, 10, 1)),
        new("IST05", "İstanbul Ataşehir",     "İstanbul",  "MAR", "Mall",   300, 40.9923m, 29.1244m, 1.1, new(2016, 5, 1)),
        new("BUR01", "Bursa Nilüfer",         "Bursa",     "MAR", "Mall",   280, 40.2140m, 28.9790m, 0.9, new(2015, 2, 1)),
        new("IZM01", "İzmir Alsancak",        "İzmir",     "EGE", "Street", 360, 38.4370m, 27.1430m, 1.2, new(2012, 6, 1)),
        new("IZM02", "İzmir Karşıyaka",       "İzmir",     "EGE", "Mall",   260, 38.4610m, 27.1100m, 0.9, new(2017, 3, 1)),
        new("DEN01", "Denizli Merkez",        "Denizli",   "EGE", "Mall",   220, 37.7765m, 29.0864m, 0.6, new(2019, 9, 1)),
        new("ANK01", "Ankara Kızılay",        "Ankara",    "ICA", "Street", 400, 39.9208m, 32.8541m, 1.4, new(2011, 11, 1)),
        new("ANK02", "Ankara Çankaya",        "Ankara",    "ICA", "Mall",   340, 39.9030m, 32.8600m, 1.2, new(2013, 4, 1)),
        new("KON01", "Konya Selçuklu",        "Konya",     "ICA", "Mall",   300, 37.8746m, 32.4932m, 0.9, new(2016, 8, 1)),
        new("KAY01", "Kayseri Kocasinan",     "Kayseri",   "ICA", "Mall",   280, 38.7312m, 35.4787m, 0.8, new(2017, 5, 1)),
        new("ESK01", "Eskişehir Tepebaşı",    "Eskişehir", "ICA", "Mall",   260, 39.7767m, 30.5206m, 0.7, new(2018, 3, 1)),
        new("NIG01", "Niğde Merkez",          "Niğde",     "ICA", "Mall",   320, 37.9667m, 34.6833m, 0.5, new(2025, 9, 1)),
        new("AKS01", "Aksaray Merkez",        "Aksaray",   "ICA", "Mall",   320, 38.3687m, 34.0370m, 0.5, new(2025, 10, 1)),
        new("KIR01", "Kırıkkale Merkez",      "Kırıkkale", "ICA", "Mall",   300, 39.8468m, 33.5153m, 0.5, new(2025, 11, 1)),
        new("ANT01", "Antalya Muratpaşa",     "Antalya",   "AKD", "Mall",   340, 36.8969m, 30.7133m, 1.0, new(2014, 4, 1)),
        new("ADA01", "Adana Seyhan",          "Adana",     "AKD", "Mall",   300, 37.0000m, 35.3213m, 0.9, new(2015, 10, 1)),
        new("MER01", "Mersin Yenişehir",      "Mersin",    "AKD", "Mall",   280, 36.8121m, 34.6415m, 0.7, new(2018, 6, 1)),
        new("OSM01", "Osmaniye Merkez",       "Osmaniye",  "AKD", "Mall",   300, 37.0742m, 36.2464m, 0.5, new(2025, 12, 1)),
        new("TRB01", "Trabzon Ortahisar",     "Trabzon",   "KAR", "Mall",   260, 41.0027m, 39.7168m, 0.7, new(2016, 9, 1)),
        new("SAM01", "Samsun Atakum",         "Samsun",    "KAR", "Mall",   260, 41.3300m, 36.2700m, 0.6, new(2017, 11, 1)),
        new("GAZ01", "Gaziantep Şehitkamil",  "Gaziantep", "GDA", "Mall",   320, 37.0662m, 37.3833m, 0.9, new(2016, 2, 1)),
        new("DXB01", "Dubai Downtown",        "Dubai",     "GCC", "Mall",   380, 25.1972m, 55.2744m, 1.1, new(2019, 2, 1)),
        new("RUH01", "Riyadh Olaya",          "Riyadh",    "GCC", "Mall",   360, 24.6900m, 46.6850m, 1.0, new(2020, 10, 1)),
        new("DOH01", "Doha West Bay",         "Doha",      "GCC", "Mall",   320, 25.3200m, 51.5300m, 0.8, new(2021, 5, 1)),
        new("WEB01", "Online Mağaza",         "İstanbul",  "ONL", "Online", 0,   41.0082m, 28.9784m, 3.2, new(2014, 1, 1)),
    ];

    public static readonly CategoryDef[] Categories =
    [
        new("ELB", "Elbise",  1899, 4999, ["Kruvaze Yaka", "Triko", "Saten", "Midi", "Gömlek Yaka", "Kloş", "Kalem"]),
        new("TRK", "Triko",   1299, 2999, ["Balıkçı Yaka", "V Yaka", "Örgü Desenli", "Oversize", "Crop"]),
        new("PNT", "Pantolon",1199, 2799, ["Palazzo", "Kumaş", "Yüksek Bel", "Havuç", "Bol Paça"]),
        new("GML", "Gömlek",   999, 2299, ["Poplin", "Saten", "Oversize", "Klasik", "Keten Karışımlı"]),
        new("CKT", "Ceket",   2499, 6999, ["Blazer", "Deri", "Tüvit", "Kruvaze", "Oversize"]),
        new("ETK", "Etek",     999, 2499, ["Pileli", "Midi", "Mini", "Kalem", "Saten"]),
        new("BLZ", "Bluz",     899, 1999, ["Fırfırlı", "Bağlamalı", "Dökümlü", "Dantel Detaylı"]),
        new("MNT", "Mont",    3499, 8999, ["Kaban", "Trençkot", "Puf", "Yün Karışımlı"]),
    ];

    public static readonly string[] Colors =
        ["Siyah", "Ekru", "Bej", "Lacivert", "Bordo", "Haki", "Kahverengi", "Gri", "Antrasit", "Pudra", "Vizon", "Zümrüt"];

    public static readonly string[] Brands = ["Signature", "Urban", "Essentials"];

    public static readonly string[] FirstNames =
        ["Ayşe", "Fatma", "Zeynep", "Elif", "Merve", "Selin", "Ece", "Deniz", "Burcu", "Ceren", "Esra", "Gizem",
         "Pınar", "Seda", "Derya", "Melis", "İrem", "Büşra", "Gamze", "Ebru", "Aslı", "Nazlı", "Tuğba", "Hande",
         "Leyla", "Nur", "Sibel", "Yasemin", "Damla", "Ezgi", "Mehmet", "Ahmet", "Can", "Emre", "Burak"];

    public static readonly string[] LastNames =
        ["Yılmaz", "Kaya", "Demir", "Şahin", "Çelik", "Yıldız", "Yıldırım", "Öztürk", "Aydın", "Özdemir", "Arslan",
         "Doğan", "Kılıç", "Aslan", "Çetin", "Kara", "Koç", "Kurt", "Özkan", "Şimşek", "Polat", "Erdoğan", "Tekin"];

    /// <summary>Things customers search for that the assortment doesn't carry (zero-result searches).</summary>
    public static readonly (string Query, int Weight)[] DemandGapQueries =
    [
        ("keten takım", 30), ("kargo pantolon", 26), ("saten etek bordo", 18), ("tesettür elbise", 22),
        ("büyük beden ceket", 20), ("deri pantolon", 15), ("abiye uzun", 14), ("çizgili gömlek", 9),
        ("denim ceket", 12), ("kaşmir hırka", 11), ("pelerin", 6), ("şort", 5),
    ];
}
