using System.Data;
using Dapper;
using Hasadim.Application;
using Hasadim.Infrastructure.Database;
using Microsoft.Data.SqlClient;

namespace Hasadim.Infrastructure.Repositories;

public class TradeRepository(SqlConnectionFactory factory) : ITradeRepository
{
    private const int PageSize = 20;

    private const string Columns = """
        r.*, u.DisplayName AS OwnerName,
        CAST(CASE WHEN EXISTS(SELECT 1 FROM dbo.VerifiedUsers v WHERE v.UserId = r.OwnerId) THEN 1 ELSE 0 END AS bit) AS OwnerVerified,
        (SELECT g.Rating FROM dbo.UserRatings g WHERE g.UserId = r.OwnerId) AS OwnerRating,
        COALESCE((SELECT g.ReviewCount FROM dbo.UserRatings g WHERE g.UserId = r.OwnerId), 0) AS OwnerReviewCount,
        r.Miktar - COALESCE((SELECT SUM(b.Quantity) FROM dbo.TradeBids b WHERE b.RequestId = r.Id AND b.Status = 1), 0) AS Kalan,
        (SELECT COUNT(*) FROM dbo.TradeBids b WHERE b.RequestId = r.Id AND b.Status IN (0, 1, 4)) AS BidCount,
        CASE WHEN r.Kind = 2 THEN (SELECT MAX(b.Amount) FROM dbo.TradeBids b WHERE b.RequestId = r.Id AND b.Status IN (0, 1)) END AS TopBid,
        CAST(CASE WHEN r.OwnerId = @user THEN 1 ELSE 0 END AS bit) AS IsMine
        FROM dbo.TradeRequests r JOIN dbo.Users u ON u.Id = r.OwnerId
        """;

    private static CommandDefinition Cmd(string sql, object? args, CancellationToken ct, IDbTransaction? tx = null) => new(sql, args, tx, cancellationToken: ct);

    private sealed class Row
    {
        public Guid Id { get; set; }
        public Guid OwnerId { get; set; }
        public string Title { get; set; } = "";
        public TradeKind Kind { get; set; }
        public decimal Miktar { get; set; }
        public decimal? Fiyat { get; set; }
        public decimal? MinArtis { get; set; }
        public byte Status { get; set; }
        public DateTime EndsAt { get; set; }
    }
    private sealed class Pending
    {
        public Guid Id { get; set; }
        public Guid BidderId { get; set; }
        public decimal Amount { get; set; }
        public decimal? Quantity { get; set; }
    }

    // Aynı talep üzerindeki işlemler (teklif, kabul, kapanış) bu satır kilidiyle sıraya girer.
    private static async Task<Row?> Lock(SqlConnection c, IDbTransaction tx, Guid id, CancellationToken ct) => await c.QuerySingleOrDefaultAsync<Row>(Cmd(
        "SELECT Id, OwnerId, Title, Kind, Miktar, Fiyat, MinArtis, Status, EndsAt FROM dbo.TradeRequests WITH (UPDLOCK, HOLDLOCK) WHERE Id = @id AND Hidden = 0;", new { id }, ct, tx));

    public async Task<(int Open, int Today)> Counts(Guid owner, CancellationToken ct)
    {
        await using var c = await factory.Open(ct);
        return await c.QuerySingleAsync<(int, int)>(Cmd("""
            SELECT (SELECT COUNT(*) FROM dbo.TradeRequests WHERE OwnerId = @owner AND Status = 0 AND EndsAt > SYSUTCDATETIME()),
                   (SELECT COUNT(*) FROM dbo.TradeRequests WHERE OwnerId = @owner AND CreatedAt > DATEADD(hour, -24, SYSUTCDATETIME()));
            """, new { owner }, ct));
    }

