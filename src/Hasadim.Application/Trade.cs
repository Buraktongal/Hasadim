using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Hasadim.Core;

namespace Hasadim.Application;

// Alım talepleri, nakliye ilanları ve açık artırmalar: biri yayımlar, diğerleri teklif verir.

public enum TradeKind : byte { Buy = 0, Freight = 1, Auction = 2 }
public enum TradeStatus : byte { Open = 0, Completed = 1, Cancelled = 2, Expired = 3 }
public enum BidStatus : byte { Pending = 0, Accepted = 1, Rejected = 2, Withdrawn = 3, Outbid = 4 }

public class TradeCreateRequest
{
    [EnumDataType(typeof(TradeKind), ErrorMessage = "Talep türü geçersiz.")] public TradeKind Kind { get; set; }
    [StringLength(20)] public string? Kategori { get; set; }
    // Alım ve artırmada ürün; nakliyede yükün adı.
    [Required(ErrorMessage = "Ürünü yaz."), StringLength(100, MinimumLength = 2)] public string Urun { get; set; } = "";
    [StringLength(100)] public string? Cesit { get; set; }
    [Range(typeof(decimal), "0.01", "100000000", ParseLimitsInInvariantCulture = true, ErrorMessage = "Miktar sıfırdan büyük olmalı.")] public decimal Miktar { get; set; }
    [Required, RegularExpression("^(kg|ton|balya)$", ErrorMessage = "Birim kg, ton veya balya olmalı.")] public string Birim { get; set; } = "kg";
    [Range(typeof(decimal), "0.01", "10000000000", ParseLimitsInInvariantCulture = true, ErrorMessage = "Fiyat sıfırdan büyük olmalı.")] public decimal? Fiyat { get; set; }
    [Range(typeof(decimal), "1", "100000000", ParseLimitsInInvariantCulture = true, ErrorMessage = "En az artış 1 TL olabilir.")] public decimal? MinArtis { get; set; }
    [Required(ErrorMessage = "İl seç."), StringLength(100)] public string Il { get; set; } = "";
    [Required(ErrorMessage = "İlçe seç."), StringLength(100)] public string Ilce { get; set; } = "";
    [StringLength(100)] public string? VarisIl { get; set; }
    [StringLength(100)] public string? VarisIlce { get; set; }
    public DateTime? Tarih { get; set; }
    [StringLength(2000)] public string? Aciklama { get; set; }
    [Range(1, 30, ErrorMessage = "Süre 1 ile 30 gün arasında olmalı.")] public int Gun { get; set; } = 7;
}

public class TradeBidRequest
{
    [Range(typeof(decimal), "0.01", "10000000000", ParseLimitsInInvariantCulture = true, ErrorMessage = "Teklif sıfırdan büyük olmalı.")] public decimal Amount { get; set; }
    [Range(typeof(decimal), "0.01", "100000000", ParseLimitsInInvariantCulture = true, ErrorMessage = "Miktar sıfırdan büyük olmalı.")] public decimal? Quantity { get; set; }
    [StringLength(500)] public string? Note { get; set; }
}

public class TradeQuery
{
    public TradeKind? Kind { get; set; }
    [StringLength(20)] public string? Kategori { get; set; }
    [StringLength(100)] public string? Urun { get; set; }
    [StringLength(100)] public string? Il { get; set; }
    // Nakliyede varış ili; Il yükleme ilidir.
    [StringLength(100)] public string? VarisIl { get; set; }
    // mine: yayımladıklarım, bids: teklif verdiklerim
    [RegularExpression("^(mine|bids)$")] public string? Box { get; set; }
    [Range(1, 10000)] public int Page { get; set; } = 1;
}

