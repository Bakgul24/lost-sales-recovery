# Lost Sales Recovery

AI-powered system that detects **lost sales** in fashion retail caused by stockouts and size gaps,
recommends inter-store transfers with LLM reasoning for manager approval, and reports it all in a weekly executive PDF.

> 🇹🇷 Moda perakendesinde stok ve beden eksikliği nedeniyle kaçan satışları tespit eden,
> LLM gerekçeli mağazalar arası transfer önerileri üreten, yönetici onayına sunan ve
> haftalık yönetici raporu hazırlayan yapay zekâ destekli sistem.

> ⚠️ **Status:** Work in progress.

## The problem

Every retailer has demand that never shows up in sales reports: a customer wanted a product,
the size was missing, and they silently left. This project makes that invisible demand
**visible**, **recovers** it, and feeds it back into planning so it **doesn't happen again**.

| Layer | Question | What it does |
|---|---|---|
| 🔍 Detect | *How much did we lose?* | Combines POS stockouts, zero-result e-commerce searches, cart abandonment and complaint text into a lost-revenue estimate |
| ⚡ Recover | *What do we do now?* | Recommends inter-store transfers, explained by an LLM, approved or rejected by a manager on the dashboard |
| 🧠 Learn | *How do we prevent it?* | Feeds lost-demand patterns (e.g. size curves per region) back into purchasing |

## Tech stack

| Area | Technology |
|---|---|
| Backend | ASP.NET Core 9 Web API, .NET Worker Service |
| Database | SQL Server 2022 (ERP-like schema, analytical views, Row-Level Security) |
| AI | Claude API via `Microsoft.Extensions.AI` (provider-agnostic) |
| Automation | .NET Worker: nightly detection and weekly report generation |
| Data & live simulator | .NET console: 120-day history plus a live trading day (sales, stockouts, online signals, complaints) |
| Dashboard | Blazor Server, hand-made SVG charts, Leaflet store map, light/dark themes |
| Reporting | QuestPDF weekly executive report (2-page A4 PDF, scoped by row-level security) |
| Quality | xUnit, LLM evaluation set, GitHub Actions CI |

## Repository layout

```
src/
  LostSales.Core/            Domain models and business rules
  LostSales.Infrastructure/  SQL access, AI client, external integrations
  LostSales.Api/             REST API
  LostSales.Worker/          Nightly detection jobs
  LostSales.Web/             Blazor dashboard
tools/
  LostSales.DataGenerator/   Synthetic history with hidden scenarios + live event stream
tests/
  LostSales.Tests/
database/                    SQL schema, views, security
docs/                        Architecture and user guides
```

## Quick start

Requires the .NET 9 SDK and Docker.

```bash
cp .env.example .env                                   # set MSSQL_SA_PASSWORD
docker compose up -d sqlserver
dotnet run --project tools/LostSales.DataGenerator -- reset     # schema + 120 days of history (~20 s)
dotnet run --project src/LostSales.Api                          # http://localhost:5080/scalar
dotnet run --project src/LostSales.Web                          # http://localhost:5090
```

Play the next business day live (10:00-22:00 compressed into a few minutes) and watch stockouts and lost sales appear:

```bash
dotnet run --project tools/LostSales.DataGenerator -- stream 3
```

Then press **Tespiti şimdi çalıştır** on the dashboard (or `POST /api/detection/run`) to turn the day's signals into transfer recommendations.
Weekly executive report: **Haftalık rapor (PDF)** button on the dashboard, `GET /api/reports/weekly`, or written to `reports/`
by the Worker every Monday after the nightly run (`dotnet run --project src/LostSales.Worker -- --Worker:RunOnce=true` writes one immediately).
Each reader gets their own scope: a store manager's report covers only their store.

An Anthropic API key (`ANTHROPIC_API_KEY` env var or `Ai:ApiKey`) is optional: without it, explanations and complaint classification fall back to templates and keyword rules.

## Disclaimer

All data in this repository is **synthetic**. Store names, products and customers are fictional.

## License

[MIT](LICENSE). QuestPDF is used under its [Community license](https://www.questpdf.com/license/).