    public async Task Create(Guid id, Guid owner, string title, DateTime endsAt, TradeCreateRequest r, CancellationToken ct)
    {
        await using var c = await factory.Open(ct);
        await c.ExecuteAsync(Cmd("""
            INSERT dbo.TradeRequests(Id, Kind, OwnerId, Title, Kategori, Urun, Cesit, Miktar, Birim, Fiyat, MinArtis, Il, Ilce, VarisIl, VarisIlce, Tarih, Aciklama, EndsAt)
            VALUES(@id, @kind, @owner, @title, @Kategori, @Urun, @Cesit, @Miktar, @Birim, @Fiyat, @MinArtis, @Il, @Ilce, @VarisIl, @VarisIlce, @Tarih, @Aciklama, @endsAt);
            """, new
        {
            id, kind = (byte)r.Kind, owner, title, endsAt, r.Kategori, r.Urun, r.Cesit, r.Miktar, r.Birim, r.Fiyat, r.MinArtis,
            r.Il, r.Ilce, r.VarisIl, r.VarisIlce, r.Tarih, Aciklama = r.Aciklama ?? ""
        }, ct));
    }

    public async Task NotifySellers(Guid id, Guid owner, string title, TradeCreateRequest r, CancellationToken ct)
    {
        await using var c = await factory.Open(ct);
        await c.ExecuteAsync(Cmd("""
            INSERT dbo.Notifications(Id, UserId, Kind, Title, Body, Link)
            SELECT NEWID(), m.OwnerId, @kind, N'Ürününe alıcı var', @body, @link
            FROM (SELECT DISTINCT TOP (500) l.OwnerId FROM dbo.Listings l
                  WHERE l.Kategori = @Kategori AND l.MeyveTuru = @Urun AND l.OwnerId <> @owner
                    AND l.IsDeleted = 0 AND l.Hidden = 0 AND l.Active = 1 AND l.Status = 4 AND (l.ExpiresAt IS NULL OR l.ExpiresAt > SYSUTCDATETIME())) m
            WHERE NOT EXISTS(SELECT 1 FROM dbo.UserSettings s WHERE s.UserId = m.OwnerId AND s.NotifyOffers = 0)
              AND NOT EXISTS(SELECT 1 FROM dbo.UserBlocks b WHERE (b.BlockerId = m.OwnerId AND b.BlockedId = @owner) OR (b.BlockerId = @owner AND b.BlockedId = m.OwnerId));
            """, new { kind = NotificationKinds.Trade, body = title + " · " + r.Il, link = TradeService.Link(id), r.Kategori, r.Urun, owner }, ct));
    }

    public async Task NotifyCarriers(Guid id, Guid owner, string title, TradeCreateRequest r, CancellationToken ct)
    {
        await using var c = await factory.Open(ct);
        await c.ExecuteAsync(Cmd("""
            INSERT dbo.Notifications(Id, UserId, Kind, Title, Body, Link)
            SELECT TOP (500) NEWID(), p.UserId, @kind, N'Yeni yük ilanı', @title, @link
            FROM dbo.UserProfiles p
            WHERE p.Activity = 'Carrier' AND p.UserId <> @owner AND p.City IN (@Il, @VarisIl)
              AND NOT EXISTS(SELECT 1 FROM dbo.UserSettings s WHERE s.UserId = p.UserId AND s.NotifyOffers = 0)
              AND NOT EXISTS(SELECT 1 FROM dbo.UserBlocks b WHERE (b.BlockerId = p.UserId AND b.BlockedId = @owner) OR (b.BlockerId = @owner AND b.BlockedId = p.UserId));
            """, new { kind = NotificationKinds.Trade, title, link = TradeService.Link(id), r.Il, r.VarisIl, owner }, ct));
    }

