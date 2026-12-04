# Lost Sales Recovery

Detects the sales a fashion retailer **never sees**: a customer wanted a product, the size was not on the shelf,
and they left without a trace. The system estimates that lost revenue from stockouts and online signals,
recommends inter-store transfers that win it back (with LLM-written reasoning), lets managers approve them,
and sums it all up in a weekly executive PDF.

> 🇹🇷 **Kaçan Ciro Kurtarma.** Moda perakendesinde stok ve beden eksikliği yüzünden gerçekleşmeyen satışları
> tespit eder, ciroya çevirir ve geri kazanmak için mağazalar arası transfer önerir. Öneri gerekçelerini yapay zekâ
> yazar, rakamları algoritma hesaplar; mağaza ve bölge müdürleri yalnızca kendi mağazalarını görür (SQL Server
> Row-Level Security). Her hafta yöneticiler için iki sayfalık PDF rapor üretilir. Tüm veriler sentetiktir.

![Overview dashboard](docs/images/overview.png)

## Why

Sales reports only show what was sold. When a size is missing, the POS records nothing, so the loss is invisible
and next season's buying repeats the same mistake.

Stores already handle the customer who *asks*: the clerk checks another store and orders the size. This project targets
the customers who **don't ask** and simply leave. It estimates that silent demand from stock and web data, and moves
stock *before* the next customer arrives. In the synthetic dataset, **~24% of real demand goes unserved**
(about 29 Mn TL in 30 days across 28 stores), and most of it sits next to unsold stock in another store.

| Step | Question | What the system does |
|---|---|---|
| 🔍 **Detect** | How much did we lose, where, which size? | Finds stockout days per store × SKU × size, prices the missed demand, adds online "size unavailable" clicks and out-of-stock cart abandonments |
| ⚡ **Recover** | What can we do this week? | Matches stores that ran out with stores holding excess stock, ranks transfers by net benefit, explains each one in plain Turkish, manager approves or rejects |
| 🧠 **Learn** | How do we stop it next season? | Compares each region's sales size curve with its *true demand* curve (sales + lost) and flags sizes that are systematically under-allocated |

## Features

- **Lost sales detection** in T-SQL (window functions, carried-forward demand baseline) over a nightly .NET Worker, or on demand from the dashboard
- **Transfer planner**: value-first greedy matching with cover-based rules and handling cost, unit-tested
- **LLM reasoning** for the top recommendations through `Microsoft.Extensions.AI` + Claude; numbers always come from the planner, never from the model
- **Complaint triage**: free-text complaints classified into categories; "size not found" complaints count as lost-demand signals
- **AI cost tracking**: every model call logged with tokens, USD cost, latency and success
- **Row-Level Security**: HQ sees 28 stores, a regional manager 8, a store manager 1, enforced inside SQL Server
- **Blazor dashboard** with hand-made SVG charts, a store map, a size-gap heatmap, approvals and light/dark themes
- **Weekly executive PDF** (QuestPDF), scoped to the reader
- **Synthetic retail data** with hidden scenarios and a ground-truth table to measure accuracy, plus a **live trading-day simulator**

## Screenshots

| Transfer recommendations | Customer voice |
|---|---|
| ![Transfers](docs/images/transfers.png) | ![Customer voice](docs/images/customer-voice.png) |

| Store manager view (row-level security) | Dark theme |
|---|---|
| ![Store manager](docs/images/store-manager.png) | ![Dark theme](docs/images/overview-dark.png) |

**Weekly executive report**

| Page 1: what happened | Page 2: what to do |
|---|---|
| ![Report page 1](docs/images/report-p1.png) | ![Report page 2](docs/images/report-p2.png) |

## Architecture

```mermaid
flowchart LR
    subgraph Data["SQL Server 2022"]
        R[("retail · ecom · cx<br/>POS, stock, web events, complaints")]
        A[("analytics<br/>views, lost sales, recommendations, AI usage")]
        S[["security<br/>Row-Level Security policy"]]
    end

    G["DataGenerator<br/>seed · reset · stream"] -->|SqlBulkCopy| R
    W["Worker<br/>nightly detection<br/>Monday PDF"] --> D
    API["ASP.NET Core API<br/>REST · OpenAPI · Scalar"] --> D
    D["DetectionService<br/>usp_DetectLostSales + TransferPlanner"] --> A
    D --> LLM["Claude via IChatClient<br/>MeteredChatClient logs cost"]
    API --> Q["Dashboard / report queries<br/>Dapper"] --> A
    Web["Blazor Server dashboard"] -->|"HTTP + JWT"| API
    API --> PDF["QuestPDF weekly report"]
    S -.filters every query by SESSION_CONTEXT.-> A
```

