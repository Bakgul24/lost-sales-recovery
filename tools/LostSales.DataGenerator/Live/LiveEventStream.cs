using System.Data;
using System.Globalization;
using Dapper;
using LostSales.DataGenerator.Seed;
using Microsoft.Data.SqlClient;

namespace LostSales.DataGenerator.Live;

/// <summary>
/// Plays one trading day (10:00-22:00) in real time, compressed into a few minutes, on top of the seeded history.
/// Demand per store x SKU follows the same baseline the detector learns, so the live day behaves like the past:
///   - in stock  -> a POS / e-commerce sale and a lower closing stock
///   - stock out in a store -> nothing is recorded (the invisible lost sale; sometimes a complaint follows)
///   - stock out online     -> "size unavailable" clicks and out-of-stock cart abandonments
/// Plus site searches (some with zero results) and unrelated complaints as background noise.
/// Each run appends the next business day, so running it again simulates the following day.
/// </summary>
public sealed class LiveEventStream(string connectionString, double minutes)
{
    private const double OpenHour = 10, TradingMinutes = 12 * 60;
    private static readonly double[] DayOfWeekFactor = [1.25, 0.80, 0.80, 0.85, 0.90, 1.05, 1.45]; // Sun..Sat
    private static readonly CultureInfo Tr = CultureInfo.GetCultureInfo("tr-TR");

    private sealed class Cell
    {
        public int StoreId { get; init; }
        public string StoreName { get; init; } = "";
        public bool IsOnline { get; init; }
        public int VariantId { get; init; }
        public int ProductId { get; init; }
        public string ProductName { get; init; } = "";
        public string SizeCode { get; init; } = "";
        public decimal RetailPrice { get; init; }
        public double Demand { get; init; }
        public int Stock { get; set; }
        public bool Changed { get; set; }
    }

    private Random _rng = new(1);
    private long _receipt;

