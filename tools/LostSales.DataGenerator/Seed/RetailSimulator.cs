using System.Data;
using Dapper;
using Microsoft.Data.SqlClient;

namespace LostSales.DataGenerator.Seed;

/// <summary>
/// Day-by-day simulation of a fashion retail chain: demand, sales, stock, replenishment and online behaviour.
/// Deterministic (fixed seed) so every demo run produces the same story.
///
/// Hidden scenarios the system is expected to find:
///   1. Flat HQ size curve -> chronic 40/42 stockouts in Anatolia and the Gulf, overstock in Istanbul.
///   2. "Siyah Triko Elbise": warehouse sells out, Ankara Kızılay runs dry while Istanbul Kadıköy sits on stock.
///   3. "Bordo Deri Ceket": goes viral online in the last 3 weeks and sizes sell out.
/// </summary>
public sealed class RetailSimulator(string connectionString, int days = 120)
{
    private const double BaseRate = 0.33;
    private const double SafetyDays = 4;
    private const double SizeUnavailableConversion = 0.18;   // keep in sync with analytics.ModelParameter
    private const double CartAbandonConversion = 0.35;
    private static readonly double[] DayOfWeekFactor = [1.25, 0.80, 0.80, 0.85, 0.90, 1.05, 1.45]; // Sun..Sat

    private readonly Random _rng = new(42);
    private readonly DateOnly _end = DateOnly.FromDateTime(DateTime.Today).AddDays(-1);
    private DateOnly Start => _end.AddDays(-(days - 1));

    private sealed record ProductSim(int ProductId, string Name, int CategoryIndex, decimal Price, double Popularity, int? ReplenishStopDay);
    private sealed record VariantSim(int VariantId, ProductSim Product, int SizeIndex);
    private sealed class Cell
    {
        public required int StoreIndex;
        public required VariantSim Variant;
        public int Stock;
        public int Target;
    }

    public void Run()
    {
        using var cn = new SqlConnection(connectionString);
        cn.Open();
        cn.Execute("EXEC sp_set_session_context @key = N'IsSystem', @value = 1;");

        Console.WriteLine("Seeding reference data...");
        var regionIds = SeedRegions(cn);
        var storeIds = SeedStores(cn, regionIds);
        var products = SeedProducts(cn);
        var variants = SeedVariants(cn, products);
        var customerIds = SeedCustomers(cn, storeIds);
        SeedUsers(cn, storeIds);

        Console.WriteLine("Simulating {0} days ({1} -> {2})...", days, Start, _end);
        Simulate(cn, storeIds, variants, customerIds);
        Console.WriteLine("Done.");
    }

    // ------------------------------------------------------------------ reference data

    private static Dictionary<string, int> SeedRegions(SqlConnection cn)
    {
        foreach (var r in ReferenceData.Regions)
            cn.Execute("INSERT retail.Region (RegionCode, RegionName) VALUES (@Code, @Name)", new { r.Code, r.Name });
        return cn.Query<(string, int)>("SELECT RegionCode, RegionId FROM retail.Region").ToDictionary(x => x.Item1, x => x.Item2);
    }

    private static int[] SeedStores(SqlConnection cn, Dictionary<string, int> regionIds)
    {
        foreach (var s in ReferenceData.Stores)
            cn.Execute("""
                INSERT retail.Store (StoreCode, StoreName, City, RegionId, StoreType, AreaSqm, Latitude, Longitude, OpenedOn)
                VALUES (@Code, @Name, @City, @RegionId, @Type, @AreaSqm, @Lat, @Lon, @OpenedOn)
                """,
                new { s.Code, s.Name, s.City, RegionId = regionIds[s.RegionCode], s.Type,
                      AreaSqm = s.AreaSqm == 0 ? (int?)null : s.AreaSqm, s.Lat, s.Lon,
                      OpenedOn = s.OpenedOn.ToDateTime(TimeOnly.MinValue) });

        var byCode = cn.Query<(string, int)>("SELECT StoreCode, StoreId FROM retail.Store").ToDictionary(x => x.Item1, x => x.Item2);
        return ReferenceData.Stores.Select(s => byCode[s.Code]).ToArray();
    }

