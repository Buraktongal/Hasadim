namespace Hasadim.Infrastructure.Repositories;

// İlanı siler (mesaj geçmişi için satır kalır), fotoğraf kayıtlarını kaldırır ve
// başka ilanın kullanmadığı fotoğraf adreslerini döndürür; dosyaları çağıran siler.
internal static class ListingPhotoCleanup
{
    // filter yalnızca koddaki sabit koşullardır; kullanıcı girdisi içermez.
    public static string Sql(string filter) => $"""
        SET NOCOUNT ON;
        DECLARE @ids TABLE(Id uniqueidentifier PRIMARY KEY);
        DECLARE @urls TABLE(Url nvarchar(1000));
        UPDATE l SET IsDeleted = 1, Active = 0 OUTPUT inserted.Id INTO @ids FROM dbo.Listings l WHERE {filter};
        INSERT @urls SELECT PhotoUrl FROM dbo.Listings WHERE Id IN (SELECT Id FROM @ids) AND PhotoUrl IS NOT NULL;
        DELETE p OUTPUT deleted.Url INTO @urls FROM dbo.ListingPhotos p WHERE p.ListingId IN (SELECT Id FROM @ids);
        UPDATE dbo.Listings SET PhotoUrl = NULL WHERE Id IN (SELECT Id FROM @ids);
        SELECT DISTINCT u.Url FROM @urls u
        WHERE NOT EXISTS(SELECT 1 FROM dbo.ListingPhotos p WHERE p.Url = u.Url)
          AND NOT EXISTS(SELECT 1 FROM dbo.Listings l WHERE l.PhotoUrl = u.Url);
        """;
}