    public async Task RunAsync(CancellationToken ct)
    {
        await using var cn = new SqlConnection(connectionString);
        await cn.OpenAsync(ct);
        // System identity: row-level security would otherwise hide every store's rows
        await cn.ExecuteAsync("EXEC sp_set_session_context @key = N'IsSystem', @value = 1, @read_only = 1;");

        var lastDay = await cn.ExecuteScalarAsync<DateTime?>("SELECT MAX(SnapshotDate) FROM retail.InventoryDaily")
                      ?? throw new InvalidOperationException("No inventory found. Run 'seed' first.");
        var day = lastDay.AddDays(1);
        _rng = new Random(DateOnly.FromDateTime(day).DayNumber);   // reproducible per business day

        Console.WriteLine($"Loading store x SKU positions as of {lastDay:yyyy-MM-dd} ...");
        var cells = (await cn.QueryAsync<Cell>("""
            SELECT p.StoreId, p.StoreName, CAST(CASE WHEN s.StoreType = 'Online' THEN 1 ELSE 0 END AS BIT) AS IsOnline,
                   p.VariantId, p.ProductId, p.ProductName, p.SizeCode, p.RetailPrice,
                   p.OnHandQty AS Stock, CAST(p.AvgDailyDemand AS FLOAT) AS Demand
            FROM analytics.vw_StoreSkuPosition p
            JOIN retail.Store s ON s.StoreId = p.StoreId
            """, commandTimeout: 300)).ToList();
        var customers = (await cn.QueryAsync<int>("SELECT CustomerId FROM retail.Customer")).ToArray();
        var products = cells.GroupBy(c => c.ProductId).Select(g => (Id: g.Key, Name: g.First().ProductName)).ToArray();

        // Opening stock of the live day = yesterday's closing stock (no deliveries arrive during the live day)
        await cn.ExecuteAsync("""
            INSERT retail.InventoryDaily (SnapshotDate, StoreId, VariantId, OnHandQty)
            SELECT @day, StoreId, VariantId, OnHandQty FROM retail.InventoryDaily WHERE SnapshotDate = @lastDay;
            """, new { day, lastDay });
        // Session-scoped staging table for stock updates (no parameters, so it is not created inside sp_executesql)
        await cn.ExecuteAsync("CREATE TABLE #inv (StoreId INT NOT NULL, VariantId INT NOT NULL, OnHandQty INT NOT NULL);");

        var dow = DayOfWeekFactor[(int)day.DayOfWeek];
        var cumulative = new double[cells.Count];
        var total = 0.0;
        for (var i = 0; i < cells.Count; i++) cumulative[i] = total += cells[i].Demand;
        var expectedUnits = total * dow;
        var initiallyOut = cells.Count(c => c.Stock == 0);

        Console.WriteLine($"""

            Live business day {day.ToString("d MMMM yyyy dddd", Tr)}
              {cells.Count:N0} store x SKU positions, {initiallyOut:N0} already out of stock at opening
              expected demand ~{expectedUnits:N0} units, played over {minutes:0.#} min (Ctrl+C stops early)

            """);

        var tickSeconds = 1.0;
        var ticks = Math.Max(1, (int)Math.Round(minutes * 60 / tickSeconds));
        var simMinutesPerTick = TradingMinutes / ticks;
        var stats = new Stats();
        var nextSummary = 60.0;

        for (var t = 0; t < ticks && !ct.IsCancellationRequested; t++)
        {
            var started = DateTime.UtcNow;
            var simFrom = t * simMinutesPerTick;
            var share = simMinutesPerTick / TradingMinutes;
            var batch = new Batch();

            // Customer demand, unit by unit, proportional to each position's baseline demand
            var units = Poisson(expectedUnits * share);
            for (var u = 0; u < units; u++)
            {
                var c = cells[Sample(cumulative, total)];
                var at = Clock(day, simFrom + _rng.NextDouble() * simMinutesPerTick);
                if (c.Stock > 0) Sell(c, at, day, customers, batch, stats);
                else LoseSale(c, at, customers, batch, stats);
            }

            // Site searches: ~80 zero-result "demand gap" queries and ~120 ordinary ones per day
            var gapWeights = ReferenceData.DemandGapQueries.Select(q => q.Weight).ToArray();
            for (var k = Poisson(80 * share); k > 0; k--)
                batch.Searches.Rows.Add(Clock(day, simFrom), Session(), DBNull.Value,
                    ReferenceData.DemandGapQueries[WeightedIndex(gapWeights)].Query, 0, DBNull.Value);
            for (var k = Poisson(120 * share); k > 0; k--)
            {
                var p = products[_rng.Next(products.Length)];
                var words = p.Name.Split(' ');
                batch.Searches.Rows.Add(Clock(day, simFrom), Session(), DBNull.Value,
                    (words[^1] + " " + words[0]).ToLower(Tr), _rng.Next(3, 40), p.Id);
            }

            // Background noise: unrelated complaints and ordinary abandoned carts
            for (var k = Poisson(1.5 * share); k > 0; k--)
                batch.Complaints.Rows.Add(Clock(day, simFrom), Source(), Customer(customers, 1), DBNull.Value, Pick(ComplaintTexts.Other));
            for (var k = Poisson(25 * share); k > 0; k--)
            {
                var c = cells[_rng.Next(cells.Count)];
                batch.Carts.Rows.Add(Clock(day, simFrom), Session(), Customer(customers, 0.5), c.VariantId, 1, "UNKNOWN");
            }

            await FlushAsync(cn, day, cells, batch);
            FlushLog();

            if ((simFrom + simMinutesPerTick) >= nextSummary || t == ticks - 1)
            {
                PrintSummary(Clock(day, simFrom + simMinutesPerTick), stats, cells.Count(c => c.Stock == 0) - initiallyOut);
                nextSummary += 60;
            }

            var wait = TimeSpan.FromSeconds(tickSeconds) - (DateTime.UtcNow - started);
            if (wait > TimeSpan.Zero) await Task.Delay(wait, ct).ContinueWith(_ => { }, CancellationToken.None);
        }

        Console.ForegroundColor = ConsoleColor.Gray;
        Console.WriteLine($"""

            Day closed{(ct.IsCancellationRequested ? " early (stopped)" : "")}.
              sold      {stats.SoldUnits,6:N0} units  {Money(stats.SoldRevenue)}
              lost      {stats.LostUnits,6:N0} units  {Money(stats.LostRevenue)}   (stores {stats.LostInStore:N0}, online {stats.LostOnline:N0})
              new stockouts today: {stats.NewStockouts:N0}

            Next: run detection from the dashboard or POST /api/detection/run to turn today's signals into transfers.
            """);
        Console.ResetColor();
    }

    // ------------------------------------------------------------------ events

    private void Sell(Cell c, DateTime at, DateTime day, int[] customers, Batch batch, Stats stats)
    {
        var discount = _rng.NextDouble() < 0.15 ? 0.8m : 1m;
        var amount = c.RetailPrice * discount;
        batch.Sales.Rows.Add($"L{day:yyyyMMdd}{++_receipt:D6}", day, c.StoreId, c.VariantId, Customer(customers, 0.4),
                             c.IsOnline ? "ECOM" : "POS", 1, amount);
        c.Stock--;
        c.Changed = true;
        stats.SoldUnits++;
        stats.SoldRevenue += amount;

        if (c.Stock == 0)
        {
            stats.NewStockouts++;
            Log(at, ConsoleColor.Yellow, "STOK BİTTİ ", $"{c.StoreName} · {c.ProductName} {c.SizeCode}");
        }
    }

