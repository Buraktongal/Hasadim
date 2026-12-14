using Dapper;
using Hasadim.Application;
using Hasadim.Core;
using Hasadim.Infrastructure.Database;
namespace Hasadim.Infrastructure.Repositories;

public class MarketplaceRepository(SqlConnectionFactory factory) : IMarketplaceRepository
{
    const string ViewColumns = "l.*,COALESCE((SELECT s.ViewCount FROM dbo.ListingStatistics s WHERE s.ListingId=l.Id),0) AS ViewCount,(SELECT COUNT(*) FROM dbo.Favorites f WHERE f.ListingId=l.Id) AS FavoriteCount,COALESCE((SELECT p.ShowPhone FROM dbo.UserProfiles p WHERE p.UserId=l.OwnerId),CAST(1 AS bit)) AS ShowPhone,u.DisplayName AS OwnerName,CAST(CASE WHEN l.OwnerId=@user THEN 1 ELSE 0 END AS bit) AS IsMine,CAST(CASE WHEN EXISTS(SELECT 1 FROM dbo.Favorites f WHERE f.ListingId=l.Id AND f.UserId=@user) THEN 1 ELSE 0 END AS bit) AS Favorite,CAST(CASE WHEN l.FeaturedUntil>SYSUTCDATETIME() THEN 1 ELSE 0 END AS bit) AS Featured,CAST(CASE WHEN EXISTS(SELECT 1 FROM dbo.VerifiedUsers v WHERE v.UserId=l.OwnerId) THEN 1 ELSE 0 END AS bit) AS OwnerVerified,(SELECT g.Rating FROM dbo.UserRatings g WHERE g.UserId=l.OwnerId) AS OwnerRating";
    public async Task<Paged<ListingView>> Search(ListingQuery q, Guid? user, CancellationToken ct)
    {
        await using var c = await factory.Open(ct); var where = "l.IsDeleted=0";
        where += q.Review
          ? " AND l.Status IN (1,3) AND l.Hidden=0"
          : q.History
          ? " AND l.OwnerId=@user AND (l.Status IN (5,6) OR (l.Status=4 AND l.ExpiresAt IS NOT NULL AND l.ExpiresAt<=SYSUTCDATETIME()))"
          : q.Mine
          ? " AND l.OwnerId=@user AND l.Status NOT IN (5,6) AND NOT (l.Status=4 AND l.ExpiresAt IS NOT NULL AND l.ExpiresAt<=SYSUTCDATETIME())"
          : """
       AND l.Active = 1
       AND l.Hidden = 0
       AND l.Status = 4
       AND (l.ExpiresAt IS NULL OR l.ExpiresAt > SYSUTCDATETIME())
       AND NOT EXISTS(SELECT 1 FROM dbo.UserBlocks b WHERE b.BlockerId=@user AND b.BlockedId=l.OwnerId)
      """;
        if (q.OwnerId.HasValue) where += " AND l.OwnerId=@owner";
        if (q.Favorites) where += " AND EXISTS(SELECT 1 FROM dbo.Favorites f WHERE f.ListingId=l.Id AND f.UserId=@user)";
        if (!string.IsNullOrWhiteSpace(q.Q)) where += " AND (l.Baslik LIKE @term OR l.Cesit LIKE @term OR l.MeyveTuru LIKE @term)";
        if (!string.IsNullOrWhiteSpace(q.Kategori)) where += " AND l.Kategori=@category";
        if (!string.IsNullOrWhiteSpace(q.MeyveTuru)) where += " AND l.MeyveTuru=@fruit";
        if (!string.IsNullOrWhiteSpace(q.IslemTipi)) where += " AND l.IslemTipi=@deal";
        if (!string.IsNullOrWhiteSpace(q.ImarDurumu)) where += " AND l.ImarDurumu=@zoning";
        if (!string.IsNullOrWhiteSpace(q.TapuDurumu)) where += " AND l.TapuDurumu=@deed";
        if (!string.IsNullOrWhiteSpace(q.Il)) where += " AND l.Il=@city";
        if (!string.IsNullOrWhiteSpace(q.Ilce)) where += " AND l.Ilce=@district";
        if (!string.IsNullOrWhiteSpace(q.Cesit)) where += " AND l.Cesit=@variety";
        if (!string.IsNullOrWhiteSpace(q.Ambalaj)) where += " AND l.Ambalaj=@packaging";
        // Teslimat birden çok seçenek içerebilir: aranan seçenek listede geçiyorsa eşleşir.
        if (!string.IsNullOrWhiteSpace(q.Teslimat)) where += " AND (N', ' + l.Teslimat + N',') LIKE @delivery";
        if (q.MinFiyat.HasValue) where += " AND l.KilogramFiyati>=@min";
        if (q.MaxFiyat.HasValue) where += " AND l.KilogramFiyati<=@max";
        if (q.MinMiktar.HasValue) where += " AND l.MiktarKg>=@minQty";
        if (q.MaxMiktar.HasValue) where += " AND l.MiktarKg<=@maxQty";
        // Sıralama kullanıcı girdisinden değil, sabit listeden seçilir.
        var order = q.Sort switch
        {
            "priceAsc" => "l.KilogramFiyati ASC,l.Id",
            "priceDesc" => "l.KilogramFiyati DESC,l.Id",
            "qtyDesc" => "l.MiktarKg DESC,l.Id",
            "qtyAsc" => "l.MiktarKg ASC,l.Id",
            // Öne çıkan ilanlar yalnızca herkese açık listenin varsayılan sıralamasında üsttedir.
            _ => (q.Mine || q.History || q.Review ? "" : "CASE WHEN l.FeaturedUntil>SYSUTCDATETIME() THEN 0 ELSE 1 END,") + "l.OlusturulmaTarihi DESC,l.Id"
        };
        var args = new
        {
            user, owner = q.OwnerId, term = "%" + q.Q?.Trim() + "%", fruit = q.MeyveTuru?.Trim(), city = q.Il?.Trim(),
            category = q.Kategori, deal = q.IslemTipi, zoning = q.ImarDurumu?.Trim(), deed = q.TapuDurumu?.Trim(),
            district = q.Ilce?.Trim(), variety = q.Cesit?.Trim(), packaging = q.Ambalaj, delivery = "%, " + q.Teslimat + ",%",
            min = q.MinFiyat, max = q.MaxFiyat, minQty = q.MinMiktar, maxQty = q.MaxMiktar,
            skip = (q.Page - 1) * q.PageSize, take = q.PageSize
        };
        using var results = await c.QueryMultipleAsync(new CommandDefinition("SELECT COUNT(*) FROM dbo.Listings l WHERE " + where + "; SELECT " + ViewColumns + " FROM dbo.Listings l JOIN dbo.Users u ON u.Id=l.OwnerId WHERE " + where + " ORDER BY " + order + " OFFSET @skip ROWS FETCH NEXT @take ROWS ONLY", args, cancellationToken: ct));
        var total = await results.ReadSingleAsync<int>(); var items = (await results.ReadAsync<ListingView>()).ToList(); foreach (var x in items) { x.Telefon = null; if (x.PhotoUrl is not null) x.PhotoUrl = $"/api/meyve-ilanlari/{x.Id}/photo"; }
        results.Dispose();
        // Kartlarda fareyle/kaydırarak fotoğraflar arasında gezinmek için ilan başına en fazla 6 fotoğrafın adresi.
        if (items.Count > 0)
        {
            var rows = await c.QueryAsync<CardPhotoRow>(new CommandDefinition(
                "SELECT ListingId, Id FROM dbo.ListingPhotos WHERE ListingId IN @ids ORDER BY ListingId, SortOrder, Id",
                new { ids = items.Select(x => x.Id).ToArray() }, cancellationToken: ct));
            var byListing = rows.GroupBy(r => r.ListingId).ToDictionary(g => g.Key, g => g.Take(6).ToList());
            foreach (var x in items)
                if (byListing.TryGetValue(x.Id, out var list))
                    x.Photos = list.Select(r => new ListingPhoto(r.Id, "") { PhotoUrl = $"/api/meyve-ilanlari/{x.Id}/photos/{r.Id}" }).ToList();
        }
        return new(items, total, q.Page, q.PageSize);
    }
    private sealed record CardPhotoRow(Guid ListingId, Guid Id);
    // Öne çıkarma yönetici işlemidir; days=0 kaldırır.
    public async Task<bool> Feature(Guid id, int days, CancellationToken ct)
    {
        await using var c = await factory.Open(ct);
        return await c.ExecuteAsync(new CommandDefinition(
            "UPDATE dbo.Listings SET FeaturedUntil = CASE WHEN @days > 0 THEN DATEADD(day, @days, SYSUTCDATETIME()) END WHERE Id = @id AND IsDeleted = 0;",
            new { id, days }, cancellationToken: ct)) == 1;
    }
    public async Task<Listing?> Find(Guid id, CancellationToken ct) { await using var c = await factory.Open(ct); return await c.QuerySingleOrDefaultAsync<Listing>(new CommandDefinition("SELECT * FROM dbo.Listings WHERE Id=@id", new { id }, cancellationToken: ct)); }
    public async Task<ListingView?> Detail(Guid id, Guid? user, CancellationToken ct) { await using var c = await factory.Open(ct); var item = await c.QuerySingleOrDefaultAsync<ListingView>(new CommandDefinition("SELECT " + ViewColumns + " FROM dbo.Listings l JOIN dbo.Users u ON u.Id=l.OwnerId WHERE l.Id=@id", new { id, user }, cancellationToken: ct)); if (item is not null) item.Photos = (await c.QueryAsync<ListingPhoto>(new CommandDefinition("SELECT Id,Url FROM dbo.ListingPhotos WHERE ListingId=@id ORDER BY SortOrder", new { id }, cancellationToken: ct))).ToList(); return item; }
    public async Task Create(
       Listing l,
       IReadOnlyList<string> photos,
       CancellationToken ct)
    {
        if (photos.Count < 1 || photos.Count > 10)
        {
            throw new AppException(
                400,
                "En az 1, en fazla 10 fotoğraf gerekli."
            );
        }

        if (l.Status != ListingStatus.Published || !l.Active || l.SubmittedAt is null ||
            l.Hidden || l.IsDeleted || l.PublishedAt is null ||
            l.ExpiresAt - l.PublishedAt != TimeSpan.FromDays(30))
        {
            throw new AppException(
                400,
                "İlan yayımlanmaya hazır değil. Bilgilerini kontrol edip tekrar dene."
            );
        }

        await using var c = await factory.Open(ct);
        using var tx = c.BeginTransaction();

        const string sql = """
        INSERT dbo.Listings
        (
            Id,
            OwnerId,
            Baslik,
            MeyveTuru,
            Cesit,
            MiktarKg,
            KilogramFiyati,
            Il,
            Ilce,
            Aciklama,
            Telefon,
            HasatTarihi, Ambalaj, Teslimat, MinAlimKg,
            Kategori, Birim, IslemTipi, ImarDurumu, TapuDurumu, Sulama, Ada, Parsel, Elektrik, YolCephesi, Enlem, Boylam,
            OlusturulmaTarihi,
            Active,
            Status,
            SubmittedAt,
            PublishedAt,
            ExpiresAt,
            PhotoUrl
        )
        VALUES
        (
            @Id,
            @OwnerId,
            @Baslik,
            @MeyveTuru,
            @Cesit,
            @MiktarKg,
            @KilogramFiyati,
            @Il,
            @Ilce,
            @Aciklama,
            @Telefon,
            @HasatTarihi, @Ambalaj, @Teslimat, @MinAlimKg,
            @Kategori, @Birim, @IslemTipi, @ImarDurumu, @TapuDurumu, @Sulama, @Ada, @Parsel, @Elektrik, @YolCephesi, @Enlem, @Boylam,
            @OlusturulmaTarihi,
            @Active,
            @Status,
            @SubmittedAt,
            @PublishedAt,
            @ExpiresAt,
            @Photo
        );
        """;

        var parameters = new
        {
            l.Id,
            l.OwnerId,
            l.Baslik,
            l.MeyveTuru,
            l.Cesit,
            l.MiktarKg,
            l.KilogramFiyati,
            l.Il,
            l.Ilce,
            l.Aciklama,
            l.Telefon,
            l.HasatTarihi, l.Ambalaj, l.Teslimat, l.MinAlimKg,
            l.Kategori, l.Birim, l.IslemTipi, l.ImarDurumu, l.TapuDurumu, l.Sulama, l.Ada, l.Parsel, l.Elektrik, l.YolCephesi, l.Enlem, l.Boylam,
            l.OlusturulmaTarihi,
            Status = (int)l.Status,
            l.Active,
            l.SubmittedAt,
            l.PublishedAt,
            l.ExpiresAt,
            Photo = photos[0]
        };

        await c.ExecuteAsync(new CommandDefinition(
            sql,
            parameters,
            tx,
            cancellationToken: ct
        ));

        for (int i = 0; i < photos.Count; i++)
        {
            await c.ExecuteAsync(new CommandDefinition(
                """
            INSERT dbo.ListingPhotos
                (Id, ListingId, Url, SortOrder)
            VALUES
                (@PhotoId, @ListingId, @Url, @SortOrder);
            """,
                new
                {
                    PhotoId = Guid.NewGuid(),
                    ListingId = l.Id,
                    Url = photos[i],
                    SortOrder = i
                },
                tx,
                cancellationToken: ct
            ));
        }

        tx.Commit();
    }
    public async Task AddPhotos(
    Guid id,
    IReadOnlyList<string> photos,
    CancellationToken ct)
    {
        if (photos.Count < 1 || photos.Count > 10)
        {
            throw new AppException(
                400,
                "1–10 fotoğraf seçin."
            );
        }

        await using var c = await factory.Open(ct);
        using var tx = c.BeginTransaction();

        var status = await c.QuerySingleOrDefaultAsync<int?>(
            new CommandDefinition(
                """
            SELECT CASE WHEN Hidden=1 OR (Status=4 AND (Active=0 OR ExpiresAt IS NULL OR ExpiresAt<=SYSUTCDATETIME())) THEN -1 ELSE Status END
            FROM dbo.Listings WITH (UPDLOCK, HOLDLOCK)
            WHERE Id = @id AND IsDeleted = 0;
            """,
                new { id },
                tx,
                cancellationToken: ct
            )
        );

        if (status is null)
        {
            throw new AppException(404, "İlan bulunamadı.");
        }

        if (status != (int)ListingStatus.Draft &&
            status != (int)ListingStatus.ChangesRequested && status != (int)ListingStatus.Published)
        {
            throw new AppException(
                409,
                "Bu durumdaki ilanın fotoğrafları değiştirilemez."
            );
        }

        var count = await c.ExecuteScalarAsync<int>(
            new CommandDefinition(
                """
            SELECT COUNT(*)
            FROM dbo.ListingPhotos
            WHERE ListingId = @id;
            """,
                new { id },
                tx,
                cancellationToken: ct
            )
        );

        if (count + photos.Count > 10)
        {
            throw new AppException(
                400,
                "Bir ilanda en fazla 10 fotoğraf olabilir."
            );
        }

        var lastOrder = await c.ExecuteScalarAsync<int>(
            new CommandDefinition(
                """
            SELECT COALESCE(MAX(SortOrder), -1)
            FROM dbo.ListingPhotos
            WHERE ListingId = @id;
            """,
                new { id },
                tx,
                cancellationToken: ct
            )
        );

        for (int i = 0; i < photos.Count; i++)
        {
            await c.ExecuteAsync(new CommandDefinition(
                """
            INSERT dbo.ListingPhotos
                (Id, ListingId, Url, SortOrder)
            VALUES
                (@PhotoId, @ListingId, @Url, @SortOrder);
            """,
                new
                {
                    PhotoId = Guid.NewGuid(),
                    ListingId = id,
                    Url = photos[i],
                    SortOrder = lastOrder + i + 1
                },
                tx,
                cancellationToken: ct
            ));
        }

        // Kapak varsa korunur.
        // UPDATE, ilanın rowversion değerini de değiştirir.
        await c.ExecuteAsync(new CommandDefinition(
            """
        UPDATE dbo.Listings
        SET PhotoUrl = COALESCE(PhotoUrl, @Photo)
        WHERE Id = @id AND IsDeleted = 0;
        """,
            new
            {
                id,
                Photo = photos[0]
            },
            tx,
            cancellationToken: ct
        ));

        tx.Commit();
    }
    public async Task<bool> Update(
        Listing l,
        byte[] version,
        CancellationToken ct)
    {
        await using var c = await factory.Open(ct);

        var parameters = new DynamicParameters(l);

        parameters.Add("Status", (int)l.Status);
        parameters.Add("ExpectedVersion", version);

        const string sql = """
        UPDATE dbo.Listings
        SET
            Baslik = @Baslik,
            MeyveTuru = @MeyveTuru,
            Cesit = @Cesit,
            MiktarKg = @MiktarKg,
            KilogramFiyati = @KilogramFiyati,
            OncekiKilogramFiyati = @OncekiKilogramFiyati,
            Il = @Il,
            Ilce = @Ilce,
            Aciklama = @Aciklama,
            Telefon = @Telefon,
            HasatTarihi = @HasatTarihi, Ambalaj = @Ambalaj, Teslimat = @Teslimat, MinAlimKg = @MinAlimKg,
            Kategori = @Kategori, Birim = @Birim, IslemTipi = @IslemTipi, ImarDurumu = @ImarDurumu, TapuDurumu = @TapuDurumu, Sulama = @Sulama,
            Ada = @Ada, Parsel = @Parsel, Elektrik = @Elektrik, YolCephesi = @YolCephesi, Enlem = @Enlem, Boylam = @Boylam,
            Active = @Active,
            Status = @Status,
            ReviewNote = @ReviewNote,
            ReviewedBy = @ReviewedBy,
            SubmittedAt = @SubmittedAt,
            ReviewedAt = @ReviewedAt,
            PublishedAt = @PublishedAt,
            ExpiresAt = @ExpiresAt
        WHERE
            Id = @Id
            AND OwnerId = @OwnerId
            AND IsDeleted = 0
            AND Version = @ExpectedVersion;
        """;

        var affected = await c.ExecuteAsync(new CommandDefinition(
            sql,
            parameters,
            cancellationToken: ct
        ));

        return affected == 1;
    }
    // Fotoğraf işlemleri öncesi ilanı kilitler ve düzenlenebilir olduğunu doğrular.
    private static async Task LockEditable(Microsoft.Data.SqlClient.SqlConnection c, System.Data.IDbTransaction tx, Guid id, CancellationToken ct)
    {
        var status = await c.QuerySingleOrDefaultAsync<int?>(new CommandDefinition("""
            SELECT CASE WHEN Hidden=1 OR (Status=4 AND (Active=0 OR ExpiresAt IS NULL OR ExpiresAt<=SYSUTCDATETIME())) THEN -1 ELSE Status END
            FROM dbo.Listings WITH (UPDLOCK, HOLDLOCK)
            WHERE Id = @id AND IsDeleted = 0;
            """, new { id }, tx, cancellationToken: ct));
        if (status is null) throw new AppException(404, "İlan bulunamadı.");
        if (status != (int)ListingStatus.Draft && status != (int)ListingStatus.ChangesRequested && status != (int)ListingStatus.Published)
            throw new AppException(409, "Bu durumdaki ilanın fotoğrafları değiştirilemez.");
    }