    private List<ProductSim> SeedProducts(SqlConnection cn)
    {
        var categoryIds = new int[ReferenceData.Categories.Length];
        for (var i = 0; i < ReferenceData.Categories.Length; i++)
        {
            var c = ReferenceData.Categories[i];
            categoryIds[i] = cn.ExecuteScalar<int>(
                "INSERT retail.Category (CategoryCode, CategoryName) OUTPUT INSERTED.CategoryId VALUES (@Code, @Name)",
                new { c.Code, c.Name });
        }

        int[] categoryWeights = [30, 22, 22, 18, 12, 12, 14, 10];
        var specs = new List<(string Name, int Cat, string Color, decimal Price, double Pop, int? Stop)>
        {
            // Scenario 2 hero product: warehouse sells out 25 days before the end
            ("Siyah Triko Elbise", 0, "Siyah", 2799m, 3.2, days - 25),
            // Scenario 3 viral product
            ("Bordo Deri Ceket", 4, "Bordo", 5999m, 1.4, days - 21),
        };

        var usedNames = new HashSet<string>(specs.Select(s => s.Name));
        while (specs.Count < 160)
        {
            var cat = WeightedIndex(categoryWeights);
            var def = ReferenceData.Categories[cat];
            var color = Pick(ReferenceData.Colors);
            var name = $"{color} {Pick(def.Styles)} {def.Name}";
            if (!usedNames.Add(name)) continue;

            var price = Math.Round((def.MinPrice + (decimal)_rng.NextDouble() * (def.MaxPrice - def.MinPrice)) / 100m) * 100m - 1m;
            var pop = Math.Exp(NextGaussian() * 0.8);
            int? stop = _rng.NextDouble() < 0.12 ? _rng.Next(days - 40, days - 5) : null;   // warehouse sells out
            specs.Add((name, cat, color, price, pop, stop));
        }

        var result = new List<ProductSim>();
        for (var i = 0; i < specs.Count; i++)
        {
            var s = specs[i];
            var def = ReferenceData.Categories[s.Cat];
            var id = cn.ExecuteScalar<int>("""
                INSERT retail.Product (ProductCode, ProductName, CategoryId, Brand, Season, ColorName, RetailPrice, UnitCost)
                OUTPUT INSERTED.ProductId
                VALUES (@Code, @Name, @CategoryId, @Brand, 'AW26', @Color, @Price, @Cost)
                """,
                new { Code = $"AW26-{def.Code}-{i + 1:D4}", s.Name, CategoryId = categoryIds[s.Cat],
                      Brand = ReferenceData.Brands[i % ReferenceData.Brands.Length], s.Color,
                      s.Price, Cost = Math.Round(s.Price * 0.38m, 2) });
            result.Add(new ProductSim(id, s.Name, s.Cat, s.Price, s.Pop, s.Stop));
        }
        return result;
    }

    private static List<VariantSim> SeedVariants(SqlConnection cn, List<ProductSim> products)
    {
        var table = new DataTable();
        table.Columns.Add("ProductId", typeof(int));
        table.Columns.Add("SizeCode", typeof(string));
        table.Columns.Add("SizeOrder", typeof(byte));
        table.Columns.Add("Barcode", typeof(string));
        foreach (var p in products)
            for (var s = 0; s < ReferenceData.Sizes.Length; s++)
                table.Rows.Add(p.ProductId, ReferenceData.Sizes[s], (byte)(s + 1), $"869{p.ProductId:D6}{s:D4}");
        BulkWriter.Write(cn, "retail.ProductVariant", table);

        var byKey = products.ToDictionary(p => p.ProductId);
        return cn.Query<(int VariantId, int ProductId, byte SizeOrder)>(
                "SELECT VariantId, ProductId, SizeOrder FROM retail.ProductVariant ORDER BY VariantId")
            .Select(v => new VariantSim(v.VariantId, byKey[v.ProductId], v.SizeOrder - 1))
            .ToList();
    }