public class TradeView
{
    public Guid Id { get; set; }
    public TradeKind Kind { get; set; }
    public Guid OwnerId { get; set; }
    public string OwnerName { get; set; } = "";
    public bool OwnerVerified { get; set; }
    public decimal? OwnerRating { get; set; }
    public int OwnerReviewCount { get; set; }
    public string Title { get; set; } = "";
    public string? Kategori { get; set; }
    public string Urun { get; set; } = "";
    public string? Cesit { get; set; }
    public decimal Miktar { get; set; }
    // Alım talebinde henüz karşılanmamış miktar.
    public decimal Kalan { get; set; }
    public string Birim { get; set; } = "kg";
    public decimal? Fiyat { get; set; }
    public decimal? MinArtis { get; set; }
    public string Il { get; set; } = "";
    public string Ilce { get; set; } = "";
    public string? VarisIl { get; set; }
    public string? VarisIlce { get; set; }
    public DateTime? Tarih { get; set; }
    public string Aciklama { get; set; } = "";
    public TradeStatus Status { get; set; }
    public bool Hidden { get; set; }
    public DateTime EndsAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public int BidCount { get; set; }
    // Yalnızca açık artırmada herkese görünür.
    public decimal? TopBid { get; set; }
    public bool IsMine { get; set; }
    public IReadOnlyList<TradeBidView> Bids { get; set; } = [];
}

public class TradeBidView
{
    public Guid Id { get; set; }
    public Guid RequestId { get; set; }
    public Guid BidderId { get; set; }
    public string BidderName { get; set; } = "";
    public bool BidderVerified { get; set; }
    public decimal? BidderRating { get; set; }
    public decimal Amount { get; set; }
    public decimal? Quantity { get; set; }
    public string? Note { get; set; }
    public BidStatus Status { get; set; }
    public DateTime CreatedAt { get; set; }
    // Karşı tarafın telefonu: yalnızca teklif kabul edildikten sonra dolu gelir.
    public string? Phone { get; set; }
    public bool Reviewed { get; set; }
}

public record TradeNotice(Guid UserId, string Title, string Body, Guid RequestId);
public record BidPlaced(Guid OwnerId, string RequestTitle, Guid? OutbidUser);

public class ReviewRequest
{
    public Guid SourceId { get; set; }
    [Range(1, 5, ErrorMessage = "1 ile 5 arasında puan ver.")] public int Stars { get; set; }
    [StringLength(500)] public string? Comment { get; set; }
}
public class ReviewView
{
    public Guid Id { get; set; }
    public Guid AuthorId { get; set; }
    public string AuthorName { get; set; } = "";
    public int Stars { get; set; }
    public string? Comment { get; set; }
    public DateTime CreatedAt { get; set; }
}

public interface ITradeRepository
{
    Task<(int Open, int Today)> Counts(Guid owner, CancellationToken ct);
    Task Create(Guid id, Guid owner, string title, DateTime endsAt, TradeCreateRequest r, CancellationToken ct);
    // Alım talebine uyan, yayında ilanı olan satıcılara bildirim.
    Task NotifySellers(Guid id, Guid owner, string title, TradeCreateRequest r, CancellationToken ct);
    // Yük ilanının çıkış veya varış ilindeki nakliyecilere bildirim.
    Task NotifyCarriers(Guid id, Guid owner, string title, TradeCreateRequest r, CancellationToken ct);
    Task<Paged<TradeView>> Search(TradeQuery q, Guid? user, CancellationToken ct);
    Task<TradeView?> Find(Guid id, Guid? user, CancellationToken ct);
    Task<IReadOnlyList<TradeBidView>> Bids(Guid request, Guid user, bool owner, CancellationToken ct);
    Task<int> BidsToday(Guid bidder, CancellationToken ct);
    Task<BidPlaced> PlaceBid(Guid id, Guid request, Guid bidder, TradeBidRequest r, CancellationToken ct);
    Task<IReadOnlyList<TradeNotice>> Accept(Guid request, Guid bid, Guid owner, CancellationToken ct);
    Task<bool> SetBid(Guid request, Guid bid, BidStatus next, CancellationToken ct);
    // Talebi kapatır; bekleyen teklif sahiplerine gidecek bildirimleri döndürür.
    Task<IReadOnlyList<TradeNotice>> Close(Guid request, Guid owner, CancellationToken ct);
    // Süresi dolanları sonuçlandırır (artırmada en yüksek teklif kazanır).
    Task<IReadOnlyList<TradeNotice>> Finish(CancellationToken ct);
    Task<bool> SetHidden(Guid request, bool hidden, CancellationToken ct);

