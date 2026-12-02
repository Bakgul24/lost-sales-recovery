/*
  0003 - Lost sales analytical layer

  Method (stockout-based lost sales):
    A SKU is "out of stock" in a store on day D if it opened and closed at 0 with no sales.
    Baseline demand = average units sold per *in-stock* day over the previous 56 days (min. 14 days),
    carried forward during long stockouts.
    Lost units on a stockout day = baseline demand.

  These views are also the "data definitions" an AI assistant can safely query.
*/

-- Supports the per store x SKU time-series window functions below
CREATE INDEX IX_InventoryDaily_Store_Variant_Date
    ON retail.InventoryDaily (StoreId, VariantId, SnapshotDate) INCLUDE (OnHandQty);

-- Tunable model parameters (conversion rates, thresholds), editable without redeploy
CREATE TABLE analytics.ModelParameter (
    Name        VARCHAR(50)   NOT NULL PRIMARY KEY,
    Value       DECIMAL(10,4) NOT NULL,
    Description NVARCHAR(300) NOT NULL
);

INSERT INTO analytics.ModelParameter (Name, Value, Description) VALUES
 ('SizeUnavailableConversion', 0.18,  N'Share of size-unavailable clicks that would have converted to a sale'),
 ('CartAbandonConversion',     0.35,  N'Share of out-of-stock cart abandonments that would have converted'),
 ('MinWeeksOfCoverDonor',      6,     N'A store can donate stock only if it holds more than this many weeks of cover'),
 ('TargetWeeksOfCover',        3,     N'Stock target (weeks) for the receiving store');
GO

/* Daily grid per store x SKU: opening stock, units sold, stockout flag, baseline demand */
CREATE VIEW analytics.vw_StoreSkuDaily
AS
WITH daily AS (
    SELECT
        i.SnapshotDate                     AS BusinessDate,
        i.StoreId,
        i.VariantId,
        i.OnHandQty                        AS ClosingQty,
        LAG(i.OnHandQty) OVER (PARTITION BY i.StoreId, i.VariantId ORDER BY i.SnapshotDate) AS OpeningQty,
        ISNULL(s.UnitsSold, 0)             AS UnitsSold
    FROM retail.InventoryDaily i
    LEFT JOIN (
        SELECT SaleDate, StoreId, VariantId, SUM(Qty) AS UnitsSold
        FROM retail.SalesLine
        GROUP BY SaleDate, StoreId, VariantId
    ) s ON s.SaleDate = i.SnapshotDate AND s.StoreId = i.StoreId AND s.VariantId = i.VariantId
),
flagged AS (
    -- Out of stock for the whole day: nothing at open, nothing received and sold, nothing at close.
    -- (A morning delivery to an empty shelf is NOT a stockout day.) This keeps the estimate conservative.
    SELECT *,
        CASE WHEN OpeningQty = 0 AND ClosingQty = 0 AND UnitsSold = 0 THEN 1 ELSE 0 END AS IsStockout,
        CASE WHEN OpeningQty = 0 AND ClosingQty = 0 AND UnitsSold = 0 THEN 0 ELSE 1 END AS IsInStock
    FROM daily
    WHERE OpeningQty IS NOT NULL
),
windowed AS (
    SELECT *,
        SUM(CASE WHEN IsInStock = 1 THEN UnitsSold ELSE 0 END)
            OVER (PARTITION BY StoreId, VariantId ORDER BY BusinessDate ROWS BETWEEN 56 PRECEDING AND 1 PRECEDING) AS InStockUnits56,
        SUM(IsInStock)
            OVER (PARTITION BY StoreId, VariantId ORDER BY BusinessDate ROWS BETWEEN 56 PRECEDING AND 1 PRECEDING) AS InStockDays56
    FROM flagged
),
rated AS (
    -- Average units per in-stock day over the previous 56 days (excludes today).
    -- Requires >= 14 in-stock days: short histories overstate demand for slow movers
    -- (a single unit that sold on day 2 is not a 0.5-units-a-day SKU).
    SELECT *,
        CAST(CASE WHEN InStockDays56 >= 14 THEN InStockUnits56 * 1.0 / InStockDays56 END AS DECIMAL(10,3)) AS RawBaseline
    FROM windowed
)
SELECT
    BusinessDate, StoreId, VariantId, OpeningQty, ClosingQty, UnitsSold, IsStockout, InStockDays56,
    -- During long stockouts the window runs out of in-stock days: carry the last known demand forward
    LAST_VALUE(RawBaseline) IGNORE NULLS
        OVER (PARTITION BY StoreId, VariantId ORDER BY BusinessDate ROWS BETWEEN UNBOUNDED PRECEDING AND CURRENT ROW)
        AS BaselineDailyDemand
FROM rated;
GO

