/*
  0004 - Lost sales detection procedure
  Populates analytics.LostSalesDaily for a period from three signals:
    STOCKOUT          physical-store stockout days x baseline demand
    SIZE_UNAVAILABLE  e-commerce clicks on an out-of-stock size x conversion rate
    CART_ABANDON      carts abandoned because the item went out of stock x conversion rate
*/
CREATE OR ALTER PROCEDURE analytics.usp_DetectLostSales
    @RunId     INT,
    @FromDate  DATE,
    @ToDate    DATE
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @SizeConv DECIMAL(10,4) = (SELECT Value FROM analytics.ModelParameter WHERE Name = 'SizeUnavailableConversion');
    DECLARE @CartConv DECIMAL(10,4) = (SELECT Value FROM analytics.ModelParameter WHERE Name = 'CartAbandonConversion');
    DECLARE @OnlineStoreId INT = (SELECT TOP 1 StoreId FROM retail.Store WHERE StoreType = 'Online');

    BEGIN TRANSACTION;

    DELETE FROM analytics.LostSalesDaily WHERE RunId = @RunId;

    -- 1) Physical & online stockouts
    INSERT INTO analytics.LostSalesDaily (RunId, SaleDate, StoreId, VariantId, Source, LostUnits, LostRevenue)
    SELECT @RunId, d.BusinessDate, d.StoreId, d.VariantId, 'STOCKOUT',
           d.BaselineDailyDemand,
           d.BaselineDailyDemand * p.RetailPrice
    FROM analytics.vw_StoreSkuDaily d
    JOIN retail.ProductVariant v ON v.VariantId = d.VariantId
    JOIN retail.Product p        ON p.ProductId = v.ProductId
    WHERE d.BusinessDate BETWEEN @FromDate AND @ToDate
      AND d.IsStockout = 1
      AND d.BaselineDailyDemand > 0
      -- Online demand is measured by behavioural signals (2 and 3) to avoid double counting
      AND d.StoreId <> @OnlineStoreId;

    -- 2) Size-unavailable clicks on product pages
    INSERT INTO analytics.LostSalesDaily (RunId, SaleDate, StoreId, VariantId, Source, LostUnits, LostRevenue)
    SELECT @RunId, CAST(e.OccurredAt AS DATE), @OnlineStoreId, e.VariantId, 'SIZE_UNAVAILABLE',
           COUNT(DISTINCT e.SessionId) * @SizeConv,
           COUNT(DISTINCT e.SessionId) * @SizeConv * p.RetailPrice
    FROM ecom.SizeUnavailableEvent e
    JOIN retail.ProductVariant v ON v.VariantId = e.VariantId
    JOIN retail.Product p        ON p.ProductId = v.ProductId
    WHERE CAST(e.OccurredAt AS DATE) BETWEEN @FromDate AND @ToDate
    GROUP BY CAST(e.OccurredAt AS DATE), e.VariantId, p.RetailPrice;

    -- 3) Out-of-stock cart abandonment
    INSERT INTO analytics.LostSalesDaily (RunId, SaleDate, StoreId, VariantId, Source, LostUnits, LostRevenue)
    SELECT @RunId, CAST(c.AbandonedAt AS DATE), @OnlineStoreId, c.VariantId, 'CART_ABANDON',
           SUM(c.Qty) * @CartConv,
           SUM(c.Qty) * @CartConv * p.RetailPrice
    FROM ecom.CartAbandonment c
    JOIN retail.ProductVariant v ON v.VariantId = c.VariantId
    JOIN retail.Product p        ON p.ProductId = v.ProductId
    WHERE CAST(c.AbandonedAt AS DATE) BETWEEN @FromDate AND @ToDate
      AND c.Reason = 'OUT_OF_STOCK_AT_CHECKOUT'
    GROUP BY CAST(c.AbandonedAt AS DATE), c.VariantId, p.RetailPrice;

    COMMIT TRANSACTION;

    SELECT Source, SUM(LostUnits) AS LostUnits, SUM(LostRevenue) AS LostRevenue
    FROM analytics.LostSalesDaily
    WHERE RunId = @RunId
    GROUP BY Source;
END;
GO
