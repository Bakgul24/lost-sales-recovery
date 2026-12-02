/*
  0005 - Row-Level Security

  The application sets SESSION_CONTEXT right after opening a connection:
      EXEC sp_set_session_context @key = N'UserId',   @value = <id>, @read_only = 1;
      EXEC sp_set_session_context @key = N'IsSystem', @value = 1,    @read_only = 1;  -- background jobs only

  Rules:
    IsSystem = 1          -> all rows (nightly detection job)
    Role = HQ             -> all rows
    RegionalManager /
    StoreManager          -> only stores listed in security.UserStoreAccess
    no context            -> no rows (fail closed)
*/

CREATE FUNCTION security.fn_StorePredicate (@StoreId INT)
RETURNS TABLE
WITH SCHEMABINDING
AS
RETURN
    SELECT 1 AS Allowed
    WHERE CAST(SESSION_CONTEXT(N'IsSystem') AS INT) = 1
       OR EXISTS (
            SELECT 1 FROM security.AppUser u
            WHERE u.UserId = CAST(SESSION_CONTEXT(N'UserId') AS INT)
              AND u.Role = 'HQ')
       OR EXISTS (
            SELECT 1 FROM security.UserStoreAccess a
            WHERE a.UserId = CAST(SESSION_CONTEXT(N'UserId') AS INT)
              AND a.StoreId = @StoreId);
GO

-- A transfer is visible to managers of either the sending or the receiving store
CREATE FUNCTION security.fn_TransferPredicate (@FromStoreId INT, @ToStoreId INT)
RETURNS TABLE
WITH SCHEMABINDING
AS
RETURN
    SELECT 1 AS Allowed FROM security.fn_StorePredicate(@FromStoreId)
    UNION ALL
    SELECT 1 FROM security.fn_StorePredicate(@ToStoreId);
GO

CREATE SECURITY POLICY security.StoreAccessPolicy
    ADD FILTER PREDICATE security.fn_StorePredicate(StoreId)               ON retail.SalesLine,
    ADD FILTER PREDICATE security.fn_StorePredicate(StoreId)               ON retail.InventoryDaily,
    ADD FILTER PREDICATE security.fn_StorePredicate(StoreId)               ON analytics.LostSalesDaily,
    ADD FILTER PREDICATE security.fn_StorePredicate(StoreId)               ON analytics.WinbackMessage,
    ADD FILTER PREDICATE security.fn_TransferPredicate(FromStoreId, ToStoreId) ON analytics.TransferRecommendation
WITH (STATE = ON, SCHEMABINDING = ON);
GO

/* PII-safe customer view: contact details are visible only to HQ and system jobs */
CREATE VIEW retail.vw_CustomerSafe
AS
SELECT
    c.CustomerId, c.CustomerCode, c.FullName, c.HomeStoreId, c.LoyaltyTier, c.MarketingOptIn,
    CASE WHEN x.CanSeePii = 1 THEN c.Phone
         ELSE CONCAT(LEFT(c.Phone, 4), '*****', RIGHT(c.Phone, 2)) END AS Phone,
    CASE WHEN x.CanSeePii = 1 THEN c.Email
         ELSE CONCAT(LEFT(c.Email, 2), '***@', SUBSTRING(c.Email, CHARINDEX('@', c.Email) + 1, 100)) END AS Email
FROM retail.Customer c
CROSS APPLY (
    SELECT CASE WHEN CAST(SESSION_CONTEXT(N'IsSystem') AS INT) = 1
                  OR EXISTS (SELECT 1 FROM security.AppUser u
                             WHERE u.UserId = CAST(SESSION_CONTEXT(N'UserId') AS INT) AND u.Role = 'HQ')
                THEN 1 ELSE 0 END AS CanSeePii
) x;
GO
