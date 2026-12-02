/*
  0001 - Retail (ERP-like) source schema
  Models the data a fashion retailer typically has in its ERP / POS / e-commerce systems.
  All data loaded into these tables is synthetic.
*/

CREATE SCHEMA retail;
GO

CREATE TABLE retail.Region (
    RegionId    INT IDENTITY PRIMARY KEY,
    RegionCode  VARCHAR(10)   NOT NULL UNIQUE,
    RegionName  NVARCHAR(100) NOT NULL
);

CREATE TABLE retail.Store (
    StoreId     INT IDENTITY PRIMARY KEY,
    StoreCode   VARCHAR(10)   NOT NULL UNIQUE,
    StoreName   NVARCHAR(100) NOT NULL,
    City        NVARCHAR(50)  NOT NULL,
    RegionId    INT           NOT NULL REFERENCES retail.Region(RegionId),
    StoreType   VARCHAR(20)   NOT NULL CONSTRAINT CK_Store_Type CHECK (StoreType IN ('Mall','Street','Outlet','Online')),
    AreaSqm     INT           NULL,
    Latitude    DECIMAL(9,6)  NULL,
    Longitude   DECIMAL(9,6)  NULL,
    OpenedOn    DATE          NOT NULL,
    IsActive    BIT           NOT NULL DEFAULT 1
);

CREATE TABLE retail.Category (
    CategoryId   INT IDENTITY PRIMARY KEY,
    CategoryCode VARCHAR(10)   NOT NULL UNIQUE,
    CategoryName NVARCHAR(100) NOT NULL
);

CREATE TABLE retail.Product (
    ProductId    INT IDENTITY PRIMARY KEY,
    ProductCode  VARCHAR(20)   NOT NULL UNIQUE,
    ProductName  NVARCHAR(150) NOT NULL,
    CategoryId   INT           NOT NULL REFERENCES retail.Category(CategoryId),
    Brand        NVARCHAR(50)  NOT NULL,
    Season       VARCHAR(10)   NOT NULL,          -- e.g. AW26, SS26
    ColorName    NVARCHAR(50)  NOT NULL,
    RetailPrice  DECIMAL(10,2) NOT NULL,
    UnitCost     DECIMAL(10,2) NOT NULL
);

-- One row per product + size (SKU)
CREATE TABLE retail.ProductVariant (
    VariantId    INT IDENTITY PRIMARY KEY,
    ProductId    INT          NOT NULL REFERENCES retail.Product(ProductId),
    SizeCode     VARCHAR(10)  NOT NULL,            -- 34, 36, 38 ... or S, M, L
    SizeOrder    TINYINT      NOT NULL,
    Barcode      VARCHAR(20)  NOT NULL UNIQUE,
    CONSTRAINT UQ_Variant UNIQUE (ProductId, SizeCode)
);

CREATE TABLE retail.Customer (
    CustomerId    INT IDENTITY PRIMARY KEY,
    CustomerCode  VARCHAR(20)   NOT NULL UNIQUE,
    FullName      NVARCHAR(100) NOT NULL,
    Phone         VARCHAR(20)   NULL,              -- PII: masked for non-privileged roles
    Email         VARCHAR(100)  NULL,              -- PII
    HomeStoreId   INT           NULL REFERENCES retail.Store(StoreId),
    BirthDate     DATE          NULL,
    LoyaltyTier   VARCHAR(10)   NOT NULL DEFAULT 'Standard',
    MarketingOptIn BIT          NOT NULL DEFAULT 0,
    CreatedOn     DATE          NOT NULL
);

-- End-of-day stock per store and SKU
CREATE TABLE retail.InventoryDaily (
    SnapshotDate DATE NOT NULL,
    StoreId      INT  NOT NULL REFERENCES retail.Store(StoreId),
    VariantId    INT  NOT NULL REFERENCES retail.ProductVariant(VariantId),
    OnHandQty    INT  NOT NULL,
    CONSTRAINT PK_InventoryDaily PRIMARY KEY (SnapshotDate, StoreId, VariantId)
);