    // Kapak her zaman sıradaki ilk fotoğraftır; ilan satırını da güncelleyerek sürümünü yeniler.
    private const string RefreshCoverSql = """
        UPDATE dbo.Listings
        SET PhotoUrl = (SELECT TOP (1) p.Url FROM dbo.ListingPhotos p WHERE p.ListingId = @id ORDER BY p.SortOrder, p.Id)
        WHERE Id = @id AND IsDeleted = 0;
        """;

    public async Task<string> RemovePhoto(Guid id, Guid photoId, CancellationToken ct)
    {
        await using var c = await factory.Open(ct);
        using var tx = c.BeginTransaction();
        await LockEditable(c, tx, id, ct);
        var count = await c.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT COUNT(*) FROM dbo.ListingPhotos WHERE ListingId = @id;", new { id }, tx, cancellationToken: ct));
        var url = await c.QuerySingleOrDefaultAsync<string?>(new CommandDefinition(
            "SELECT Url FROM dbo.ListingPhotos WHERE ListingId = @id AND Id = @photoId;", new { id, photoId }, tx, cancellationToken: ct));
        if (url is null) throw new AppException(404, "Fotoğraf bulunamadı.");
        if (count <= 1) throw new AppException(400, "İlanda en az bir fotoğraf kalmalı. Önce yeni fotoğraf ekle.");
        await c.ExecuteAsync(new CommandDefinition(
            "DELETE dbo.ListingPhotos WHERE ListingId = @id AND Id = @photoId;", new { id, photoId }, tx, cancellationToken: ct));
        await c.ExecuteAsync(new CommandDefinition(RefreshCoverSql, new { id }, tx, cancellationToken: ct));
        tx.Commit();
        return url;
    }

