/*
  0002 - Analytics schema
  Tables written by the Lost Sales Recovery system itself.
*/

CREATE SCHEMA analytics;
GO

-- One row per detection run (nightly job or manual trigger)
CREATE TABLE analytics.DetectionRun (
    RunId        INT IDENTITY PRIMARY KEY,
    StartedAt    DATETIME2(0) NOT NULL DEFAULT SYSUTCDATETIME(),
    FinishedAt   DATETIME2(0) NULL,
    PeriodStart  DATE         NOT NULL,
    PeriodEnd    DATE         NOT NULL,
    TriggeredBy  VARCHAR(30)  NOT NULL,     -- Worker, n8n, Manual
    Status       VARCHAR(15)  NOT NULL DEFAULT 'Running',
    ErrorMessage NVARCHAR(1000) NULL
);

-- Estimated lost demand per day / store / SKU / signal source
CREATE TABLE analytics.LostSalesDaily (
    RunId         INT           NOT NULL REFERENCES analytics.DetectionRun(RunId),
    SaleDate      DATE          NOT NULL,
    StoreId       INT           NOT NULL REFERENCES retail.Store(StoreId),
    VariantId     INT           NOT NULL REFERENCES retail.ProductVariant(VariantId),
    Source        VARCHAR(20)   NOT NULL,  -- STOCKOUT, ZERO_RESULT_SEARCH, SIZE_UNAVAILABLE, CART_ABANDON
    LostUnits     DECIMAL(10,2) NOT NULL,
    LostRevenue   DECIMAL(12,2) NOT NULL,
    CONSTRAINT PK_LostSalesDaily PRIMARY KEY (RunId, SaleDate, StoreId, VariantId, Source)
);

CREATE TABLE analytics.TransferRecommendation (
    RecommendationId INT IDENTITY PRIMARY KEY,
    RunId           INT           NOT NULL REFERENCES analytics.DetectionRun(RunId),
    CreatedAt       DATETIME2(0)  NOT NULL DEFAULT SYSUTCDATETIME(),
    FromStoreId     INT           NOT NULL REFERENCES retail.Store(StoreId),
    ToStoreId       INT           NOT NULL REFERENCES retail.Store(StoreId),
    VariantId       INT           NOT NULL REFERENCES retail.ProductVariant(VariantId),
    Qty             INT           NOT NULL,
    ExpectedRevenue DECIMAL(12,2) NOT NULL,
    PriorityScore   DECIMAL(6,2)  NOT NULL,
    AiReasoning     NVARCHAR(2000) NULL,   -- LLM-generated explanation for the manager
    Status          VARCHAR(15)   NOT NULL DEFAULT 'Pending'
                    CONSTRAINT CK_Reco_Status CHECK (Status IN ('Pending','Approved','Rejected','Expired','Executed')),
    DecidedBy       NVARCHAR(100) NULL,
    DecidedAt       DATETIME2(0)  NULL
);

-- Personalised messages for customers whose demand we missed
CREATE TABLE analytics.WinbackMessage (
    MessageId     INT IDENTITY PRIMARY KEY,
    RunId         INT            NOT NULL REFERENCES analytics.DetectionRun(RunId),
    CustomerId    INT            NOT NULL REFERENCES retail.Customer(CustomerId),
    VariantId     INT            NOT NULL REFERENCES retail.ProductVariant(VariantId),
    StoreId       INT            NOT NULL REFERENCES retail.Store(StoreId),
    Channel       VARCHAR(10)    NOT NULL,  -- SMS, EMAIL, PUSH
    MessageText   NVARCHAR(1000) NOT NULL,
    Status        VARCHAR(15)    NOT NULL DEFAULT 'Draft',  -- Draft, Sent, Converted
    CreatedAt     DATETIME2(0)   NOT NULL DEFAULT SYSUTCDATETIME(),
    ConvertedSalesLineId BIGINT  NULL
);

-- Every LLM call is logged for cost and quality tracking
CREATE TABLE analytics.AiUsageLog (
    UsageId       BIGINT IDENTITY PRIMARY KEY,
    CalledAt      DATETIME2(0)   NOT NULL DEFAULT SYSUTCDATETIME(),
    Feature       VARCHAR(40)    NOT NULL,  -- TRANSFER_REASONING, COMPLAINT_CLASSIFIER, WINBACK_COPY, REPORT_SUMMARY
    Model         VARCHAR(60)    NOT NULL,
    InputTokens   INT            NOT NULL,
    OutputTokens  INT            NOT NULL,
    CacheReadTokens INT          NOT NULL DEFAULT 0,
    CostUsd       DECIMAL(12,6)  NOT NULL,
    LatencyMs     INT            NOT NULL,
    Succeeded     BIT            NOT NULL,
    ErrorMessage  NVARCHAR(500)  NULL
);
CREATE INDEX IX_AiUsageLog_CalledAt ON analytics.AiUsageLog (CalledAt) INCLUDE (Feature, CostUsd);
GO

/* ---------- Application users (for Row-Level Security) ---------- */
CREATE SCHEMA security;
GO

CREATE TABLE security.AppUser (
    UserId     INT IDENTITY PRIMARY KEY,
    UserName   VARCHAR(50)   NOT NULL UNIQUE,
    FullName   NVARCHAR(100) NOT NULL,
    Role       VARCHAR(20)   NOT NULL CONSTRAINT CK_AppUser_Role
               CHECK (Role IN ('HQ','RegionalManager','StoreManager'))
);

-- Which stores a user may see. HQ users need no rows (they see everything).
CREATE TABLE security.UserStoreAccess (
    UserId   INT NOT NULL REFERENCES security.AppUser(UserId),
    StoreId  INT NOT NULL REFERENCES retail.Store(StoreId),
    CONSTRAINT PK_UserStoreAccess PRIMARY KEY (UserId, StoreId)
);