-- POS and e-commerce sales (one row per line)
CREATE TABLE retail.SalesLine (
    SalesLineId  BIGINT IDENTITY PRIMARY KEY,
    ReceiptNo    VARCHAR(30)   NOT NULL,
    SaleDate     DATE          NOT NULL,
    StoreId      INT           NOT NULL REFERENCES retail.Store(StoreId),
    VariantId    INT           NOT NULL REFERENCES retail.ProductVariant(VariantId),
    CustomerId   INT           NULL REFERENCES retail.Customer(CustomerId),
    Channel      VARCHAR(10)   NOT NULL CONSTRAINT CK_Sales_Channel CHECK (Channel IN ('POS','ECOM')),
    Qty          INT           NOT NULL,
    NetAmount    DECIMAL(12,2) NOT NULL
);
CREATE INDEX IX_SalesLine_Date_Store_Variant ON retail.SalesLine (SaleDate, StoreId, VariantId) INCLUDE (Qty, NetAmount);

CREATE TABLE retail.InventoryTransfer (
    TransferId    INT IDENTITY PRIMARY KEY,
    FromStoreId   INT          NOT NULL REFERENCES retail.Store(StoreId),
    ToStoreId     INT          NOT NULL REFERENCES retail.Store(StoreId),
    VariantId     INT          NOT NULL REFERENCES retail.ProductVariant(VariantId),
    Qty           INT          NOT NULL,
    Status        VARCHAR(15)  NOT NULL DEFAULT 'Requested',
    RequestedAt   DATETIME2(0) NOT NULL DEFAULT SYSUTCDATETIME(),
    SourceRecommendationId INT NULL
);
GO

/* ---------- E-commerce / web analytics events ---------- */
CREATE SCHEMA ecom;
GO

-- Site searches (zero-result searches are a lost-demand signal)
CREATE TABLE ecom.SearchEvent (
    SearchEventId BIGINT IDENTITY PRIMARY KEY,
    OccurredAt    DATETIME2(0)  NOT NULL,
    SessionId     VARCHAR(40)   NOT NULL,
    CustomerId    INT           NULL REFERENCES retail.Customer(CustomerId),
    QueryText     NVARCHAR(200) NOT NULL,
    ResultCount   INT           NOT NULL,
    MatchedProductId INT        NULL REFERENCES retail.Product(ProductId)
);

-- Product page: user tried to select a size that was out of stock
CREATE TABLE ecom.SizeUnavailableEvent (
    EventId      BIGINT IDENTITY PRIMARY KEY,
    OccurredAt   DATETIME2(0) NOT NULL,
    SessionId    VARCHAR(40)  NOT NULL,
    CustomerId   INT          NULL REFERENCES retail.Customer(CustomerId),
    VariantId    INT          NOT NULL REFERENCES retail.ProductVariant(VariantId),
    NotifyMeRequested BIT     NOT NULL DEFAULT 0
);

CREATE TABLE ecom.CartAbandonment (
    CartId       BIGINT IDENTITY PRIMARY KEY,
    AbandonedAt  DATETIME2(0)  NOT NULL,
    SessionId    VARCHAR(40)   NOT NULL,
    CustomerId   INT           NULL REFERENCES retail.Customer(CustomerId),
    VariantId    INT           NOT NULL REFERENCES retail.ProductVariant(VariantId),
    Qty          INT           NOT NULL,
    Reason       VARCHAR(30)   NULL      -- e.g. OUT_OF_STOCK_AT_CHECKOUT, UNKNOWN
);
GO

/* ---------- Customer voice ---------- */
CREATE SCHEMA cx;
GO

CREATE TABLE cx.CustomerComplaint (
    ComplaintId   INT IDENTITY PRIMARY KEY,
    ReceivedAt    DATETIME2(0)   NOT NULL,
    Source        VARCHAR(20)    NOT NULL,   -- CallCenter, Web, Social
    CustomerId    INT            NULL REFERENCES retail.Customer(CustomerId),
    StoreId       INT            NULL REFERENCES retail.Store(StoreId),
    Body          NVARCHAR(2000) NOT NULL,
    -- Filled by the AI classifier
    AiCategory    VARCHAR(30)    NULL,       -- SIZE_UNAVAILABLE, STOCKOUT, RETURN, GIFT_CARD, QUALITY, DELIVERY, OTHER
    AiProductHint NVARCHAR(150)  NULL,
    AiSizeHint    VARCHAR(10)    NULL,
    AiClassifiedAt DATETIME2(0)  NULL
);