    public async Task SetCover(Guid id, Guid photoId, CancellationToken ct)
    {
        await using var c = await factory.Open(ct);
        using var tx = c.BeginTransaction();
        await LockEditable(c, tx, id, ct);
        var exists = await c.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT COUNT(*) FROM dbo.ListingPhotos WHERE ListingId = @id AND Id = @photoId;", new { id, photoId }, tx, cancellationToken: ct));
        if (exists == 0) throw new AppException(404, "Fotoğraf bulunamadı.");
        await c.ExecuteAsync(new CommandDefinition("""
            UPDATE dbo.ListingPhotos SET SortOrder = SortOrder + 1 WHERE ListingId = @id;
            UPDATE dbo.ListingPhotos SET SortOrder = 0 WHERE ListingId = @id AND Id = @photoId;
            """, new { id, photoId }, tx, cancellationToken: ct));
        await c.ExecuteAsync(new CommandDefinition(RefreshCoverSql, new { id }, tx, cancellationToken: ct));
        tx.Commit();
    }

    public async Task<IReadOnlyList<CategoryCount>> Categories(CancellationToken ct)
    {
        await using var c = await factory.Open(ct);
        const string sql = """
        SELECT l.MeyveTuru, COUNT(*) AS Count, l.Kategori
        FROM dbo.Listings l
        WHERE l.IsDeleted = 0 AND l.Active = 1 AND l.Hidden = 0 AND l.Status = 4
            AND (l.ExpiresAt IS NULL OR l.ExpiresAt > SYSUTCDATETIME())
        GROUP BY l.Kategori, l.MeyveTuru
        ORDER BY COUNT(*) DESC, l.MeyveTuru;
        """;
        return (await c.QueryAsync<CategoryCount>(new CommandDefinition(sql, cancellationToken: ct))).ToList();
    }

