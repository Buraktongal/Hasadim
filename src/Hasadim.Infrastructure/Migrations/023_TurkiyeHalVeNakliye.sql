-- Türkiye geneli hal fiyatı (Ticaret Bakanlığı Hal Kayıt Sistemi): en düşük/en yüksek yayımlanmaz, işlem hacmi yayımlanır.
ALTER TABLE dbo.MarketPrices ALTER COLUMN MinPrice decimal(18,2) NULL;
ALTER TABLE dbo.MarketPrices ALTER COLUMN MaxPrice decimal(18,2) NULL;
ALTER TABLE dbo.MarketPrices ADD Hacim decimal(18,2) NULL;

-- Yeni faaliyetler: nakliyeci (yük ilanlarından haberdar edilir) ve komisyoncu.
ALTER TABLE dbo.UserProfiles DROP CONSTRAINT CK_Profile_Activity;
ALTER TABLE dbo.UserProfiles ADD CONSTRAINT CK_Profile_Activity CHECK(Activity IN ('Producer','Buyer','Trader','Cooperative','Other','Carrier','Broker'));
