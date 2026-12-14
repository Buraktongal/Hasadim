SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET ANSI_WARNINGS ON;
SET ARITHABORT ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET NUMERIC_ROUNDABORT OFF;

-- Talepler: 0 alım talebi (alıcı ürün arar), 1 nakliye (yük taşıtılır), 2 açık artırma (satıcı toplu satar).
-- Üçü de "bir kişi yayımlar, diğerleri teklif verir" biçiminde çalıştığı için aynı tabloları kullanır.
CREATE TABLE dbo.TradeRequests (
    Id uniqueidentifier NOT NULL PRIMARY KEY NONCLUSTERED,
    Kind tinyint NOT NULL CONSTRAINT CK_TradeRequests_Kind CHECK (Kind BETWEEN 0 AND 2),
    OwnerId uniqueidentifier NOT NULL REFERENCES dbo.Users(Id),
    Title nvarchar(200) NOT NULL,
    Kategori nvarchar(20) NULL,
    Urun nvarchar(100) NOT NULL,
    Cesit nvarchar(100) NULL,
    Miktar decimal(18,2) NOT NULL CONSTRAINT CK_TradeRequests_Miktar CHECK (Miktar > 0),
    Birim nvarchar(10) NOT NULL CONSTRAINT CK_TradeRequests_Birim CHECK (Birim IN (N'kg', N'ton', N'balya')),
    -- Alımda hedef birim fiyat, nakliyede hedef toplam ücret (isteğe bağlı); artırmada başlangıç fiyatı (toplam).
    Fiyat decimal(18,2) NULL,
    MinArtis decimal(18,2) NULL,
    Il nvarchar(100) NOT NULL,
    Ilce nvarchar(100) NOT NULL,
    VarisIl nvarchar(100) NULL,
    VarisIlce nvarchar(100) NULL,
    Tarih date NULL,
    Aciklama nvarchar(2000) NOT NULL,
    -- 0 açık, 1 tamamlandı, 2 iptal, 3 süresi doldu
    Status tinyint NOT NULL CONSTRAINT DF_TradeRequests_Status DEFAULT 0 CONSTRAINT CK_TradeRequests_Status CHECK (Status BETWEEN 0 AND 3),
    Hidden bit NOT NULL CONSTRAINT DF_TradeRequests_Hidden DEFAULT 0,
    EndsAt datetime2 NOT NULL,
    CreatedAt datetime2 NOT NULL CONSTRAINT DF_TradeRequests_CreatedAt DEFAULT SYSUTCDATETIME()
);
CREATE CLUSTERED INDEX IX_TradeRequests_Created ON dbo.TradeRequests(CreatedAt DESC, Id);
CREATE INDEX IX_TradeRequests_Owner ON dbo.TradeRequests(OwnerId, CreatedAt DESC);
EXEC(N'CREATE INDEX IX_TradeRequests_Open ON dbo.TradeRequests(Kind, EndsAt) INCLUDE(Urun, Il) WHERE Status = 0');

-- Teklif durumu: 0 bekliyor (artırmada: en yüksek), 1 kabul, 2 ret, 3 geri çekildi, 4 geçildi (artırma)
CREATE TABLE dbo.TradeBids (
    Id uniqueidentifier NOT NULL PRIMARY KEY NONCLUSTERED,
    RequestId uniqueidentifier NOT NULL REFERENCES dbo.TradeRequests(Id),
    BidderId uniqueidentifier NOT NULL REFERENCES dbo.Users(Id),
    Amount decimal(18,2) NOT NULL CONSTRAINT CK_TradeBids_Amount CHECK (Amount > 0),
    Quantity decimal(18,2) NULL CONSTRAINT CK_TradeBids_Quantity CHECK (Quantity IS NULL OR Quantity > 0),
    Note nvarchar(500) NULL,
    Status tinyint NOT NULL CONSTRAINT DF_TradeBids_Status DEFAULT 0 CONSTRAINT CK_TradeBids_Status CHECK (Status BETWEEN 0 AND 4),
    CreatedAt datetime2 NOT NULL CONSTRAINT DF_TradeBids_CreatedAt DEFAULT SYSUTCDATETIME(),
    RespondedAt datetime2 NULL
);
CREATE CLUSTERED INDEX IX_TradeBids_Request ON dbo.TradeBids(RequestId, CreatedAt DESC, Id);
CREATE INDEX IX_TradeBids_Bidder ON dbo.TradeBids(BidderId, CreatedAt DESC);
EXEC(N'CREATE UNIQUE INDEX UX_TradeBids_Pending ON dbo.TradeBids(RequestId, BidderId) WHERE Status = 0');

-- Karşı teklif (Offers.Status = 4): satıcı yeni fiyat önerir, alıcı kabul veya reddeder.
ALTER TABLE dbo.Offers ADD CounterAmount decimal(18,2) NULL CONSTRAINT CK_Offers_Counter CHECK (CounterAmount IS NULL OR CounterAmount > 0);
ALTER TABLE dbo.Offers DROP CONSTRAINT CK_Offers_Status;
ALTER TABLE dbo.Offers ADD CONSTRAINT CK_Offers_Status CHECK (Status BETWEEN 0 AND 4);
DROP INDEX UX_Offers_Pending ON dbo.Offers;
EXEC(N'CREATE UNIQUE INDEX UX_Offers_Pending ON dbo.Offers(ListingId, BuyerId) WHERE Status IN (0, 4)');