| Project | Responsibility |
|---|---|
| `LostSales.Core` | Domain model, transfer planner, detection orchestration, AI contracts and deterministic fallbacks. No database or HTTP dependencies |
| `LostSales.Infrastructure` | Dapper repositories, row-level security session context, Claude client with cost metering, report queries and PDF |
| `LostSales.Api` | REST API (controllers), caller identity middleware, OpenAPI + Scalar UI |
| `LostSales.Worker` | Nightly detection at 02:00, weekly PDF on Mondays |
| `LostSales.Web` | Blazor Server dashboard; talks only to the API |
| `LostSales.DataGenerator` | DbUp migrations, 120-day synthetic history, live event stream |
| `LostSales.Tests` | xUnit tests for the planner, complaint classifier and reasoning prompts |

## How it works

### 1. Estimating lost sales

A store × SKU × size has a **stockout day** when it opened with zero stock, closed with zero stock and sold nothing.
For those days the lost units are the item's normal demand:

- **Baseline demand** = units sold ÷ in-stock days over the previous 56 days, used only when the item was in stock on at least 14 of them. During long stockouts the last valid baseline is carried forward (`LAST_VALUE … IGNORE NULLS`), so demand doesn't drop to zero just because the shelf is empty.
- **Online signals**: each "size unavailable" click converts to 0.18 lost units and each out-of-stock cart abandonment to 0.35. The online store is excluded from the stockout source to avoid counting the same loss twice.
- Lost units × retail price = **lost revenue**. Parameters live in `analytics.ModelParameter`, not in code.

**Accuracy.** The generator records the demand it actually turned away in `sim.GroundTruthLostDemand`, which the
detector never reads. Over the last 29 historical days the estimate is **9,285 units vs 8,601 true units (+8%)**,
a deliberate slight over-estimate (stores +8.5%, online +4%).

### 2. Recommending transfers

`TransferPlanner` is plain C# with unit tests:

- **Receivers**: less than 1 week of cover; topped up to 3 weeks.
- **Donors**: more than 6 weeks of cover; always keep 2 weeks for themselves.
- **Cost**: handling cost 25 TL per unit within a region, 60 TL across regions. A transfer must have positive net contribution at a 62% margin.
- Matching is greedy by value. Gulf stores only trade with each other, and the online warehouse is excluded. Output is capped at 250 recommendations per run.

### 3. Where AI is used, and where it is not

| Task | Who does it |
|---|---|
| Detecting, pricing and ranking lost sales | SQL + C# (deterministic, testable) |
| Explaining *why* a transfer makes sense, in Turkish, at most 60 words | LLM. The prompt gets only the planner's facts and forbids inventing numbers |
| Classifying free-text complaints into categories | LLM, returning strict JSON with a tolerant parser |
| Anything when no API key is set | Template explanations and keyword rules (cost: $0) |

To keep cost predictable, only the 30 highest-priority recommendations per run go to the model (`Detection:MaxLlmExplanationsPerRun`);
the rest use the template. Every call goes through `MeteredChatClient`, a `DelegatingChatClient` that writes tokens,
USD cost, latency and success to `analytics.AiUsageLog`. The weekly report reads from it, and `GET /api/ai/usage` exposes it.
Default model: Claude Haiku 5.5.

### 4. Access control

Users sign in on the dashboard. The API checks the password against a salted PBKDF2 hash (5 attempts per minute per IP)
and issues an 8-hour **JWT** with the user id and role. The dashboard keeps the token server-side in an encrypted,
HttpOnly cookie, so browser JavaScript never sees it. Schedulers use an `X-Api-Key` service key instead. Both secrets
(`LSR_JWT_KEY`, `LSR_SERVICE_KEY`) come from `.env` or environment variables, never from source.

For every request the API takes the user id from the validated token, and the connection sets `SESSION_CONTEXT` read-only, and a SQL Server **security policy** filters sales, stock, lost sales and
recommendations by the stores the user may see. The check lives in the database, so every query, view and the
PDF report are scoped automatically. Customer phone and e-mail are masked for non-HQ users through `retail.vw_CustomerSafe`.

| Demo user | Role | Sees |
|---|---|---|
| `hq.admin` | Head office | All 28 stores; can run detection and classification |
| `bolge.icanadolu` | Regional manager | 8 Central Anatolia stores |
| `magaza.kizilay` | Store manager | Ankara Kızılay |
| `magaza.kadikoy` | Store manager | İstanbul Kadıköy |

All demo accounts use the password `Demo2026!`.

<img src="docs/images/login.png" alt="Sign-in page" width="480">

Approving a recommendation outside your stores returns 404, deciding twice returns 409, and only head office may trigger detection (403 otherwise).

## Synthetic data and hidden scenarios

`LostSales.DataGenerator` builds a deterministic retail chain (seed 42): 28 stores in 7 physical regions plus online
(including 3 stores in the Gulf), 160 products × 5 sizes, 120 days of POS sales, daily stock snapshots, web events and complaints.
Some problems are planted on purpose to check that the system finds them:

| Planted scenario | What the system finds |
|---|---|
| Head office allocates sizes with one flat curve; real demand differs by region (larger sizes in the Gulf and Southeast) | Size heatmap: Gulf 42 under-served by **+2.1 points**, Southeast 40 by +0.7 |
| "Siyah Triko Elbise" runs out in Ankara Kızılay while İstanbul Kadıköy is over-stocked | Top recommendations every run: **Kadıköy → Kızılay**, several sizes between 36 and 42 |
| "Bordo Deri Ceket" goes viral online in the last 3 weeks | #1 lost product of the week |
| 12% of products lose warehouse replenishment late in the season | Rising daily lost revenue trend |