    public async Task<Paged<TradeView>> Search(TradeQuery q, Guid? user, CancellationToken ct)
    {
        var where = q.Box switch
        {
            "mine" => "r.OwnerId = @user",
            "bids" => "EXISTS(SELECT 1 FROM dbo.TradeBids b WHERE b.RequestId = r.Id AND b.BidderId = @user)",
            _ => "r.Status = 0 AND r.Hidden = 0 AND r.EndsAt > SYSUTCDATETIME() AND NOT EXISTS(SELECT 1 FROM dbo.UserBlocks k WHERE k.BlockerId = @user AND k.BlockedId = r.OwnerId)"
        };
        if (q.Kind.HasValue) where += " AND r.Kind = @kind";
        if (!string.IsNullOrWhiteSpace(q.Kategori)) where += " AND r.Kategori = @category";
        if (!string.IsNullOrWhiteSpace(q.Urun)) where += " AND r.Urun = @product";
        // Nakliyede il yükleme, varisIl varış ilidir.
        if (!string.IsNullOrWhiteSpace(q.Il)) where += " AND r.Il = @city";
        if (!string.IsNullOrWhiteSpace(q.VarisIl)) where += " AND r.VarisIl = @destination";
        await using var c = await factory.Open(ct);
        using var results = await c.QueryMultipleAsync(Cmd(
            "SELECT COUNT(*) FROM dbo.TradeRequests r WHERE " + where + "; SELECT " + Columns + " WHERE " + where +
            " ORDER BY r.CreatedAt DESC, r.Id OFFSET @skip ROWS FETCH NEXT @take ROWS ONLY;",
            new { user, kind = (byte?)q.Kind, category = q.Kategori, product = q.Urun?.Trim(), city = q.Il?.Trim(), destination = q.VarisIl?.Trim(), skip = (q.Page - 1) * PageSize, take = PageSize }, ct));
        var total = await results.ReadSingleAsync<int>();
        return new((await results.ReadAsync<TradeView>()).ToList(), total, q.Page, PageSize);
    }

    public async Task<TradeView?> Find(Guid id, Guid? user, CancellationToken ct)
    {
        await using var c = await factory.Open(ct);
        return await c.QuerySingleOrDefaultAsync<TradeView>(Cmd("SELECT " + Columns + " WHERE r.Id = @id;", new { id, user }, ct));
    }

    public async Task<IReadOnlyList<TradeBidView>> Bids(Guid request, Guid user, bool owner, CancellationToken ct)
    {
        await using var c = await factory.Open(ct);
        return (await c.QueryAsync<TradeBidView>(Cmd("""
            SELECT TOP (200) b.Id, b.RequestId, b.BidderId, u.DisplayName AS BidderName, b.Amount, b.Quantity, b.Note, b.Status, b.CreatedAt,
                CAST(CASE WHEN EXISTS(SELECT 1 FROM dbo.VerifiedUsers v WHERE v.UserId = b.BidderId) THEN 1 ELSE 0 END AS bit) AS BidderVerified,
                (SELECT g.Rating FROM dbo.UserRatings g WHERE g.UserId = b.BidderId) AS BidderRating,
                CASE WHEN b.Status = 1 THEN (SELECT p.Phone FROM dbo.UserProfiles p WHERE p.UserId = CASE WHEN @owner = 1 THEN b.BidderId ELSE r.OwnerId END) END AS Phone,
                CAST(CASE WHEN EXISTS(SELECT 1 FROM dbo.Reviews w WHERE w.SourceId = b.Id AND w.AuthorId = @user) THEN 1 ELSE 0 END AS bit) AS Reviewed
            FROM dbo.TradeBids b JOIN dbo.Users u ON u.Id = b.BidderId JOIN dbo.TradeRequests r ON r.Id = b.RequestId
            WHERE b.RequestId = @request AND (@owner = 1 OR b.BidderId = @user)
            ORDER BY CASE b.Status WHEN 1 THEN 0 WHEN 0 THEN 1 ELSE 2 END, b.CreatedAt DESC, b.Id;
            """, new { request, user, owner }, ct))).ToList();
    }

    public async Task<int> BidsToday(Guid bidder, CancellationToken ct)
    {
        await using var c = await factory.Open(ct);
        return await c.ExecuteScalarAsync<int>(Cmd("SELECT COUNT(*) FROM dbo.TradeBids WHERE BidderId = @bidder AND CreatedAt > DATEADD(hour, -24, SYSUTCDATETIME());", new { bidder }, ct));
    }

    private static AppException Gone => new(409, "Bu talep artık teklife açık değil.");