-- Puan ve yorum: yalnızca kabul edilmiş bir teklifin iki tarafı, birbirini bir kez değerlendirir.
-- SourceId: dbo.Offers.Id veya dbo.TradeBids.Id
CREATE TABLE dbo.Reviews (
    Id uniqueidentifier NOT NULL PRIMARY KEY NONCLUSTERED,
    SourceId uniqueidentifier NOT NULL,
    AuthorId uniqueidentifier NOT NULL REFERENCES dbo.Users(Id),
    TargetId uniqueidentifier NOT NULL REFERENCES dbo.Users(Id),
    Stars tinyint NOT NULL CONSTRAINT CK_Reviews_Stars CHECK (Stars BETWEEN 1 AND 5),
    Comment nvarchar(500) NULL,
    Hidden bit NOT NULL CONSTRAINT DF_Reviews_Hidden DEFAULT 0,
    CreatedAt datetime2 NOT NULL CONSTRAINT DF_Reviews_CreatedAt DEFAULT SYSUTCDATETIME(),
    CONSTRAINT UX_Reviews_Once UNIQUE (SourceId, AuthorId),
    CONSTRAINT CK_Reviews_Self CHECK (AuthorId <> TargetId)
);
CREATE CLUSTERED INDEX IX_Reviews_Target ON dbo.Reviews(TargetId, CreatedAt DESC, Id);

-- Belgeyle doğrulama. Belge dosyası karar verilince silinir; yalnızca sonuç saklanır.
-- VerifiedName: rozet, doğrulanan ada verilir; üye adını değiştirirse rozet kendiliğinden düşer.
CREATE TABLE dbo.Verifications (
    Id uniqueidentifier NOT NULL PRIMARY KEY,
    UserId uniqueidentifier NOT NULL REFERENCES dbo.Users(Id),
    Kind nvarchar(20) NOT NULL CONSTRAINT CK_Verifications_Kind CHECK (Kind IN (N'VergiLevhasi', N'CKS')),
    VerifiedName nvarchar(300) NOT NULL,
    FileName nvarchar(100) NULL,
    -- 0 bekliyor, 1 onaylandı, 2 reddedildi, 3 kaldırıldı
    Status tinyint NOT NULL CONSTRAINT DF_Verifications_Status DEFAULT 0 CONSTRAINT CK_Verifications_Status CHECK (Status BETWEEN 0 AND 3),
    Note nvarchar(500) NULL,
    CreatedAt datetime2 NOT NULL CONSTRAINT DF_Verifications_CreatedAt DEFAULT SYSUTCDATETIME(),
    DecidedAt datetime2 NULL,
    DecidedBy uniqueidentifier NULL REFERENCES dbo.Users(Id)
);
CREATE INDEX IX_Verifications_User ON dbo.Verifications(UserId, Status);
EXEC(N'CREATE UNIQUE INDEX UX_Verifications_Pending ON dbo.Verifications(UserId) WHERE Status = 0');
EXEC(N'CREATE VIEW dbo.VerifiedUsers AS
    SELECT DISTINCT v.UserId FROM dbo.Verifications v
    JOIN dbo.Users u ON u.Id = v.UserId JOIN dbo.UserProfiles p ON p.UserId = v.UserId
    WHERE v.Status = 1 AND v.VerifiedName = CONCAT(u.DisplayName, N''|'', p.BusinessName)');
EXEC(N'CREATE VIEW dbo.UserRatings AS
    SELECT TargetId AS UserId, CAST(AVG(CAST(Stars AS decimal(4,2))) AS decimal(3,1)) AS Rating, COUNT(*) AS ReviewCount
    FROM dbo.Reviews WHERE Hidden = 0 GROUP BY TargetId');

-- Hal fiyatları (İzmir Büyükşehir Belediyesi Açık Veri Portalı, CC BY 4.0).
CREATE TABLE dbo.MarketPrices (
    Source nvarchar(20) NOT NULL,
    Day date NOT NULL,
    Name nvarchar(100) NOT NULL,
    Birim nvarchar(10) NOT NULL,
    Urun nvarchar(100) NULL,
    MinPrice decimal(18,2) NOT NULL,
    MaxPrice decimal(18,2) NOT NULL,
    AvgPrice decimal(18,2) NOT NULL,
    CONSTRAINT PK_MarketPrices PRIMARY KEY (Source, Day, Name, Birim)
);
CREATE INDEX IX_MarketPrices_Urun ON dbo.MarketPrices(Urun, Day);

-- Telefona anlık bildirim: cihaz anahtarları ve gönderildi işareti.
CREATE TABLE dbo.PushTokens (
    Token nvarchar(200) NOT NULL PRIMARY KEY,
    UserId uniqueidentifier NOT NULL REFERENCES dbo.Users(Id),
    CreatedAt datetime2 NOT NULL CONSTRAINT DF_PushTokens_CreatedAt DEFAULT SYSUTCDATETIME()
);
CREATE INDEX IX_PushTokens_User ON dbo.PushTokens(UserId);
ALTER TABLE dbo.Notifications ADD PushedAt datetime2 NULL;

-- Öne çıkan ilan: yönetici belirli bir süre için işaretler.
ALTER TABLE dbo.Listings ADD FeaturedUntil datetime2 NULL;