`stream` plays the next business day live (10:00–22:00 compressed into a few minutes): in-stock demand becomes sales,
store stockouts leave no trace, online stockouts produce clicks and abandoned carts, and the console prints
stockouts and lost sales as they happen.

## Quick start

Requires the .NET 9 SDK and Docker.

```bash
cp .env.example .env                                            # set MSSQL_SA_PASSWORD, LSR_JWT_KEY, LSR_SERVICE_KEY
docker compose up -d sqlserver
dotnet run --project tools/LostSales.DataGenerator -- reset     # schema + 120 days of history (~20 s)
dotnet run --project src/LostSales.Worker -- --Worker:RunOnce=true   # first detection run + weekly PDF in reports/
dotnet run --project src/LostSales.Api                          # http://localhost:5080/scalar
dotnet run --project src/LostSales.Web                          # http://localhost:5090 (sign in as hq.admin / Demo2026!)
```

Then:

1. Open the dashboard and switch users in the top-right corner to see row-level security at work.
2. Play a live day in another terminal: `dotnet run --project tools/LostSales.DataGenerator -- stream 3`
3. Press **Tespiti şimdi çalıştır** to turn the new day into recommendations, and approve a few on **Transfer Önerileri**.
4. Download **Haftalık rapor (PDF)**.

An Anthropic API key is optional (`ANTHROPIC_API_KEY` environment variable or `Ai:ApiKey`). Without it, reasoning and
complaint classification use the deterministic fallbacks and logged AI cost stays at $0.

```bash
dotnet test                                                     # planner, classifier and prompt tests
```

## API

Interactive docs: `http://localhost:5080/scalar`. Get a token from `POST /api/auth/login`
(`{"userName":"hq.admin","password":"Demo2026!"}`) and send it as `Authorization: Bearer <token>`.

| Method | Path | Purpose |
|---|---|---|
| POST | `/api/auth/login` · GET `/api/auth/me` | Sign in (returns a JWT) · current user |
| GET | `/api/dashboard/summary` · `stores` · `regions` · `size-curve` · `products?top=` · `trend` | Figures of the latest detection run |
| GET | `/api/recommendations?status=&storeId=&top=` · `/api/recommendations/{id}` | Transfer recommendations |
| POST | `/api/recommendations/{id}/approve` · `/reject` | Decide; approval creates a transfer request |
| POST | `/api/detection/run` | Run detection now (head office / service key) |
| GET | `/api/detection/runs` | Run history |
| POST | `/api/complaints/classify?limit=` | Classify new complaints |
| GET | `/api/complaints/summary` · `/api/insights/demand-gaps` | Customer voice |
| GET | `/api/ai/usage?days=` | AI calls, tokens and cost per feature |
| GET | `/api/reports/weekly` | Weekly executive PDF |
| GET | `/api/users` · `/health` | Users (HQ only), health check |

## Tech stack

| Area | Technology |
|---|---|
| Language / runtime | C# 13, .NET 9 |
| Backend | ASP.NET Core Web API (controllers), Worker Service, OpenAPI + Scalar |
| Database | SQL Server 2022 in Docker; DbUp migrations; window functions, stored procedure, views, Row-Level Security |
| Data access | Dapper, SqlBulkCopy |
| AI | Claude (Haiku 5.5) through `Microsoft.Extensions.AI` `IChatClient`, Anthropic C# SDK |
| Dashboard | Blazor Server (interactive), SVG charts, Leaflet + OpenStreetMap |
| Reporting | QuestPDF |
| Tests | xUnit |

## Repository layout

```
src/
  LostSales.Core/            Domain, planner, detection orchestration, AI contracts and fallbacks
  LostSales.Infrastructure/  SQL access, row-level security context, Claude client, reporting
  LostSales.Api/             REST API
  LostSales.Worker/          Nightly detection and weekly report
  LostSales.Web/             Blazor dashboard
tools/
  LostSales.DataGenerator/   Migrations, synthetic history, live event stream
tests/
  LostSales.Tests/
database/migrations/         Schema, views, detection procedure, security policy
docs/images/                 Screenshots
```

## Limitations

- Demand for an out-of-stock size is assumed lost, not substituted by another size or color. Real substitution would lower the estimate.
- The live stream does not deliver stock during the day, so a streamed day looks worse than a typical historical day.
- Recommendations are not re-checked against stock that changes after the run; approval creates a transfer request, not a shipment.
- Sign-in uses a local user table with demo passwords shown on the login page. In production this would be Entra ID / SSO with the same user-to-store mapping.

## Disclaimer

All data is **synthetic**. Stores, products, customers and complaints are generated; any resemblance to a real retailer's figures is coincidental.

## License

[MIT](LICENSE). QuestPDF is used under its [Community license](https://www.questpdf.com/license/). Map tiles © OpenStreetMap contributors.