    public async Task<BidPlaced> PlaceBid(Guid id, Guid request, Guid bidder, TradeBidRequest r, CancellationToken ct)
    {
        await using var c = await factory.Open(ct);
        using var tx = c.BeginTransaction();
        var x = await Lock(c, tx, request, ct) ?? throw Gone;
        if (x.Status != 0 || x.EndsAt <= DateTime.UtcNow) throw Gone;
        Guid? outbid = null;
        if (x.Kind == TradeKind.Auction)
        {
            var top = await c.QuerySingleOrDefaultAsync<Pending>(Cmd("SELECT Id, BidderId, Amount, Quantity FROM dbo.TradeBids WHERE RequestId = @request AND Status = 0;", new { request }, ct, tx));
            if (top?.BidderId == bidder) throw new AppException(409, "En yüksek teklif zaten senin.");
            var least = top is null ? x.Fiyat ?? 0 : top.Amount + (x.MinArtis ?? 0);
            if (r.Amount < least) throw new AppException(400, "Teklifin en az " + least.ToString("N2", System.Globalization.CultureInfo.GetCultureInfo("tr-TR")) + " TL olmalı.");
            if (top is not null)
            {
                outbid = top.BidderId;
                await c.ExecuteAsync(Cmd("UPDATE dbo.TradeBids SET Status = 4, RespondedAt = SYSUTCDATETIME() WHERE Id = @Id;", new { top.Id }, ct, tx));
            }
            // Son 5 dakikada gelen teklif süreyi 5 dakikaya tamamlar; son saniyede kapma önlenir.
            await c.ExecuteAsync(Cmd("UPDATE dbo.TradeRequests SET EndsAt = DATEADD(minute, 5, SYSUTCDATETIME()) WHERE Id = @request AND EndsAt < DATEADD(minute, 5, SYSUTCDATETIME());", new { request }, ct, tx));
        }
        try
        {
            await c.ExecuteAsync(Cmd("INSERT dbo.TradeBids(Id, RequestId, BidderId, Amount, Quantity, Note) VALUES(@id, @request, @bidder, @Amount, @Quantity, @Note);",
                new { id, request, bidder, r.Amount, r.Quantity, r.Note }, ct, tx));
        }
        catch (SqlException e) when (e.Number is 2601 or 2627) { throw new AppException(409, "Yanıt bekleyen bir teklifin var. Önce onu geri çekebilirsin."); }
        tx.Commit();
        return new(x.OwnerId, x.Title, outbid);
    }

    // Bekleyen teklifleri reddeder ve sahiplerine gidecek bildirimleri hazırlar.
    private static async Task<List<TradeNotice>> RejectPending(SqlConnection c, IDbTransaction tx, Row x, string title, string body, CancellationToken ct) =>
        (await c.QueryAsync<Guid>(Cmd("UPDATE dbo.TradeBids SET Status = 2, RespondedAt = SYSUTCDATETIME() OUTPUT inserted.BidderId WHERE RequestId = @Id AND Status = 0;", new { x.Id }, ct, tx)))
        .Select(user => new TradeNotice(user, title, $"\"{x.Title}\" {body}", x.Id)).ToList();

    private static Task SetStatus(SqlConnection c, IDbTransaction tx, Guid id, TradeStatus status, CancellationToken ct) =>
        c.ExecuteAsync(Cmd("UPDATE dbo.TradeRequests SET Status = @status WHERE Id = @id;", new { id, status = (byte)status }, ct, tx));

