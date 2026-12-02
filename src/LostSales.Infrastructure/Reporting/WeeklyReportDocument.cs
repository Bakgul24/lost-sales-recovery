using System.Globalization;
using System.Text;
using LostSales.Core.Reporting;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace LostSales.Infrastructure.Reporting;

/// <summary>
/// Two-page weekly executive report (A4). Page 1: what happened (headline, trend, where it leaks).
/// Page 2: what to do (size allocation, priority transfers, customer voice).
/// Same palette as the dashboard's light theme; charts are drawn as SVG.
/// </summary>
public static class WeeklyReportDocument
{
    private const string Ink = "#1d1d1b", Ink2 = "#61615f", Grid = "#e7e7e7", Wash = "#f3f2ef";
    private const string Gold = "#b07a35", BrandGold = "#c08e45", Teal = "#00949b", Plum = "#7b5aa6", Muted = "#d3cfc7";
    private const string Up = "#bb0c0c", Down = "#006c10";
    private static readonly string[] SeriesColors = [Gold, Teal, Plum];
    private static readonly CultureInfo Tr = CultureInfo.GetCultureInfo("tr-TR");

    static WeeklyReportDocument() => QuestPDF.Settings.License = LicenseType.Community;

    public static byte[] Render(WeeklyReport r) =>
        Document.Create(doc => doc.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(36);
            page.PageColor(Colors.White);
            page.DefaultTextStyle(t => t.FontSize(9).FontColor(Ink).LineHeight(1.3f));

            page.Header().Element(c => Header(c, r));
            page.Content().PaddingTop(14).Column(col =>
            {
                col.Spacing(16);
                col.Item().Element(c => Headline(c, r));
                col.Item().Element(c => Kpis(c, r));
                col.Item().Element(c => Section(c, "Günlük kaçan ciro", "Son 14 gün · bu hafta ile önceki hafta", inner => DailyChart(inner, r)));
                col.Item().Row(row =>
                {
                    row.Spacing(18);
                    row.RelativeItem(5).Element(c => Section(c, "Ciro nereden kaçıyor?", "Bu haftaki kayıp, sinyal kaynağına göre", inner => Sources(inner, r)));
                    row.RelativeItem(7).Element(c => Section(c, "En çok kaçıran mağazalar", "Bu hafta · karşılanamayan talep oranı", inner => Stores(inner, r)));
                });

                col.Item().PageBreak();

                col.Item().Element(c => Section(c, "Ne yapmalı? · Öncelikli transferler",
                    $"Onay bekleyen {r.PendingRecommendations} öneriden en öncelikli {r.TopRecommendations.Count} tanesi · toplam {Money(r.PendingExpectedRevenue)} kurtarılabilir",
                    inner => Transfers(inner, r)));
                col.Item().Row(row =>
                {
                    row.Spacing(18);
                    row.RelativeItem().Element(c => Section(c, "Beden dağılımı önerisi", "Talebi en çok karşılanamayan bedenler · sevkiyatta payları artırılmalı", inner => SizeAdvice(inner, r)));
                    row.RelativeItem().Element(c => Section(c, "En çok kaçıran ürünler", "Bu hafta · etkilenen mağaza sayısı", inner => Products(inner, r)));
                });
                col.Item().Row(row =>
                {
                    row.Spacing(18);
                    row.RelativeItem().Element(c => Section(c, "Müşteri sesi", "Bu hafta gelen şikâyetler, yapay zekâ ile sınıflandırıldı", inner => Complaints(inner, r)));
                    row.RelativeItem().Element(c => Section(c, "Sitede bulunamayanlar", "Bu hafta sıfır sonuçlu aramalar", inner => Searches(inner, r)));
                });
            });
            page.Footer().Element(c => Footer(c, r));
        })).GeneratePdf();

    // ------------------------------------------------------------------ page frame

    private static void Header(IContainer c, WeeklyReport r) => c.Column(col =>
    {
        col.Item().Row(row =>
        {
            row.RelativeItem().Column(left =>
            {
                left.Item().Text("HAFTALIK KAÇAN CİRO RAPORU").FontSize(8).LetterSpacing(0.15f).FontColor(Ink2).SemiBold();
                left.Item().Text($"{r.WeekStart.ToString("d MMMM", Tr)} – {r.WeekEnd.ToString("d MMMM yyyy", Tr)}").FontSize(20).SemiBold();
            });
            row.ConstantItem(200).AlignRight().AlignBottom().Column(right =>
            {
                right.Item().AlignRight().Text(r.ScopeName).SemiBold();
                right.Item().AlignRight().Text($"{r.StoreCount} mağaza kapsamında").FontColor(Ink2);
            });
        });
        col.Item().PaddingTop(8).LineHorizontal(2).LineColor(BrandGold);
    });

    private static void Footer(IContainer c, WeeklyReport r) => c.Row(row =>
    {
        row.RelativeItem().Text($"Oluşturma: {r.GeneratedAt.ToString("d MMMM yyyy HH:mm", Tr)} · Lost Sales Recovery · Sentetik veri").FontSize(7).FontColor(Ink2);
        row.ConstantItem(80).AlignRight().Text(t =>
        {
            t.DefaultTextStyle(s => s.FontSize(7).FontColor(Ink2));
            t.Span("Sayfa ");
            t.CurrentPageNumber();
            t.Span(" / ");
            t.TotalPages();
        });
    });

    private static void Section(IContainer c, string title, string subtitle, Action<IContainer> body) => c.Column(col =>
    {
        col.Item().Text(title).FontSize(11).SemiBold();
        col.Item().PaddingBottom(6).Text(subtitle).FontSize(8).FontColor(Ink2);
        col.Item().Element(body);
    });

    // ------------------------------------------------------------------ page 1

    private static void Headline(IContainer c, WeeklyReport r)
    {
        var w = r.ThisWeek;
        var top = r.BySource.FirstOrDefault();
        var topShare = top is null || w.LostRevenue == 0 ? 0 : top.LostRevenue * 100 / w.LostRevenue;
        var change = r.LostRevenueChangePct;

        c.Row(row =>
        {
            row.ConstantItem(190).Column(col =>
            {
                col.Item().Text("KAÇAN CİRO · BU HAFTA").FontSize(8).LetterSpacing(0.1f).FontColor(Ink2);
                col.Item().Text(Money(w.LostRevenue)).FontSize(30).Bold();
                col.Item().Text(t =>
                {
                    t.Span($"{(change >= 0 ? "+" : "-")}%{Math.Abs(change).ToString("0.#", Tr)}").FontColor(change >= 0 ? Up : Down).SemiBold();
                    t.Span($" önceki haftaya göre ({Money(r.PreviousWeek.LostRevenue)})").FontColor(Ink2);
                });
            });
            row.RelativeItem().PaddingLeft(14).BorderLeft(1).BorderColor(Grid).PaddingLeft(14).AlignMiddle().Text(t =>
            {
                t.DefaultTextStyle(s => s.FontSize(10).LineHeight(1.45f));
                t.Span("Bu hafta müşteriler mağazaya ya da siteye gelip istedikleri ürünü veya bedeni bulamadığı için ");
                t.Span($"{Int(w.LostUnits)} adet satış").SemiBold();
                t.Span(" gerçekleşmedi; gerçek talebin ");
                t.Span($"%{w.LostSharePct.ToString("0.#", Tr)}").SemiBold();
                t.Span("'i karşılanamadı. ");
                if (top is not null)
                {
                    t.Span("Kaybın ");
                    t.Span($"%{topShare.ToString("0", Tr)}").SemiBold();
                    t.Span($"'i {SourceName(top.Source).ToLower(Tr)} kaynaklı. ");
                }
                t.Span("Onay bekleyen ");
                t.Span($"{r.PendingRecommendations} transfer önerisi").SemiBold();
                t.Span(" ile ");
                t.Span(Money(r.PendingExpectedRevenue)).SemiBold();
                t.Span(" geri kazanılabilir.");
            });
        });
    }

    private static void Kpis(IContainer c, WeeklyReport r) => c.Row(row =>
    {
        row.Spacing(10);
        Kpi(row.RelativeItem(), "Karşılanamayan talep", $"%{r.ThisWeek.LostSharePct.ToString("0.#", Tr)}",
            $"önceki hafta %{r.PreviousWeek.LostSharePct.ToString("0.#", Tr)}");
        Kpi(row.RelativeItem(), "Gerçekleşen satış", Money(r.ThisWeek.SalesRevenue), $"önceki hafta {Money(r.PreviousWeek.SalesRevenue)}");
        Kpi(row.RelativeItem(), "Onaylanan · 7 gün", r.ApprovedThisWeek.ToString(Tr), $"{Money(r.ApprovedRevenueThisWeek)} kurtarıldı");
        Kpi(row.RelativeItem(), "AI maliyeti · 7 gün", r.AiCostUsd == 0 ? "$0" : "$" + r.AiCostUsd.ToString("0.00##", CultureInfo.InvariantCulture),
            $"{r.AiCalls} model çağrısı");
    });

    private static void Kpi(IContainer c, string label, string value, string note) =>
        c.Background(Wash).Padding(10).Column(col =>
        {
            col.Item().Text(label.ToUpper(Tr)).FontSize(7).LetterSpacing(0.08f).FontColor(Ink2);
            col.Item().PaddingTop(2).Text(value).FontSize(15).SemiBold();
            col.Item().Text(note).FontSize(7.5f).FontColor(Ink2);
        });

    private static void DailyChart(IContainer c, WeeklyReport r)
    {
        c.Column(col =>
        {
            col.Item().Row(row =>
            {
                row.AutoItem().Element(x => LegendKey(x, Muted, "Önceki hafta"));
                row.ConstantItem(14);
                row.AutoItem().Element(x => LegendKey(x, Gold, "Bu hafta"));
            });
            col.Item().PaddingTop(4).Height(130).Svg(SvgImage.FromText(DailyChartSvg(r)));
        });
    }

    private static string DailyChartSvg(WeeklyReport r)
    {
        const double w = 523, h = 130, left = 40, bottom = 18, top = 14;
        var days = r.Daily.ToList();
        var max = (double)Math.Max(1, days.Count == 0 ? 1 : days.Max(d => d.LostRevenue));
        var step = NiceStep(max / 3);
        var yMax = Math.Max(step * 3, max);
        double Y(double v) => h - bottom - v / yMax * (h - bottom - top);

        var sb = new StringBuilder($"""<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 {w} {h}" font-family="Lato, sans-serif">""");
        for (var i = 1; i <= 3; i++)
        {
            var v = step * i;
            if (v > yMax) break;
            sb.Append(Svg($"""<line x1="{left}" x2="{w}" y1="{Y(v)}" y2="{Y(v)}" stroke="{Grid}" stroke-width="0.6"/>"""));
            sb.Append(Svg($"""<text x="{left - 6}" y="{Y(v) + 3}" font-size="7" fill="{Ink2}" text-anchor="end">{Compact((decimal)v)}</text>"""));
        }
        sb.Append(Svg($"""<line x1="{left}" x2="{w}" y1="{Y(0)}" y2="{Y(0)}" stroke="#bbbbbb" stroke-width="0.8"/>"""));

        var slot = (w - left) / Math.Max(1, days.Count);
        var barW = Math.Min(24, slot * 0.62);
        for (var i = 0; i < days.Count; i++)
        {
            var d = days[i];
            var thisWeek = d.Date >= r.WeekStart;
            var x = left + slot * i + (slot - barW) / 2;
            var y = Y((double)d.LostRevenue);
            var height = Math.Max(0.5, Y(0) - y);
            // rounded data end, square baseline: rounded rect + square patch at the bottom
            sb.Append(Svg($"""<rect x="{x}" y="{y}" width="{barW}" height="{height}" rx="2.5" fill="{(thisWeek ? Gold : Muted)}"/>"""));
            if (height > 3) sb.Append(Svg($"""<rect x="{x}" y="{Y(0) - 3}" width="{barW}" height="3" fill="{(thisWeek ? Gold : Muted)}"/>"""));
            sb.Append(Svg($"""<text x="{x + barW / 2}" y="{h - 5}" font-size="6.5" fill="{Ink2}" text-anchor="middle">{d.Date.ToString("d MMM", Tr)}</text>"""));
        }

        // direct label on the latest day only
        if (days.Count > 0)
        {
            var last = days[^1];
            var lx = left + slot * (days.Count - 1) + slot / 2;
            sb.Append(Svg($"""<text x="{lx}" y="{Y((double)last.LostRevenue) - 4}" font-size="7" font-weight="bold" fill="{Ink}" text-anchor="middle">{Compact(last.LostRevenue)}</text>"""));
        }
        return sb.Append("</svg>").ToString();
    }

    private static void Sources(IContainer c, WeeklyReport r)
    {
        var total = r.BySource.Sum(s => s.LostRevenue);
        c.Column(col =>
        {
            col.Item().Height(16).Svg(SvgImage.FromText(SegmentSvg(r, total)));
            col.Item().PaddingTop(8).Table(t =>
            {
                t.ColumnsDefinition(cd => { cd.ConstantColumn(12); cd.RelativeColumn(); cd.ConstantColumn(62); cd.ConstantColumn(30); });
                foreach (var (s, i) in r.BySource.Select((s, i) => (s, i)))
                {
                    t.Cell().PaddingVertical(3).AlignMiddle().Width(7).Height(7).Background(SeriesColors[Math.Min(i, 2)]);
                    t.Cell().PaddingVertical(3).Text(SourceName(s.Source));
                    t.Cell().PaddingVertical(3).AlignRight().Text(Money(s.LostRevenue)).SemiBold();
                    t.Cell().PaddingVertical(3).AlignRight().Text(total == 0 ? "-" : $"%{(s.LostRevenue * 100 / total).ToString("0", Tr)}").FontColor(Ink2);
                }
            });
        });
    }

    private static string SegmentSvg(WeeklyReport r, decimal total)
    {
        const double w = 210, h = 16, gap = 1.5;
        var sb = new StringBuilder($"""<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 {w} {h}">""");
        double x = 0;
        foreach (var (s, i) in r.BySource.Select((s, i) => (s, i)))
        {
            var width = total == 0 ? 0 : (double)(s.LostRevenue / total) * (w - gap * (r.BySource.Count - 1));
            sb.Append(Svg($"""<rect x="{x}" y="0" width="{Math.Max(width, 0.5)}" height="{h}" rx="2" fill="{SeriesColors[Math.Min(i, 2)]}"/>"""));
            x += width + gap;
        }
        return sb.Append("</svg>").ToString();
    }

    private static void Stores(IContainer c, WeeklyReport r)
    {
        var max = r.TopStores.Count == 0 ? 1 : r.TopStores.Max(s => s.LostRevenue);
        c.Table(t =>
        {
            t.ColumnsDefinition(cd => { cd.RelativeColumn(4); cd.RelativeColumn(4); cd.ConstantColumn(58); cd.ConstantColumn(34); });
            foreach (var s in r.TopStores)
            {
                t.Cell().PaddingVertical(2.5f).Text(s.StoreName);
                t.Cell().PaddingVertical(2.5f).PaddingRight(6).AlignMiddle().Element(x => Bar(x, s.LostRevenue, max));
                t.Cell().PaddingVertical(2.5f).AlignRight().Text(Money(s.LostRevenue)).SemiBold();
                t.Cell().PaddingVertical(2.5f).AlignRight().Text($"%{s.LostSharePct.ToString("0", Tr)}").FontColor(Ink2);
            }
        });
    }

    // ------------------------------------------------------------------ page 2

    private static void Transfers(IContainer c, WeeklyReport r)
    {
        if (r.TopRecommendations.Count == 0) { c.Text("Onay bekleyen öneri yok.").FontColor(Ink2); return; }

        c.Table(t =>
        {
            t.ColumnsDefinition(cd => { cd.RelativeColumn(5); cd.RelativeColumn(4); cd.ConstantColumn(34); cd.ConstantColumn(62); });
            t.Header(h =>
            {
                foreach (var (label, right) in new[] { ("Nereden › nereye", false), ("Ürün · beden", false), ("Adet", true), ("Beklenen ciro", true) })
                {
                    var cell = h.Cell().BorderBottom(0.8f).BorderColor(Grid).PaddingBottom(4);
                    (right ? cell.AlignRight() : cell).Text(label).FontSize(7.5f).FontColor(Ink2);
                }
            });
            foreach (var x in r.TopRecommendations)
            {
                t.Cell().BorderBottom(0.5f).BorderColor(Grid).PaddingVertical(5).Text($"{x.FromStoreName}  ›  {x.ToStoreName}").SemiBold();
                t.Cell().BorderBottom(0.5f).BorderColor(Grid).PaddingVertical(5).Text($"{x.ProductName} · {x.SizeCode}");
                t.Cell().BorderBottom(0.5f).BorderColor(Grid).PaddingVertical(5).AlignRight().Text(x.Qty.ToString(Tr));
                t.Cell().BorderBottom(0.5f).BorderColor(Grid).PaddingVertical(5).AlignRight().Text(Money(x.ExpectedRevenue)).SemiBold();
            }
        });
    }

    private static void SizeAdvice(IContainer c, WeeklyReport r)
    {
        if (r.SizeGaps.Count == 0) { c.Text("Belirgin bir beden dağılımı sapması yok.").FontColor(Ink2); return; }

        c.Column(col =>
        {
            col.Spacing(6);
            foreach (var g in r.SizeGaps)
            {
                col.Item().Text(t =>
                {
                    t.Span($"{g.RegionName} · {g.SizeCode} beden  ").SemiBold();
                    t.Span($"+{g.GapPct.ToString("0.0", Tr)} puan").FontColor(Up).SemiBold();
                });
                col.Item().Text($"Satış payı %{g.SalesSharePct.ToString("0.0", Tr)}, gerçek talep payı %{g.TrueDemandSharePct.ToString("0.0", Tr)}")
                    .FontSize(8).FontColor(Ink2);
            }
        });
    }

    private static void Products(IContainer c, WeeklyReport r)
    {
        var max = r.TopProducts.Count == 0 ? 1 : r.TopProducts.Max(p => p.LostRevenue);
        c.Table(t =>
        {
            t.ColumnsDefinition(cd => { cd.RelativeColumn(5); cd.ConstantColumn(44); cd.RelativeColumn(2); cd.ConstantColumn(56); });
            foreach (var p in r.TopProducts)
            {
                t.Cell().PaddingVertical(2.5f).Text(p.ProductName);
                t.Cell().PaddingVertical(2.5f).Text($"{p.StoresAffected} mağaza").FontSize(7.5f).FontColor(Ink2);
                t.Cell().PaddingVertical(2.5f).PaddingRight(6).AlignMiddle().Element(x => Bar(x, p.LostRevenue, max));
                t.Cell().PaddingVertical(2.5f).AlignRight().Text(Money(p.LostRevenue)).SemiBold();
            }
        });
    }

    private static void Complaints(IContainer c, WeeklyReport r)
    {
        if (r.Complaints.Count == 0) { c.Text("Bu hafta şikâyet yok.").FontColor(Ink2); return; }
        var max = r.Complaints.Max(x => x.Count);
        c.Table(t =>
        {
            t.ColumnsDefinition(cd => { cd.RelativeColumn(4); cd.RelativeColumn(3); cd.ConstantColumn(28); });
            foreach (var x in r.Complaints)
            {
                t.Cell().PaddingVertical(2.5f).Text(ComplaintName(x.Category));
                t.Cell().PaddingVertical(2.5f).PaddingRight(6).AlignMiddle().Element(b => Bar(b, x.Count, max));
                t.Cell().PaddingVertical(2.5f).AlignRight().Text(x.Count.ToString(Tr)).SemiBold();
            }
        });
    }

    private static void Searches(IContainer c, WeeklyReport r)
    {
        if (r.DemandGaps.Count == 0) { c.Text("Bu hafta sıfır sonuçlu arama yok.").FontColor(Ink2); return; }
        var max = r.DemandGaps.Max(x => x.SearchCount);
        c.Table(t =>
        {
            t.ColumnsDefinition(cd => { cd.RelativeColumn(4); cd.RelativeColumn(3); cd.ConstantColumn(28); });
            foreach (var g in r.DemandGaps)
            {
                t.Cell().PaddingVertical(2.5f).Text($"“{g.NormalizedQuery}”");
                t.Cell().PaddingVertical(2.5f).PaddingRight(6).AlignMiddle().Element(b => Bar(b, g.SearchCount, max));
                t.Cell().PaddingVertical(2.5f).AlignRight().Text(g.SearchCount.ToString("N0", Tr)).SemiBold();
            }
        });
    }

    // ------------------------------------------------------------------ helpers

    private static void Bar(IContainer c, decimal value, decimal max)
    {
        var share = max <= 0 ? 0 : (float)(value / max);
        c.Height(7).Row(row =>
        {
            if (share > 0) row.RelativeItem(Math.Max(share, 0.01f)).Background(Gold);
            if (share < 1) row.RelativeItem(1 - share);
        });
    }

    private static void LegendKey(IContainer c, string color, string label) => c.Row(row =>
    {
        row.ConstantItem(8).AlignMiddle().Height(8).Background(color);
        row.AutoItem().PaddingLeft(4).Text(label).FontSize(7.5f).FontColor(Ink2);
    });

    /// <summary>Formats SVG numbers with "." regardless of the server culture.</summary>
    private static string Svg(FormattableString s) => s.ToString(CultureInfo.InvariantCulture);

    private static double NiceStep(double raw)
    {
        if (raw <= 0) return 1;
        var exp = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        var f = raw / exp;
        return (f <= 1 ? 1 : f <= 2 ? 2 : f <= 2.5 ? 2.5 : f <= 5 ? 5 : 10) * exp;
    }

    internal static string Money(decimal v) => Math.Abs(v) switch
    {
        >= 1_000_000 => (v / 1_000_000m).ToString("0.#", Tr) + " Mn TL",
        >= 10_000 => (v / 1_000m).ToString("0.#", Tr) + " bin TL",
        _ => v.ToString("N0", Tr) + " TL",
    };

    private static string Compact(decimal v) => Money(v).Replace(" TL", "");
    private static string Int(decimal v) => v.ToString("N0", Tr);

    private static string SourceName(string s) => s switch
    {
        "STOCKOUT" => "Mağazada stok yok",
        "SIZE_UNAVAILABLE" => "Online: beden yok",
        "CART_ABANDON" => "Online: sepette tükendi",
        _ => s,
    };

    private static string ComplaintName(string c) => c switch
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
}