    private void LoseSale(Cell c, DateTime at, int[] customers, Batch batch, Stats stats)
    {
        stats.LostUnits++;
        stats.LostRevenue += c.RetailPrice;

        if (c.IsOnline)
        {
            // Same signal shape the detector converts back to units: ~4.4 clicks and ~0.57 carts per lost unit
            var clicks = _rng.NextDouble() < 0.44 ? 5 : 4;
            for (var k = 0; k < clicks; k++)
                batch.SizeClicks.Rows.Add(at.AddSeconds(_rng.Next(0, 300)), Session(), Customer(customers, 0.3), c.VariantId, _rng.NextDouble() < 0.25);
            var cart = _rng.NextDouble() < 0.57;
            if (cart) batch.Carts.Rows.Add(at, Session(), Customer(customers, 0.6), c.VariantId, 1, "OUT_OF_STOCK_AT_CHECKOUT");
            stats.LostOnline++;
            Log(at, ConsoleColor.Red, "KAÇAN ONLINE", $"{c.ProductName} {c.SizeCode} · {clicks} 'beden yok' tıklaması{(cart ? " + sepette tükendi" : "")}");
        }
        else
        {
            stats.LostInStore++;
            var complained = _rng.NextDouble() < 0.03;
            if (complained)
                batch.Complaints.Rows.Add(at.AddMinutes(_rng.Next(5, 120)), Source(), Customer(customers, 1), c.StoreId,
                    string.Format(Pick(ComplaintTexts.SizeUnavailable), c.StoreName, c.ProductName, c.SizeCode));
            Log(at, ConsoleColor.Red, "KAÇAN SATIŞ ", $"{c.StoreName} · {c.ProductName} {c.SizeCode} · {Money(c.RetailPrice)}"
                + (complained ? "  → müşteri şikâyet yazdı" : "  (kasada iz bırakmaz)"));
        }
    }

    // ------------------------------------------------------------------ persistence

    private sealed class Batch
    {
        public readonly DataTable Sales = Table(("ReceiptNo", typeof(string)), ("SaleDate", typeof(DateTime)), ("StoreId", typeof(int)),
            ("VariantId", typeof(int)), ("CustomerId", typeof(int)), ("Channel", typeof(string)), ("Qty", typeof(int)), ("NetAmount", typeof(decimal)));
        public readonly DataTable SizeClicks = Table(("OccurredAt", typeof(DateTime)), ("SessionId", typeof(string)), ("CustomerId", typeof(int)),
            ("VariantId", typeof(int)), ("NotifyMeRequested", typeof(bool)));
        public readonly DataTable Carts = Table(("AbandonedAt", typeof(DateTime)), ("SessionId", typeof(string)), ("CustomerId", typeof(int)),
            ("VariantId", typeof(int)), ("Qty", typeof(int)), ("Reason", typeof(string)));
        public readonly DataTable Searches = Table(("OccurredAt", typeof(DateTime)), ("SessionId", typeof(string)), ("CustomerId", typeof(int)),
            ("QueryText", typeof(string)), ("ResultCount", typeof(int)), ("MatchedProductId", typeof(int)));
        public readonly DataTable Complaints = Table(("ReceivedAt", typeof(DateTime)), ("Source", typeof(string)), ("CustomerId", typeof(int)),
            ("StoreId", typeof(int)), ("Body", typeof(string)));

        private static DataTable Table(params (string Name, Type Type)[] columns)
        {
            var t = new DataTable();
            foreach (var (name, type) in columns) t.Columns.Add(name, type);
            return t;
        }
    }