    private int[] SeedCustomers(SqlConnection cn, int[] storeIds)
    {
        var table = new DataTable();
        foreach (var (name, type) in new[] {
                     ("CustomerCode", typeof(string)), ("FullName", typeof(string)), ("Phone", typeof(string)),
                     ("Email", typeof(string)), ("HomeStoreId", typeof(int)), ("BirthDate", typeof(DateTime)),
                     ("LoyaltyTier", typeof(string)), ("MarketingOptIn", typeof(bool)), ("CreatedOn", typeof(DateTime)) })
            table.Columns.Add(name, type);

        var trafficWeights = ReferenceData.Stores.Select(s => (int)(s.Traffic * 100)).ToArray();
        for (var i = 1; i <= 15000; i++)
        {
            var first = Pick(ReferenceData.FirstNames);
            var last = Pick(ReferenceData.LastNames);
            var tier = _rng.NextDouble() switch { < 0.70 => "Standard", < 0.92 => "Gold", _ => "Platinum" };
            table.Rows.Add(
                $"C{i:D7}", $"{first} {last}",
                $"05{_rng.Next(30, 56)}{_rng.Next(1000000, 9999999)}",
                $"{Ascii(first)}.{Ascii(last)}{i}@example.com",
                storeIds[WeightedIndex(trafficWeights)],
                new DateTime(1965, 1, 1).AddDays(_rng.Next(0, 365 * 40)),
                tier, _rng.NextDouble() < 0.62,
                new DateTime(2015, 1, 1).AddDays(_rng.Next(0, 365 * 11)));
        }
        BulkWriter.Write(cn, "retail.Customer", table);
        return cn.Query<int>("SELECT CustomerId FROM retail.Customer").ToArray();
    }

    private static void SeedUsers(SqlConnection cn, int[] storeIds)
    {
        int StoreId(string code) => storeIds[Array.FindIndex(ReferenceData.Stores, s => s.Code == code)];

        cn.Execute("""
            INSERT security.AppUser (UserName, FullName, Role) VALUES
              ('hq.admin',        N'Merkez Planlama',            'HQ'),
              ('bolge.icanadolu', N'İç Anadolu Bölge Müdürü',    'RegionalManager'),
              ('magaza.kizilay',  N'Ankara Kızılay Mağaza Müdürü','StoreManager'),
              ('magaza.kadikoy',  N'İstanbul Kadıköy Mağaza Müdürü','StoreManager');
            """);
        var ids = cn.Query<(string, int)>("SELECT UserName, UserId FROM security.AppUser").ToDictionary(x => x.Item1, x => x.Item2);

        foreach (var s in ReferenceData.Stores.Where(s => s.RegionCode == "ICA"))
            cn.Execute("INSERT security.UserStoreAccess VALUES (@u, @s)", new { u = ids["bolge.icanadolu"], s = StoreId(s.Code) });
        cn.Execute("INSERT security.UserStoreAccess VALUES (@u, @s)", new { u = ids["magaza.kizilay"], s = StoreId("ANK01") });
        cn.Execute("INSERT security.UserStoreAccess VALUES (@u, @s)", new { u = ids["magaza.kadikoy"], s = StoreId("IST02") });
    }

    // ------------------------------------------------------------------ simulation