    public async Task<IReadOnlyList<TradeNotice>> Accept(Guid request, Guid bid, Guid owner, CancellationToken ct)
    {
        await using var c = await factory.Open(ct);
        using var tx = c.BeginTransaction();
        var x = await Lock(c, tx, request, ct) ?? throw Gone;
        if (x.Status != 0 || x.EndsAt <= DateTime.UtcNow || x.OwnerId != owner) throw Gone;
        var b = await c.QuerySingleOrDefaultAsync<Pending>(Cmd("SELECT Id, BidderId, Amount, Quantity FROM dbo.TradeBids WHERE Id = @bid AND RequestId = @request AND Status = 0;", new { bid, request }, ct, tx))
            ?? throw new AppException(409, "Bu teklif artık yanıt beklemiyor.");
        if (await c.ExecuteScalarAsync<int>(Cmd("SELECT COUNT(*) FROM dbo.UserBlocks WHERE (BlockerId = @owner AND BlockedId = @BidderId) OR (BlockerId = @BidderId AND BlockedId = @owner);", new { owner, b.BidderId }, ct, tx)) > 0)
            throw new AppException(403, "Engelleme olan bir üyenin teklifi kabul edilemez.");
        var taken = await c.ExecuteScalarAsync<decimal>(Cmd("SELECT COALESCE(SUM(Quantity), 0) FROM dbo.TradeBids WHERE RequestId = @request AND Status = 1;", new { request }, ct, tx));
        var total = taken + (b.Quantity ?? 0);
        if (x.Kind == TradeKind.Buy && total > x.Miktar) throw new AppException(409, "Bu teklif kalan miktarı aşıyor.");
        await c.ExecuteAsync(Cmd("UPDATE dbo.TradeBids SET Status = 1, RespondedAt = SYSUTCDATETIME() WHERE Id = @bid;", new { bid }, ct, tx));
        var notices = new List<TradeNotice> { new(b.BidderId, "Teklifin kabul edildi", $"\"{x.Title}\" için verdiğin teklif kabul edildi. Telefon numarası talep sayfasında.", request) };
        // Alım talebi birden çok satıcıdan karşılanabilir; miktar dolunca kapanır. Nakliye ilk kabulde kapanır.
        if (x.Kind == TradeKind.Freight || total >= x.Miktar)
        {
            await SetStatus(c, tx, request, TradeStatus.Completed, ct);
            notices.AddRange(await RejectPending(c, tx, x, "Talep tamamlandı", "başka bir teklifle tamamlandı.", ct));
        }
        tx.Commit();
        return notices;
    }

    public async Task<bool> SetBid(Guid request, Guid bid, BidStatus next, CancellationToken ct)
    {
        await using var c = await factory.Open(ct);
        return await c.ExecuteAsync(Cmd("UPDATE dbo.TradeBids SET Status = @next, RespondedAt = SYSUTCDATETIME() WHERE Id = @bid AND RequestId = @request AND Status = 0;",
            new { bid, request, next = (byte)next }, ct)) == 1;
    }

    public async Task<IReadOnlyList<TradeNotice>> Close(Guid request, Guid owner, CancellationToken ct)
    {
        await using var c = await factory.Open(ct);
        using var tx = c.BeginTransaction();
        var x = await Lock(c, tx, request, ct) ?? throw Gone;
        if (x.Status != 0 || x.OwnerId != owner) throw Gone;
        var (any, accepted) = await c.QuerySingleAsync<(int, int)>(Cmd("SELECT COUNT(*), COALESCE(SUM(CASE WHEN Status = 1 THEN 1 ELSE 0 END), 0) FROM dbo.TradeBids WHERE RequestId = @request;", new { request }, ct, tx));
        if (x.Kind == TradeKind.Auction && any > 0) throw new AppException(409, "Teklif gelmiş açık artırma iptal edilemez.");
        await SetStatus(c, tx, request, accepted > 0 ? TradeStatus.Completed : TradeStatus.Cancelled, ct);
        var notices = await RejectPending(c, tx, x, "Talep kapatıldı", "sahibi tarafından kapatıldı.", ct);
        tx.Commit();
        return notices;
    }