/* Current position per store x SKU (latest snapshot) - input for the transfer planner */
CREATE VIEW analytics.vw_StoreSkuPosition
AS
WITH latest AS (
    SELECT MAX(BusinessDate) AS AsOf FROM analytics.vw_StoreSkuDaily
),
recent AS (
    SELECT d.StoreId, d.VariantId,
           SUM(d.IsStockout) AS StockoutDays14,
           SUM(d.UnitsSold)  AS UnitsSold14
    FROM analytics.vw_StoreSkuDaily d CROSS JOIN latest l
    WHERE d.BusinessDate > DATEADD(DAY, -14, l.AsOf)
    GROUP BY d.StoreId, d.VariantId
)
SELECT
    d.BusinessDate        AS AsOfDate,
    d.StoreId,
    st.StoreCode,
    st.StoreName,
    st.RegionId,
    d.VariantId,
    p.ProductId,
    p.ProductCode,
    p.ProductName,
    v.SizeCode,
    p.RetailPrice,
    d.ClosingQty          AS OnHandQty,
    ISNULL(d.BaselineDailyDemand, 0) AS AvgDailyDemand,
    r.StockoutDays14,
    r.UnitsSold14,
    CAST(CASE WHEN ISNULL(d.BaselineDailyDemand, 0) = 0 THEN NULL
              ELSE d.ClosingQty / (d.BaselineDailyDemand * 7) END AS DECIMAL(10,2)) AS WeeksOfCover
FROM analytics.vw_StoreSkuDaily d
CROSS JOIN latest l
JOIN recent r                ON r.StoreId = d.StoreId AND r.VariantId = d.VariantId
JOIN retail.Store st         ON st.StoreId = d.StoreId
JOIN retail.ProductVariant v ON v.VariantId = d.VariantId
JOIN retail.Product p        ON p.ProductId = v.ProductId
WHERE d.BusinessDate = l.AsOf;
GO

/* Lost sales of the latest successful run, enriched for reporting */
CREATE VIEW analytics.vw_LostSalesDetail
AS
SELECT
    ls.RunId, ls.SaleDate, ls.Source, ls.LostUnits, ls.LostRevenue,
    st.StoreId, st.StoreCode, st.StoreName, st.City, rg.RegionName, st.StoreType,
    p.ProductId, p.ProductCode, p.ProductName, p.Brand, c.CategoryName,
    v.VariantId, v.SizeCode, v.SizeOrder
FROM analytics.LostSalesDaily ls
JOIN retail.Store st         ON st.StoreId = ls.StoreId
JOIN retail.Region rg        ON rg.RegionId = st.RegionId
JOIN retail.ProductVariant v ON v.VariantId = ls.VariantId
JOIN retail.Product p        ON p.ProductId = v.ProductId
JOIN retail.Category c       ON c.CategoryId = p.CategoryId
WHERE ls.RunId = (SELECT MAX(RunId) FROM analytics.DetectionRun WHERE Status = 'Succeeded');
GO

/* Zero-result searches: demand for things we don't carry (input for the "learn" layer) */
CREATE VIEW analytics.vw_DemandGapSearch
AS
SELECT
    LOWER(LTRIM(RTRIM(QueryText))) AS NormalizedQuery,
    COUNT(*)                       AS SearchCount,
    COUNT(DISTINCT SessionId)      AS Sessions,
    MIN(OccurredAt)                AS FirstSeen,
    MAX(OccurredAt)                AS LastSeen
FROM ecom.SearchEvent
WHERE ResultCount = 0
GROUP BY LOWER(LTRIM(RTRIM(QueryText)));
GO

/* Size curve: share of sales vs share of lost demand per region and size */
CREATE VIEW analytics.vw_RegionalSizeCurve
AS
WITH sold AS (
    SELECT st.RegionId, v.SizeCode, v.SizeOrder, SUM(sl.Qty) AS UnitsSold
    FROM retail.SalesLine sl
    JOIN retail.Store st         ON st.StoreId = sl.StoreId
    JOIN retail.ProductVariant v ON v.VariantId = sl.VariantId
    GROUP BY st.RegionId, v.SizeCode, v.SizeOrder
),
lost AS (
    SELECT st.RegionId, v.SizeCode, SUM(ls.LostUnits) AS LostUnits
    FROM analytics.LostSalesDaily ls
    JOIN retail.Store st         ON st.StoreId = ls.StoreId
    JOIN retail.ProductVariant v ON v.VariantId = ls.VariantId
    WHERE ls.RunId = (SELECT MAX(RunId) FROM analytics.DetectionRun WHERE Status = 'Succeeded')
    GROUP BY st.RegionId, v.SizeCode
)
SELECT
    rg.RegionName, s.SizeCode, s.SizeOrder, s.UnitsSold,
    ISNULL(l.LostUnits, 0) AS LostUnits,
    CAST(s.UnitsSold * 100.0 / SUM(s.UnitsSold) OVER (PARTITION BY s.RegionId) AS DECIMAL(5,2)) AS SalesSharePct,
    CAST((s.UnitsSold + ISNULL(l.LostUnits, 0)) * 100.0
         / SUM(s.UnitsSold + ISNULL(l.LostUnits, 0)) OVER (PARTITION BY s.RegionId) AS DECIMAL(5,2)) AS TrueDemandSharePct
FROM sold s
JOIN retail.Region rg ON rg.RegionId = s.RegionId
LEFT JOIN lost l ON l.RegionId = s.RegionId AND l.SizeCode = s.SizeCode;
GO