    Task<(Guid A, Guid B)?> AcceptedParties(Guid source, CancellationToken ct);
    Task AddReview(Guid author, Guid target, ReviewRequest r, CancellationToken ct);
    Task<IReadOnlyList<ReviewView>> Reviews(Guid target, int page, CancellationToken ct);
    Task<bool> HideReview(Guid id, CancellationToken ct);
}

public class TradeService(ITradeRepository repo, IEngagementRepository engagement, IProfileRepository profiles, ICurrentUser current)
{
    private static readonly CultureInfo Tr = CultureInfo.GetCultureInfo("tr-TR");
    public const int MaxOpen = 10, MaxPerDay = 10, MaxBidsPerDay = 60;
    private Guid User => current.Id ?? throw new AppException(401, "Giriş yapın.");
    public static string Link(Guid id) => "/html/talep.html?id=" + id;
    private static string Money(decimal v) => v.ToString(v == decimal.Truncate(v) ? "N0" : "N2", Tr) + " TL";
    private static string? Clean(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();

    private static void Validate(object request)
    {
        var errors = new List<ValidationResult>();
        if (!Validator.TryValidateObject(request, new ValidationContext(request), errors, true))
            throw new AppException(400, string.Join(" ", errors.Select(x => x.ErrorMessage)));
    }

    // Kabulden sonra iki taraf telefonla anlaşır; bu yüzden ikisinin de profilinde numara olmalı.
    private async Task RequirePhone(Guid user, CancellationToken ct)
    {
        var phone = (await profiles.Find(user, ct))?.Phone ?? "";
        if (phone.Count(char.IsAsciiDigit) < 10)
            throw new AppException(400, "Devam etmek için Profilim → Bilgilerimi düzenle bölümünden telefon numaranı kaydet.");
    }

    private async Task Send(IEnumerable<TradeNotice> notices, CancellationToken ct)
    {
        foreach (var n in notices)
        {
            // Bildirim hatası tamamlanmış işlemi geri almaz.
            try { await engagement.Notify(n.UserId, NotificationKinds.Trade, n.Title, n.Body, Link(n.RequestId), null, ct); }
            catch (Exception e) when (e is not OperationCanceledException) { }
        }
    }

    public async Task<Guid> Create(TradeCreateRequest r, CancellationToken ct)
    {
        var owner = User;
        Validate(r);
        r.Urun = r.Urun.Trim(); r.Cesit = Clean(r.Cesit); r.Il = r.Il.Trim(); r.Ilce = r.Ilce.Trim(); r.Aciklama = Clean(r.Aciklama) ?? "";
        if (r.Tarih is { } d && d.Date < DateTime.UtcNow.Date.AddDays(-1)) throw new AppException(400, "Tarih geçmişte olamaz.");
        if (r.Kind == TradeKind.Freight)
        {
            r.VarisIl = Clean(r.VarisIl) ?? throw new AppException(400, "Varış ilini seç.");
            r.VarisIlce = Clean(r.VarisIlce) ?? throw new AppException(400, "Varış ilçesini seç.");
            r.Kategori = null; r.Cesit = null;
        }
        else
        {
            if (r.Kategori is null || !ListingCategories.All.Contains(r.Kategori) || r.Kategori == ListingCategories.Arazi) throw new AppException(400, "Kategori seç.");
            r.VarisIl = r.VarisIlce = null;
        }
        if (r.Kind == TradeKind.Auction)
        {
            if (r.Fiyat is null) throw new AppException(400, "Başlangıç fiyatını yaz.");
            if (r.MinArtis is null) throw new AppException(400, "En az artış tutarını yaz.");
            if (r.Gun > 14) throw new AppException(400, "Açık artırma en fazla 14 gün sürebilir.");
        }
        else r.MinArtis = null;
        await RequirePhone(owner, ct);
        var (open, today) = await repo.Counts(owner, ct);
        if (open >= MaxOpen) throw new AppException(400, "Aynı anda en fazla " + MaxOpen + " açık talebin olabilir. Önce birini kapat.");
        if (today >= MaxPerDay) throw new AppException(429, "24 saatte en fazla " + MaxPerDay + " talep yayımlayabilirsin.");

        var amount = r.Miktar.ToString("#,0.##", Tr) + " " + r.Birim;
        var product = r.Cesit is null ? r.Urun : r.Urun + " (" + r.Cesit + ")";
        var title = r.Kind switch
        {
            TradeKind.Buy => $"{amount} {product} aranıyor",
            TradeKind.Freight => $"{r.Il} → {r.VarisIl}: {amount} {product}",
            _ => $"{amount} {product} açık artırması"
        };
        if (title.Length > 200) title = title[..200];
        var id = Guid.NewGuid();
        await repo.Create(id, owner, title, DateTime.UtcNow.AddDays(r.Gun), r, ct);
        if (r.Kind != TradeKind.Auction)
        {
            try { await (r.Kind == TradeKind.Buy ? repo.NotifySellers(id, owner, title, r, ct) : repo.NotifyCarriers(id, owner, title, r, ct)); }
            catch (Exception e) when (e is not OperationCanceledException) { }
        }
        return id;
    }

    public Task<Paged<TradeView>> Search(TradeQuery q, CancellationToken ct)
    {
        Validate(q);
        return repo.Search(q, q.Box is null ? current.Id : User, ct);
    }

    public async Task<TradeView> Detail(Guid id, CancellationToken ct)
    {
        var x = await repo.Find(id, current.Id, ct);
        if (x is null || (x.Hidden && !x.IsMine && !current.IsAdmin)) throw new AppException(404, "Talep bulunamadı.");
        if (current.Id is { } user) x.Bids = await repo.Bids(id, user, x.IsMine, ct);
        return x;
    }

    private async Task<TradeView> Open(Guid id, Guid user, CancellationToken ct)
    {
        var x = await repo.Find(id, user, ct);
        if (x is null || x.Hidden) throw new AppException(404, "Talep bulunamadı.");
        if (x.Status != TradeStatus.Open || x.EndsAt <= DateTime.UtcNow) throw new AppException(409, "Bu talep artık teklife açık değil.");
        return x;
    }

    public async Task<Guid> Bid(Guid id, TradeBidRequest r, CancellationToken ct)
    {
        var user = User;
        Validate(r);
        if (decimal.Round(r.Amount, 2) != r.Amount) throw new AppException(400, "Teklif tutarı en fazla iki ondalık içerebilir.");
        var x = await Open(id, user, ct);
        if (x.OwnerId == user) throw new AppException(400, "Kendi talebine teklif veremezsin.");
        if (await engagement.IsBlocked(user, x.OwnerId, ct)) throw new AppException(403, "Bu üyeye teklif gönderilemiyor.");
        if (x.Kind == TradeKind.Buy)
        {
            if (r.Quantity is null) throw new AppException(400, "Verebileceğin miktarı yaz.");
            if (r.Quantity > x.Kalan) throw new AppException(400, "Aranan miktardan fazla yazamazsın. Kalan: " + x.Kalan.ToString("#,0.##", Tr) + " " + x.Birim + ".");
        }
        else r.Quantity = null;
        r.Note = Clean(r.Note);
        await RequirePhone(user, ct);
        if (await repo.BidsToday(user, ct) >= MaxBidsPerDay) throw new AppException(429, "24 saatte en fazla " + MaxBidsPerDay + " teklif verebilirsin.");
        var bid = Guid.NewGuid();
        var placed = await repo.PlaceBid(bid, id, user, r, ct);
        var notices = new List<TradeNotice>
        {
            new(placed.OwnerId, "Yeni teklif", $"\"{placed.RequestTitle}\" için {Money(r.Amount)} teklif geldi.", id)
        };
        if (placed.OutbidUser is { } previous)
            notices.Add(new(previous, "Teklifin geçildi", $"\"{placed.RequestTitle}\" için yeni en yüksek teklif {Money(r.Amount)}.", id));
        await Send(notices, ct);
        return bid;
    }

    public async Task Accept(Guid id, Guid bid, CancellationToken ct)
    {
        var user = User;
        var x = await Open(id, user, ct);
        if (x.OwnerId != user) throw new AppException(403, "Bu talep sana ait değil.");
        if (x.Kind == TradeKind.Auction) throw new AppException(400, "Açık artırma süresi dolunca en yüksek teklif kendiliğinden kazanır.");
        await Send(await repo.Accept(id, bid, user, ct), ct);
    }

    public async Task Reject(Guid id, Guid bid, CancellationToken ct)
    {
        var user = User;
        var x = await Open(id, user, ct);
        if (x.OwnerId != user) throw new AppException(403, "Bu talep sana ait değil.");
        if (x.Kind == TradeKind.Auction) throw new AppException(400, "Açık artırmada teklif reddedilemez.");
        var target = (await repo.Bids(id, user, true, ct)).FirstOrDefault(b => b.Id == bid) ?? throw new AppException(404, "Teklif bulunamadı.");
        if (!await repo.SetBid(id, bid, BidStatus.Rejected, ct)) throw new AppException(409, "Bu teklif artık yanıt beklemiyor.");
        await Send([new(target.BidderId, "Teklifin reddedildi", $"\"{x.Title}\" için verdiğin teklif reddedildi.", id)], ct);
    }

    public async Task Withdraw(Guid id, Guid bid, CancellationToken ct)
    {
        var user = User;
        var x = await Open(id, user, ct);
        if (x.Kind == TradeKind.Auction) throw new AppException(400, "Açık artırmada verilen teklif geri çekilemez.");
        if (x.OwnerId == user || (await repo.Bids(id, user, false, ct)).All(b => b.Id != bid)) throw new AppException(404, "Teklif bulunamadı.");
        if (!await repo.SetBid(id, bid, BidStatus.Withdrawn, ct)) throw new AppException(409, "Yalnızca yanıt bekleyen teklif geri çekilebilir.");
        await Send([new(x.OwnerId, "Teklif geri çekildi", $"\"{x.Title}\" için verilen bir teklif geri çekildi.", id)], ct);
    }

    public async Task Close(Guid id, CancellationToken ct)
    {
        var user = User;
        var x = await Open(id, user, ct);
        if (x.OwnerId != user) throw new AppException(403, "Bu talep sana ait değil.");
        await Send(await repo.Close(id, user, ct), ct);
    }

    // Arka plan görevi çağırır; oturum gerektirmez.
    public async Task Finish(CancellationToken ct) => await Send(await repo.Finish(ct), ct);

    public async Task Review(ReviewRequest r, CancellationToken ct)
    {
        var user = User;
        Validate(r);
        r.Comment = Clean(r.Comment);
        var parties = await repo.AcceptedParties(r.SourceId, ct) ?? throw new AppException(404, "Değerlendirilecek tamamlanmış bir teklif bulunamadı.");
        if (user != parties.A && user != parties.B) throw new AppException(403, "Yalnızca teklifin tarafları değerlendirme yapabilir.");
        var target = user == parties.A ? parties.B : parties.A;
        await repo.AddReview(user, target, r, ct);
        try
        {
            await engagement.Notify(target, NotificationKinds.Trade, "Yeni değerlendirme", $"Bir alışverişin için {r.Stars} yıldız aldın.",
                "/html/satici.html?id=" + target, null, ct);
        }
        catch (Exception e) when (e is not OperationCanceledException) { }
    }

    public Task<IReadOnlyList<ReviewView>> Reviews(Guid target, int page, CancellationToken ct) =>
        page is < 1 or > 10000 ? throw new AppException(400, "Sayfa geçersiz.") : repo.Reviews(target, page, ct);
}