    public async Task<IReadOnlyList<TradeNotice>> Finish(CancellationToken ct)
    {
        await using var c = await factory.Open(ct);
        var ended = (await c.QueryAsync<Guid>(Cmd("SELECT TOP (100) Id FROM dbo.TradeRequests WHERE Status = 0 AND Hidden = 0 AND EndsAt <= SYSUTCDATETIME() ORDER BY EndsAt;", null, ct))).ToList();
        var notices = new List<TradeNotice>();
        foreach (var id in ended)
        {
            using var tx = c.BeginTransaction();
            var x = await Lock(c, tx, id, ct);
            if (x is null || x.Status != 0 || x.EndsAt > DateTime.UtcNow) continue;
            if (x.Kind == TradeKind.Auction)
            {
                var winner = await c.QuerySingleOrDefaultAsync<Guid?>(Cmd("UPDATE dbo.TradeBids SET Status = 1, RespondedAt = SYSUTCDATETIME() OUTPUT inserted.BidderId WHERE RequestId = @id AND Status = 0;", new { id }, ct, tx));
                await SetStatus(c, tx, id, winner is null ? TradeStatus.Expired : TradeStatus.Completed, ct);
                notices.Add(new(x.OwnerId, "Açık artırman bitti", winner is null ? $"\"{x.Title}\" teklif almadan bitti." : $"\"{x.Title}\" sonuçlandı. Kazananın numarası talep sayfasında.", id));
                if (winner is { } w) notices.Add(new(w, "Açık artırmayı kazandın", $"\"{x.Title}\" senin oldu. Satıcının numarası talep sayfasında.", id));
            }
            else
            {
                var accepted = await c.ExecuteScalarAsync<int>(Cmd("SELECT COUNT(*) FROM dbo.TradeBids WHERE RequestId = @id AND Status = 1;", new { id }, ct, tx));
                await SetStatus(c, tx, id, accepted > 0 ? TradeStatus.Completed : TradeStatus.Expired, ct);
                notices.AddRange(await RejectPending(c, tx, x, "Talebin süresi doldu", "için süre doldu.", ct));
                notices.Add(new(x.OwnerId, "Talebinin süresi doldu", $"\"{x.Title}\" yayından kalktı.", id));
            }
            tx.Commit();
        }
        return notices;
    }

    public async Task<bool> SetHidden(Guid request, bool hidden, CancellationToken ct)
    {
        await using var c = await factory.Open(ct);
        return await c.ExecuteAsync(Cmd("UPDATE dbo.TradeRequests SET Hidden = @hidden WHERE Id = @request;", new { request, hidden }, ct)) == 1;
    }

    // ---- Puan ve yorum ----

    public async Task<(Guid A, Guid B)?> AcceptedParties(Guid source, CancellationToken ct)
    {
        await using var c = await factory.Open(ct);
        var rows = (await c.QueryAsync<(Guid, Guid)>(Cmd("""
            SELECT BuyerId, SellerId FROM dbo.Offers WHERE Id = @source AND Status = 1
            UNION ALL
            SELECT b.BidderId, r.OwnerId FROM dbo.TradeBids b JOIN dbo.TradeRequests r ON r.Id = b.RequestId WHERE b.Id = @source AND b.Status = 1;
            """, new { source }, ct))).ToList();
        return rows.Count == 0 ? null : rows[0];
    }

    public async Task AddReview(Guid author, Guid target, ReviewRequest r, CancellationToken ct)
    {
        await using var c = await factory.Open(ct);
        try
        {
            await c.ExecuteAsync(Cmd("INSERT dbo.Reviews(Id, SourceId, AuthorId, TargetId, Stars, Comment) VALUES(NEWID(), @SourceId, @author, @target, @stars, @Comment);",
                new { r.SourceId, author, target, stars = (byte)r.Stars, r.Comment }, ct));
        }
        catch (SqlException e) when (e.Number is 2601 or 2627) { throw new AppException(409, "Bu alışverişi zaten değerlendirdin."); }
    }

    public async Task<IReadOnlyList<ReviewView>> Reviews(Guid target, int page, CancellationToken ct)
    {
        await using var c = await factory.Open(ct);
        return (await c.QueryAsync<ReviewView>(Cmd("""
            SELECT w.Id, w.AuthorId, u.DisplayName AS AuthorName, CAST(w.Stars AS int) AS Stars, w.Comment, w.CreatedAt
            FROM dbo.Reviews w JOIN dbo.Users u ON u.Id = w.AuthorId
            WHERE w.TargetId = @target AND w.Hidden = 0 ORDER BY w.CreatedAt DESC, w.Id OFFSET @skip ROWS FETCH NEXT 20 ROWS ONLY;
            """, new { target, skip = (page - 1) * 20 }, ct))).ToList();
    }

    public async Task<bool> HideReview(Guid id, CancellationToken ct)
    {
        await using var c = await factory.Open(ct);
        return await c.ExecuteAsync(Cmd("UPDATE dbo.Reviews SET Hidden = 1 WHERE Id = @id;", new { id }, ct)) == 1;
    }
}