    private static async Task FlushAsync(SqlConnection cn, DateTime day, List<Cell> cells, Batch batch)
    {
        BulkWriter.Write(cn, "retail.SalesLine", batch.Sales, tableLock: false);
        BulkWriter.Write(cn, "ecom.SizeUnavailableEvent", batch.SizeClicks, tableLock: false);
        BulkWriter.Write(cn, "ecom.CartAbandonment", batch.Carts, tableLock: false);
        BulkWriter.Write(cn, "ecom.SearchEvent", batch.Searches, tableLock: false);
        BulkWriter.Write(cn, "cx.CustomerComplaint", batch.Complaints, tableLock: false);

        var changed = cells.Where(c => c.Changed).ToList();
        if (changed.Count == 0) return;

        var inv = new DataTable();
        inv.Columns.Add("StoreId", typeof(int));
        inv.Columns.Add("VariantId", typeof(int));
        inv.Columns.Add("OnHandQty", typeof(int));
        foreach (var c in changed) { inv.Rows.Add(c.StoreId, c.VariantId, c.Stock); c.Changed = false; }

        await cn.ExecuteAsync("TRUNCATE TABLE #inv;");
        BulkWriter.Write(cn, "#inv", inv, tableLock: false);
        await cn.ExecuteAsync("""
            UPDATE i SET OnHandQty = t.OnHandQty
            FROM retail.InventoryDaily i
            JOIN #inv t ON t.StoreId = i.StoreId AND t.VariantId = i.VariantId
            WHERE i.SnapshotDate = @day;
            """, new { day });
    }

    // ------------------------------------------------------------------ output

    private sealed class Stats
    {
        public int SoldUnits, LostUnits, LostInStore, LostOnline, NewStockouts;
        public decimal SoldRevenue, LostRevenue;
    }

    private readonly List<(DateTime At, ConsoleColor Color, string Tag, string Text)> _log = [];

    private void Log(DateTime at, ConsoleColor color, string tag, string text) => _log.Add((at, color, tag, text));

    private void FlushLog()
    {
        foreach (var (at, color, tag, text) in _log.OrderBy(l => l.At)) Write(at, color, tag, text);
        _log.Clear();
    }

    private static void Write(DateTime at, ConsoleColor color, string tag, string text)
    {
        Console.ForegroundColor = ConsoleColor.DarkGray;
        Console.Write($"{at:HH:mm}  ");
        Console.ForegroundColor = color;
        Console.Write(tag);
        Console.ResetColor();
        Console.WriteLine("  " + text);
    }

    private static void PrintSummary(DateTime at, Stats s, int newStockouts)
    {
        Console.ForegroundColor = ConsoleColor.Cyan;
        Console.WriteLine($"── {at:HH:mm} ─ satış {s.SoldUnits:N0} adet {Money(s.SoldRevenue)} │ kaçan {s.LostUnits:N0} adet {Money(s.LostRevenue)} " +
                          $"(%{(s.SoldUnits + s.LostUnits == 0 ? 0 : 100.0 * s.LostUnits / (s.SoldUnits + s.LostUnits)):0.0}) │ bugün biten {newStockouts:N0} ──");
        Console.ResetColor();
    }

    private static string Money(decimal v) => v >= 1_000_000 ? (v / 1_000_000m).ToString("0.0", Tr) + " Mn TL"
                                            : v >= 10_000 ? (v / 1_000m).ToString("0.0", Tr) + " bin TL"
                                            : v.ToString("N0", Tr) + " TL";

    // ------------------------------------------------------------------ randomness

    private static DateTime Clock(DateTime day, double minuteOfTradingDay) =>
        day.AddHours(OpenHour).AddMinutes(Math.Min(minuteOfTradingDay, TradingMinutes - 1));

    private int Sample(double[] cumulative, double total)
    {
        var i = Array.BinarySearch(cumulative, _rng.NextDouble() * total);
        return Math.Min(i < 0 ? ~i : i, cumulative.Length - 1);
    }

    private int Poisson(double lambda)
    {
        if (lambda > 30) return Math.Max(0, (int)Math.Round(lambda + Math.Sqrt(lambda) * Gaussian()));
        var l = Math.Exp(-lambda); var k = 0; var p = 1.0;
        do { k++; p *= _rng.NextDouble(); } while (p > l);
        return k - 1;
    }

    private double Gaussian() => Math.Sqrt(-2 * Math.Log(1 - _rng.NextDouble())) * Math.Cos(2 * Math.PI * _rng.NextDouble());

    private int WeightedIndex(int[] weights)
    {
        var r = _rng.Next(weights.Sum());
        for (var i = 0; i < weights.Length; i++) if ((r -= weights[i]) < 0) return i;
        return weights.Length - 1;
    }

    private T Pick<T>(T[] items) => items[_rng.Next(items.Length)];
    private string Session() => $"s{_rng.NextInt64(1_000_000_000, 9_999_999_999)}";
    private string Source() => Pick(new[] { "CallCenter", "Web", "Social" });
    private object Customer(int[] ids, double p) => _rng.NextDouble() < p ? ids[_rng.Next(ids.Length)] : DBNull.Value;
}