    private void Simulate(SqlConnection cn, int[] storeIds, List<VariantSim> variants, int[] customerIds)
    {
        var stores = ReferenceData.Stores;
        var regionCurve = ReferenceData.Regions.ToDictionary(r => r.Code, r => r.TrueSizeCurve);
        var onlineIndex = Array.FindIndex(stores, s => s.Type == "Online");
        var kizilay = Array.FindIndex(stores, s => s.Code == "ANK01");
        var kadikoy = Array.FindIndex(stores, s => s.Code == "IST02");
        const string hero = "Siyah Triko Elbise", viral = "Bordo Deri Ceket";

        // Assortment: which store carries which product
        var cells = new List<Cell>();
        foreach (var (store, si) in stores.Select((s, i) => (s, i)))
        {
            var carryProb = 0.45 + 0.30 * Math.Min(store.Traffic, 1.6) / 1.6;
            var carried = variants.Select(v => v.Product).Distinct()
                .Where(p => si == onlineIndex || p.Name is hero or viral || _rng.NextDouble() < carryProb)
                .Select(p => p.ProductId).ToHashSet();

            foreach (var v in variants.Where(v => carried.Contains(v.Product.ProductId)))
            {
                // HQ forecast uses the flat size curve; target covers the replenishment cycle plus a safety buffer
                var hqDemand = BaseRate * store.Traffic * v.Product.Popularity * ReferenceData.HqSizeCurve[v.SizeIndex];
                var target = Math.Max(1, (int)Math.Round(hqDemand * (ReplenishCycle(store) + SafetyDays)));
                var stock = target + _rng.Next(0, 3);
                if (si == kadikoy && v.Product.Name == hero) stock += 18;          // scenario 2: over-allocated
                cells.Add(new Cell { StoreIndex = si, Variant = v, Stock = stock, Target = target });
            }
        }
        Console.WriteLine("  {0:N0} store x SKU combinations", cells.Count);

        var inventory = NewInventoryTable();
        var sales = NewSalesTable();
        var sizeClicks = NewTable(("OccurredAt", typeof(DateTime)), ("SessionId", typeof(string)), ("CustomerId", typeof(int)),
                                  ("VariantId", typeof(int)), ("NotifyMeRequested", typeof(bool)));
        var carts = NewTable(("AbandonedAt", typeof(DateTime)), ("SessionId", typeof(string)), ("CustomerId", typeof(int)),
                             ("VariantId", typeof(int)), ("Qty", typeof(int)), ("Reason", typeof(string)));
        var truth = NewTable(("SaleDate", typeof(DateTime)), ("StoreId", typeof(int)), ("VariantId", typeof(int)), ("LostUnits", typeof(int)));
        var unmetForComplaints = new List<(DateOnly Day, int StoreIndex, VariantSim Variant)>();
        long receipt = 0;

        // Opening snapshot (day -1) so the first simulated day has an opening stock
        foreach (var c in cells) inventory.Rows.Add(Start.AddDays(-1).ToDateTime(TimeOnly.MinValue), storeIds[c.StoreIndex], c.Variant.VariantId, c.Stock);

        for (var d = 0; d < days; d++)
        {
            var day = Start.AddDays(d);
            var dayDt = day.ToDateTime(TimeOnly.MinValue);
            var dow = DayOfWeekFactor[(int)day.DayOfWeek];

            foreach (var c in cells)
            {
                var store = stores[c.StoreIndex];
                var v = c.Variant;
                var p = v.Product;

                // Replenishment: weekly top-up to the HQ target (Gulf every 14 days), unless the warehouse is out
                if ((d + c.StoreIndex) % ReplenishCycle(store) == 0 && (p.ReplenishStopDay is null || d < p.ReplenishStopDay))
                    c.Stock = Math.Max(c.Stock, c.Target);

                var mult = 1.0;
                if (p.Name == hero && c.StoreIndex == kizilay) mult = 2.2;
                if (p.Name == hero && c.StoreIndex == kadikoy) mult = 0.25;
                if (p.Name == viral && d >= days - 21) mult = c.StoreIndex == onlineIndex ? 6.0 : 1.8;

                var lambda = BaseRate * store.Traffic * p.Popularity * regionCurve[store.RegionCode][v.SizeIndex] * dow * mult;
                var demand = Poisson(lambda);
                var sold = Math.Min(demand, c.Stock);
                var unmet = demand - sold;
                c.Stock -= sold;

                if (sold > 0)
                {
                    int? customer = _rng.NextDouble() < 0.4 ? customerIds[_rng.Next(customerIds.Length)] : null;
                    var discount = _rng.NextDouble() < 0.15 ? 0.8m : 1m;
                    sales.Rows.Add($"R{++receipt:D9}", dayDt, storeIds[c.StoreIndex], v.VariantId,
                                   (object?)customer ?? DBNull.Value, c.StoreIndex == onlineIndex ? "ECOM" : "POS",
                                   sold, sold * p.Price * discount);
                }

                if (unmet > 0)
                {
                    truth.Rows.Add(dayDt, storeIds[c.StoreIndex], v.VariantId, unmet);
                    if (c.StoreIndex == onlineIndex)
                    {
                        // Unmet online demand shows up as size-unavailable clicks (80%) and OOS cart abandonment (20%)
                        var clicks = (int)Math.Round(unmet * 0.8 / SizeUnavailableConversion);
                        for (var k = 0; k < clicks; k++)
                            sizeClicks.Rows.Add(RandomTime(dayDt), Session(), OptionalCustomer(customerIds, 0.3), v.VariantId, _rng.NextDouble() < 0.25);
                        var cartCount = (int)Math.Round(unmet * 0.2 / CartAbandonConversion);
                        for (var k = 0; k < cartCount; k++)
                            carts.Rows.Add(RandomTime(dayDt), Session(), OptionalCustomer(customerIds, 0.6), v.VariantId, 1, "OUT_OF_STOCK_AT_CHECKOUT");
                    }
                    else if (_rng.NextDouble() < 0.02)
                    {
                        unmetForComplaints.Add((day, c.StoreIndex, v));
                    }
                }

                inventory.Rows.Add(dayDt, storeIds[c.StoreIndex], v.VariantId, c.Stock);
            }

            // Background noise: ordinary abandoned carts
            for (var k = 0; k < 25; k++)
            {
                var v = variants[_rng.Next(variants.Count)];
                carts.Rows.Add(RandomTime(dayDt), Session(), OptionalCustomer(customerIds, 0.5), v.VariantId, 1, "UNKNOWN");
            }

            if (inventory.Rows.Count > 250_000) { BulkWriter.Write(cn, "retail.InventoryDaily", inventory); inventory.Clear(); }
            if (sales.Rows.Count > 100_000) { BulkWriter.Write(cn, "retail.SalesLine", sales); sales.Clear(); }
            if (d % 20 == 0) Console.WriteLine("  day {0}/{1}", d + 1, days);
        }

        BulkWriter.Write(cn, "retail.InventoryDaily", inventory);
        BulkWriter.Write(cn, "retail.SalesLine", sales);
        BulkWriter.Write(cn, "ecom.SizeUnavailableEvent", sizeClicks);
        BulkWriter.Write(cn, "ecom.CartAbandonment", carts);

        cn.Execute("""
            IF SCHEMA_ID('sim') IS NULL EXEC('CREATE SCHEMA sim');
            DROP TABLE IF EXISTS sim.GroundTruthLostDemand;
            CREATE TABLE sim.GroundTruthLostDemand (SaleDate DATE, StoreId INT, VariantId INT, LostUnits INT);
            """);
        BulkWriter.Write(cn, "sim.GroundTruthLostDemand", truth);

        SeedSearches(cn, variants);
        SeedComplaints(cn, storeIds, customerIds, unmetForComplaints);
    }