    public async Task<MapData> Map(MapQuery q, Guid? user, CancellationToken ct)
    {
        await using var c = await factory.Open(ct);
        var where = """
            l.IsDeleted = 0 AND l.Active = 1 AND l.Hidden = 0 AND l.Status = 4
            AND (l.ExpiresAt IS NULL OR l.ExpiresAt > SYSUTCDATETIME())
            AND NOT EXISTS(SELECT 1 FROM dbo.UserBlocks b WHERE b.BlockerId=@user AND b.BlockedId=l.OwnerId)
            """;
        if (!string.IsNullOrWhiteSpace(q.Kategori)) where += " AND l.Kategori=@category";
        if (!string.IsNullOrWhiteSpace(q.MeyveTuru)) where += " AND l.MeyveTuru=@fruit";
        var pointsWhere = where + (string.IsNullOrWhiteSpace(q.Il) ? "" : " AND l.Il=@city");
        var sql = "SELECT l.Il, COUNT(*) AS Count FROM dbo.Listings l WHERE " + where + " GROUP BY l.Il ORDER BY COUNT(*) DESC, l.Il;" +
            " SELECT TOP (500) l.Id, l.Baslik, l.Kategori, l.MeyveTuru, l.Il, l.Ilce, l.KilogramFiyati, l.Birim, l.MiktarKg, l.Enlem, l.Boylam" +
            " FROM dbo.Listings l WHERE " + pointsWhere + " ORDER BY l.OlusturulmaTarihi DESC, l.Id;";
        using var results = await c.QueryMultipleAsync(new CommandDefinition(sql,
            new { user, category = q.Kategori, fruit = q.MeyveTuru?.Trim(), city = q.Il?.Trim() }, cancellationToken: ct));
        var cities = (await results.ReadAsync<CityCount>()).ToList();
        var points = (await results.ReadAsync<MapPoint>()).ToList();
        return new MapData(cities, points);
    }
    public async Task<long> RecordView(Guid id, Guid? user, CancellationToken ct)
    {
        await using var c = await factory.Open(ct);
        using var tx = c.BeginTransaction();
        const string sql = """
        IF EXISTS(SELECT 1 FROM dbo.Listings WHERE Id=@id AND IsDeleted=0 AND Hidden=0
            AND Active=1 AND Status=4 AND ExpiresAt>SYSUTCDATETIME() AND (@user IS NULL OR OwnerId<>@user))
        BEGIN
            IF NOT EXISTS(SELECT 1 FROM dbo.ListingStatistics WITH(UPDLOCK,HOLDLOCK) WHERE ListingId=@id)
                INSERT dbo.ListingStatistics(ListingId,ViewCount) VALUES(@id,0);
            UPDATE dbo.ListingStatistics SET ViewCount=ViewCount+1 WHERE ListingId=@id;
        END;
        SELECT COALESCE((SELECT ViewCount FROM dbo.ListingStatistics WHERE ListingId=@id),0);
        """;
        var count = await c.ExecuteScalarAsync<long>(new CommandDefinition(sql,new {id,user},tx,cancellationToken:ct));
        tx.Commit();
        return count;
    }

