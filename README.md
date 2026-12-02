# Lost Sales Recovery

AI-powered system that detects **lost sales** in fashion retail caused by stockouts and size gaps,
recommends inter-store transfers with LLM reasoning, and automates approvals via n8n.

> 🇹🇷 Moda perakendesinde stok ve beden eksikliği nedeniyle kaçan satışları tespit eden,
> LLM gerekçeli mağazalar arası transfer önerileri üreten ve onay süreçlerini n8n ile
> otomatikleştiren yapay zekâ destekli sistem.

> ⚠️ **Status:** Work in progress.

## The problem

Every retailer has demand that never shows up in sales reports: a customer wanted a product,
the size was missing, and they silently left. This project makes that invisible demand
**visible**, **recovers** it, and feeds it back into planning so it **doesn't happen again**.

| Layer | Question | What it does |
|---|---|---|
| 🔍 Detect | *How much did we lose?* | Combines POS stockouts, zero-result e-commerce searches, cart abandonment and complaint text into a lost-revenue estimate |
| ⚡ Recover | *What do we do now?* | Recommends inter-store transfers and customer win-back messages, explained by an LLM, approved by a manager via n8n |
| 🧠 Learn | *How do we prevent it?* | Feeds lost-demand patterns (e.g. size curves per region) back into purchasing |

## Tech stack

| Area | Technology |
|---|---|
| Backend | ASP.NET Core 9 Web API, .NET Worker Service |
| Database | SQL Server 2022 (ERP-like schema, analytical views, Row-Level Security) |
| AI | Claude API via `Microsoft.Extensions.AI` (provider-agnostic) |
| Automation | n8n workflows (scheduling, approval, win-back) |
| Event simulator | Node.js (e-commerce / analytics events) |
| Dashboard | Blazor Server |
| Reporting | QuestPDF weekly executive report |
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
  LostSales.DataGenerator/   Synthetic retail data with hidden scenarios
tests/
  LostSales.Tests/
database/                    SQL schema, views, security
simulator/                   Node.js event simulator
n8n/                         Exported n8n workflows
docs/                        Architecture and user guides
```

## Disclaimer

All data in this repository is **synthetic**. Store names, products and customers are fictional.

## License

[MIT](LICENSE)