    private void SeedSearches(SqlConnection cn, List<VariantSim> variants)
    {
        var table = NewTable(("OccurredAt", typeof(DateTime)), ("SessionId", typeof(string)), ("CustomerId", typeof(int)),
                             ("QueryText", typeof(string)), ("ResultCount", typeof(int)), ("MatchedProductId", typeof(int)));
        var gapWeights = ReferenceData.DemandGapQueries.Select(q => q.Weight).ToArray();
        var products = variants.Select(v => v.Product).Distinct().ToList();

        for (var d = 0; d < days; d++)
        {
            var dayDt = Start.AddDays(d).ToDateTime(TimeOnly.MinValue);
            for (var k = 0; k < 40 + d / 3; k++)   // demand gaps grow over time
            {
                var q = ReferenceData.DemandGapQueries[WeightedIndex(gapWeights)].Query;
                table.Rows.Add(RandomTime(dayDt), Session(), DBNull.Value, q, 0, DBNull.Value);
            }
            for (var k = 0; k < 120; k++)
            {
                var p = products[_rng.Next(products.Count)];
                var query = p.Name.Split(' ')[^1].ToLowerInvariant() + " " + p.Name.Split(' ')[0].ToLowerInvariant();
                table.Rows.Add(RandomTime(dayDt), Session(), DBNull.Value, query, _rng.Next(3, 40), p.ProductId);
            }
        }
        BulkWriter.Write(cn, "ecom.SearchEvent", table);
    }