    public async Task<IReadOnlyList<string>> Delete(Guid id, CancellationToken ct)
    {
        await using var c = await factory.Open(ct);
        using var tx = c.BeginTransaction();
        var urls = (await c.QueryAsync<string>(new CommandDefinition(ListingPhotoCleanup.Sql("l.Id = @id"), new { id }, tx, cancellationToken: ct))).ToList();
        tx.Commit();
        return urls;
    }
    public async Task SetPhoto(
        Guid id,
        string url,
        CancellationToken ct)
    {
        await using var c = await factory.Open(ct);

        var affected = await c.ExecuteAsync(new CommandDefinition(
            """
        UPDATE dbo.Listings
        SET PhotoUrl = @url
        WHERE
            Id = @id
            AND IsDeleted = 0
            AND Hidden=0 AND (Status IN (@Draft, @ChangesRequested) OR (Status=4 AND Active=1 AND ExpiresAt>SYSUTCDATETIME()));
        """,
            new
            {
                id,
                url,
                Draft = (int)ListingStatus.Draft,
                ChangesRequested = (int)ListingStatus.ChangesRequested
            },
            cancellationToken: ct
        ));

        if (affected != 1)
        {
            throw new AppException(
                409,
                "İlan bulunamadı veya fotoğraf değişikliğine uygun değil."
            );
        }
    }
    public async Task Favorite(Guid id, Guid user, bool add, CancellationToken ct)
    {
        await using var c = await factory.Open(ct);
        if (!add) { await c.ExecuteAsync(new CommandDefinition("DELETE dbo.Favorites WHERE ListingId=@id AND UserId=@user", new { id, user }, cancellationToken: ct)); return; }
        using var tx = c.BeginTransaction(System.Data.IsolationLevel.Serializable);
        await c.ExecuteAsync(new CommandDefinition("IF NOT EXISTS(SELECT 1 FROM dbo.Favorites WITH(UPDLOCK,HOLDLOCK) WHERE ListingId=@id AND UserId=@user) INSERT dbo.Favorites(UserId,ListingId) VALUES(@user,@id)", new { id, user }, tx, cancellationToken: ct)); tx.Commit();
    }
    public async Task<IReadOnlyList<MessageView>> Messages(Guid user, int page, CancellationToken ct) { await using var c = await factory.Open(ct); return (await c.QueryAsync<MessageView>(new CommandDefinition("SELECT m.*,l.Baslik AS ListingTitle,s.DisplayName AS SenderName,r.DisplayName AS RecipientName FROM dbo.Messages m JOIN dbo.Listings l ON l.Id=m.ListingId JOIN dbo.Users s ON s.Id=m.SenderId JOIN dbo.Users r ON r.Id=m.RecipientId WHERE m.SenderId=@user OR m.RecipientId=@user ORDER BY m.CreatedAt DESC,m.Id OFFSET @skip ROWS FETCH NEXT 51 ROWS ONLY", new { user, skip = (page - 1) * 50 }, cancellationToken: ct))).ToList(); }
    public async Task<bool> HasConversation(Guid listing, Guid buyer, Guid owner, CancellationToken ct) { await using var c = await factory.Open(ct); return await c.ExecuteScalarAsync<int>(new CommandDefinition("SELECT COUNT(*) FROM dbo.Messages WHERE ListingId=@listing AND SenderId=@buyer AND RecipientId=@owner", new { listing, buyer, owner }, cancellationToken: ct)) > 0; }
    public async Task Send(Guid id, Guid sender, MessageRequest r, CancellationToken ct) { await using var c = await factory.Open(ct); await c.ExecuteAsync(new CommandDefinition("INSERT dbo.Messages(Id,ListingId,SenderId,RecipientId,Body,CreatedAt) VALUES(@id,@ListingId,@sender,@RecipientId,@body,SYSUTCDATETIME())", new { id, r.ListingId, sender, r.RecipientId, body = r.Body.Trim() }, cancellationToken: ct)); }
    public async Task Report(Guid listing, Guid user, string reason, CancellationToken ct) { await using var c = await factory.Open(ct); using var tx = c.BeginTransaction(System.Data.IsolationLevel.Serializable); await c.ExecuteAsync(new CommandDefinition("IF NOT EXISTS(SELECT 1 FROM dbo.Reports WITH(UPDLOCK,HOLDLOCK) WHERE ListingId=@listing AND UserId=@user AND Resolved=0) INSERT dbo.Reports(Id,ListingId,UserId,Reason,CreatedAt) VALUES(@id,@listing,@user,@reason,SYSUTCDATETIME())", new { id = Guid.NewGuid(), listing, user, reason }, tx, cancellationToken: ct)); tx.Commit(); }
    public async Task<IReadOnlyList<ReportView>> Reports(CancellationToken ct) { await using var c = await factory.Open(ct); return (await c.QueryAsync<ReportView>(new CommandDefinition("SELECT TOP(100) r.Id,r.ListingId,r.Reason,l.Baslik,l.Hidden FROM dbo.Reports r JOIN dbo.Listings l ON l.Id=r.ListingId WHERE r.Resolved=0 ORDER BY r.CreatedAt", cancellationToken: ct))).ToList(); }
    public async Task Visibility(Guid listing, bool hidden, CancellationToken ct) { await using var c = await factory.Open(ct); await c.ExecuteAsync(new CommandDefinition("UPDATE dbo.Listings SET Hidden=@hidden WHERE Id=@listing", new { listing, hidden }, cancellationToken: ct)); }
    public async Task Resolve(Guid report, CancellationToken ct) { await using var c = await factory.Open(ct); await c.ExecuteAsync(new CommandDefinition("UPDATE dbo.Reports SET Resolved=1 WHERE Id=@report", new { report }, cancellationToken: ct)); }
}