    private void SeedComplaints(SqlConnection cn, int[] storeIds, int[] customerIds,
                                List<(DateOnly Day, int StoreIndex, VariantSim Variant)> unmet)
    {
        string[] sizeTemplates =
        [
            "{0} mağazasına {1} için gittim, {2} beden yokmuş. İki haftadır bekliyorum hâlâ gelmedi.",
            "{1} ürününü çok beğendim ama {2} bedeni {0} mağazasında bulamadım. Başka mağazadan getirtmek mümkün mü?",
            "{0} mağazasındaki çalışan {1} için {2} bedenin depoda da kalmadığını söyledi. Gelince haber verir misiniz?",
            "Her hafta {0} mağazasına uğruyorum, {1} {2} beden bir türlü gelmiyor. Büyük bedenleri neden az gönderiyorsunuz?",
        ];
        string[] otherTemplates =
        [
            "Hediye kartımı kasada kullanmak istedim, bakiyesi sıfır görünüyor.",
            "İade ettiğim ürünün ücreti 15 gündür kartıma yatmadı.",
            "Siparişim 10 gündür kargoya verilmedi, müşteri hizmetlerine ulaşamıyorum.",
            "Aldığım gömlek ilk yıkamada çekti, iade almıyorlar.",
            "Doğum günü indirimim hesabıma tanımlanmadı.",
            "Online siparişte yanlış beden gönderildi.",
        ];

        var table = NewTable(("ReceivedAt", typeof(DateTime)), ("Source", typeof(string)), ("CustomerId", typeof(int)),
                             ("StoreId", typeof(int)), ("Body", typeof(string)));
        string[] sources = ["CallCenter", "Web", "Social"];

        // Sample across the whole period, not just the first days
        foreach (var u in unmet.OrderBy(_ => _rng.Next()).Take(260))
        {
            var text = string.Format(Pick(sizeTemplates), ReferenceData.Stores[u.StoreIndex].Name, u.Variant.Product.Name,
                                     ReferenceData.Sizes[u.Variant.SizeIndex]);
            table.Rows.Add(RandomTime(u.Day.AddDays(_rng.Next(0, 3)).ToDateTime(TimeOnly.MinValue)), Pick(sources),
                           customerIds[_rng.Next(customerIds.Length)], storeIds[u.StoreIndex], text);
        }
        for (var i = 0; i < 180; i++)
            table.Rows.Add(RandomTime(Start.AddDays(_rng.Next(days)).ToDateTime(TimeOnly.MinValue)), Pick(sources),
                           customerIds[_rng.Next(customerIds.Length)], DBNull.Value, Pick(otherTemplates));

        BulkWriter.Write(cn, "cx.CustomerComplaint", table);
    }

    // ------------------------------------------------------------------ helpers

    /// <summary>Days between deliveries: weekly in Türkiye, bi-weekly for the Gulf (longer lead time).</summary>
    private static int ReplenishCycle(StoreDef store) => store.RegionCode == "GCC" ? 14 : 7;

    private static DataTable NewInventoryTable() =>
        NewTable(("SnapshotDate", typeof(DateTime)), ("StoreId", typeof(int)), ("VariantId", typeof(int)), ("OnHandQty", typeof(int)));

    private static DataTable NewSalesTable() =>
        NewTable(("ReceiptNo", typeof(string)), ("SaleDate", typeof(DateTime)), ("StoreId", typeof(int)), ("VariantId", typeof(int)),
                 ("CustomerId", typeof(int)), ("Channel", typeof(string)), ("Qty", typeof(int)), ("NetAmount", typeof(decimal)));

    private static DataTable NewTable(params (string Name, Type Type)[] columns)
    {
        var t = new DataTable();
        foreach (var (name, type) in columns) t.Columns.Add(name, type);
        return t;
    }

    private int Poisson(double lambda)
    {
        if (lambda <= 0) return 0;
        var l = Math.Exp(-lambda);
        var k = 0;
        var p = 1.0;
        do { k++; p *= _rng.NextDouble(); } while (p > l);
        return k - 1;
    }

    private double NextGaussian() =>
        Math.Sqrt(-2.0 * Math.Log(1.0 - _rng.NextDouble())) * Math.Sin(2.0 * Math.PI * _rng.NextDouble());

    private int WeightedIndex(int[] weights)
    {
        var roll = _rng.Next(weights.Sum());
        for (var i = 0; i < weights.Length; i++) { roll -= weights[i]; if (roll < 0) return i; }
        return weights.Length - 1;
    }

    private T Pick<T>(T[] items) => items[_rng.Next(items.Length)];
    private DateTime RandomTime(DateTime day) => day.AddMinutes(_rng.Next(9 * 60, 22 * 60));
    private string Session() => $"s{_rng.NextInt64(1_000_000_000, 9_999_999_999)}";
    private object OptionalCustomer(int[] ids, double p) => _rng.NextDouble() < p ? ids[_rng.Next(ids.Length)] : DBNull.Value;

    private static string Ascii(string s) => s.ToLowerInvariant()
        .Replace('ç', 'c').Replace('ğ', 'g').Replace('ı', 'i').Replace('ö', 'o').Replace('ş', 's').Replace('ü', 'u').Replace('İ', 'i');
}
