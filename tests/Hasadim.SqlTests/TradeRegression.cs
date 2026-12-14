using Dapper;
using Hasadim.Application;
using Hasadim.Core;
using Hasadim.Infrastructure.Database;
using Hasadim.Infrastructure.Identity;
using Hasadim.Infrastructure.Repositories;

// Alım talebi, nakliye, açık artırma, karşı teklif, puan, belge doğrulama, hal fiyatı ve anlık bildirim.
static class TradeRegression
{
    public static async Task Run(SqlConnectionFactory factory, Action<bool, string> check)
    {
        await using var sql = await factory.Open();
        async Task<Guid> NewUser(string name, string phone = "05320000000")
        {
            var id = Guid.NewGuid();
            await sql.ExecuteAsync("""
                INSERT dbo.Users(Id,UserName,NormalizedUserName,Email,NormalizedEmail,DisplayName) VALUES(@id,@mail,UPPER(@mail),@mail,UPPER(@mail),@name);
                INSERT dbo.UserProfiles(UserId,Phone,BusinessName) VALUES(@id,@phone,N'');
                """, new { id, mail = id.ToString("N") + "@trade.test", name, phone });
            return id;
        }
        async Task Fails(int status, Func<Task> action, string message)
        {
            try { await action(); } catch (AppException e) when (e.Status == status) { check(true, message); return; }
            check(false, message);
        }
        Guid buyer = await NewUser("Alıcı"), ali = await NewUser("Ali", "05321111111"), veli = await NewUser("Veli"), noPhone = await NewUser("Telefonsuz", "");
        var repo = new TradeRepository(factory);
        var engagementRepo = new EngagementRepository(factory);
        TradeService As(Guid? user) => new(repo, engagementRepo, new ProfileRepository(factory), new TestUser { Id = user });
        Task<int> Notices(Guid user, string title) => sql.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.Notifications WHERE UserId=@user AND Title=@title", new { user, title });
        Task End(Guid id) => sql.ExecuteAsync("UPDATE dbo.TradeRequests SET EndsAt=DATEADD(second,-1,SYSUTCDATETIME()) WHERE Id=@id", new { id });
        TradeCreateRequest Buy(decimal amount = 50) => new() { Kind = TradeKind.Buy, Kategori = "Meyve", Urun = "Elma", Miktar = amount, Birim = "ton", Il = "Ankara", Ilce = "Çankaya" };

        // ---- Alım talebi ----
        var market = new MarketplaceService(new MarketplaceRepository(factory), new TestUser { Id = ali }, new ProfileRepository(factory));
        var listing = await market.Create(new ListingRequest { Baslik = "Alinin elması", MeyveTuru = "Elma", MiktarKg = 1000, KilogramFiyati = 20, Il = "Isparta", Ilce = "Eğirdir", Aciklama = "x" }, default, ["trade.jpg"]);
        await Fails(401, () => As(null).Create(Buy(), default), "Girişsiz talep açılamaz");
        await Fails(400, () => As(noPhone).Create(Buy(), default), "Telefonu olmayan üye talep açamaz");
        var request = await As(buyer).Create(Buy(), default);
        check(await Notices(ali, "Ürününe alıcı var") == 1 && await Notices(veli, "Ürününe alıcı var") == 0, "Alım talebi yalnızca o ürünü satanlara bildirilir");
        check((await As(null).Search(new TradeQuery { Kind = TradeKind.Buy }, default)).Items.Any(x => x.Id == request), "Açık talep girişsiz görülebilir");
        await Fails(400, () => As(buyer).Bid(request, new() { Amount = 10, Quantity = 1 }, default), "Kendi talebine teklif verilemez");
        await Fails(400, () => As(ali).Bid(request, new() { Amount = 10, Quantity = 51 }, default), "Aranan miktardan fazlası teklif edilemez");
        var bidAli = await As(ali).Bid(request, new() { Amount = 18, Quantity = 30 }, default);
        await Fails(409, () => As(ali).Bid(request, new() { Amount = 17, Quantity = 5 }, default), "Bir üyenin tek bekleyen teklifi olur");
        var bidVeli = await As(veli).Bid(request, new() { Amount = 19, Quantity = 30 }, default);
        check((await As(ali).Detail(request, default)).Bids.Single().Id == bidAli && (await As(null).Detail(request, default)).Bids.Count == 0, "Üye yalnızca kendi teklifini görür");
        check((await As(buyer).Detail(request, default)).Bids.All(b => b.Phone is null), "Kabulden önce telefon görünmez");
        await Fails(403, () => As(veli).Accept(request, bidAli, default), "Talebi başkası sonuçlandıramaz");
        await As(buyer).Accept(request, bidAli, default);
        var partial = await As(buyer).Detail(request, default);
        check(partial.Status == TradeStatus.Open && partial.Kalan == 20 && partial.Bids.Single(b => b.Id == bidAli).Phone == "05321111111", "Kısmi kabulde talep açık kalır, kalan düşer, telefon açılır");
        await Fails(409, () => As(buyer).Accept(request, bidVeli, default), "Kalan miktarı aşan teklif kabul edilemez");
        await As(veli).Withdraw(request, bidVeli, default);
        bidVeli = await As(veli).Bid(request, new() { Amount = 19, Quantity = 20 }, default);
        await As(buyer).Accept(request, bidVeli, default);
        check((await As(buyer).Detail(request, default)).Status == TradeStatus.Completed, "Miktar dolunca talep tamamlanır");

        // ---- Nakliye ----
        var load = new TradeCreateRequest { Kind = TradeKind.Freight, Urun = "Karpuz", Miktar = 20, Birim = "ton", Il = "Adana", Ilce = "Seyhan" };
        await Fails(400, () => As(buyer).Create(load, default), "Nakliyede varış yeri zorunlu");
        load.VarisIl = "İstanbul"; load.VarisIlce = "Bayrampaşa";
        var freight = await As(buyer).Create(load, default);
        var first = await As(ali).Bid(freight, new() { Amount = 40000 }, default);
        await As(veli).Bid(freight, new() { Amount = 42000 }, default);
        await As(buyer).Accept(freight, first, default);
        check((await As(buyer).Detail(freight, default)) is { Status: TradeStatus.Completed } f && f.Bids.Count(b => b.Status == BidStatus.Rejected) == 1 && await Notices(veli, "Talep tamamlandı") == 1, "Nakliye ilk kabulde kapanır, diğerleri bilgilendirilir");

        // ---- Açık artırma ----
        TradeCreateRequest Lot() => new() { Kind = TradeKind.Auction, Kategori = "Meyve", Urun = "Üzüm", Miktar = 5, Birim = "ton", Fiyat = 1000, MinArtis = 100, Il = "Manisa", Ilce = "Alaşehir", Gun = 2 };
        var auction = await As(buyer).Create(Lot(), default);
        await Fails(400, () => As(ali).Bid(auction, new() { Amount = 999 }, default), "Başlangıç fiyatının altı reddedilir");
        await As(ali).Bid(auction, new() { Amount = 1000 }, default);
        await Fails(409, () => As(ali).Bid(auction, new() { Amount = 2000 }, default), "Öndeki üye kendini geçemez");
        await Fails(400, () => As(veli).Bid(auction, new() { Amount = 1099 }, default), "En az artış uygulanır");
        var parallel = await Task.WhenAll(new[] { veli, noPhone }.Select(async u =>
        {
            if (u == noPhone) await sql.ExecuteAsync("UPDATE dbo.UserProfiles SET Phone='05330000000' WHERE UserId=@u", new { u });
            try { await As(u).Bid(auction, new() { Amount = 1100 }, default); return true; } catch (AppException e) when (e.Status == 400) { return false; }
        }));
        check(parallel.Count(x => x) == 1 && (await As(null).Detail(auction, default)).TopBid == 1100, "Aynı tutarlı eşzamanlı tekliflerden yalnızca biri geçer");
        check(await Notices(ali, "Teklifin geçildi") == 1, "Geçilen üye bilgilendirilir");
        await Fails(409, () => As(buyer).Close(auction, default), "Teklif gelmiş artırma iptal edilemez");
        await sql.ExecuteAsync("UPDATE dbo.TradeRequests SET EndsAt=DATEADD(second,60,SYSUTCDATETIME()) WHERE Id=@auction", new { auction });
        await As(ali).Bid(auction, new() { Amount = 1500 }, default);
        check((await As(null).Detail(auction, default)).EndsAt > DateTime.UtcNow.AddMinutes(4), "Son dakika teklifi süreyi uzatır");
        await End(auction);
        await Fails(409, () => As(veli).Bid(auction, new() { Amount = 9000 }, default), "Süre bitince teklif alınmaz");
        await As(null).Finish(default); await As(null).Finish(default);
        var ended = await As(buyer).Detail(auction, default);
        check(ended.Status == TradeStatus.Completed && ended.Bids.Single(b => b.Status == BidStatus.Accepted).BidderId == ali && await Notices(ali, "Açık artırmayı kazandın") == 1, "En yüksek teklif bir kez kazanır");

        // ---- Karşı teklif ----
        EngagementService Offers(Guid user) => new(engagementRepo, new MarketplaceRepository(factory), new TestUser { Id = user });
        var offer = await Offers(veli).MakeOffer(new OfferRequest { ListingId = listing, Amount = 15, Quantity = 100 }, default);
        await Fails(400, () => Offers(ali).CounterOffer(offer, new() { Amount = 15 }, default), "Karşı teklif alıcının teklifinden yüksek olmalı");
        await Offers(ali).CounterOffer(offer, new() { Amount = 18 }, default);
        check((await Offers(veli).Counts(default)).PendingOffers == 1, "Karşı teklif alıcının sayacında görünür");
        await Fails(409, () => Offers(veli).MakeOffer(new OfferRequest { ListingId = listing, Amount = 16, Quantity = 100 }, default), "Karşı teklif beklerken ikinci teklif verilemez");
        await Fails(403, () => Offers(ali).RespondCounter(offer, true, default), "Satıcı kendi karşı teklifini kabul edemez");
        await Fails(404, () => As(veli).Review(new() { SourceId = offer, Stars = 5 }, default), "Kabul edilmeden değerlendirme yapılamaz");
        await Offers(veli).RespondCounter(offer, true, default);
        check((await engagementRepo.FindOffer(offer, default)) is { Status: OfferStatus.Accepted, Amount: 18 }, "Kabul edilen karşı teklif anlaşılan fiyat olur");

        // ---- Puan ve yorum ----
        await Fails(403, () => As(buyer).Review(new() { SourceId = offer, Stars = 1 }, default), "Taraf olmayan değerlendirme yazamaz");
        await As(veli).Review(new() { SourceId = offer, Stars = 4, Comment = "İyi" }, default);
        await Fails(409, () => As(veli).Review(new() { SourceId = offer, Stars = 5 }, default), "Aynı alışveriş iki kez değerlendirilemez");
        await As(buyer).Review(new() { SourceId = bidAli, Stars = 5 }, default);
        var profile = await new ProfileRepository(factory).Find(ali, default);
        check(profile is { Rating: 4.5m, ReviewCount: 2 } && (await As(null).Reviews(ali, 1, default)).Count == 2, "Ortalama puan ve yorumlar profilde görünür");

        // ---- Belge doğrulama ----
        var verification = new VerificationRepository(factory);
        await verification.Add(ali, "CKS", "belge.jpg", default);
        await Fails(409, () => verification.Add(ali, "CKS", "b2.jpg", default), "Bekleyen belge varken ikinci belge alınmaz");
        var waiting = (await verification.Waiting(default)).Single();
        var decision = await verification.Decide(waiting.Id, true, null, buyer, default);
        check(decision?.File == "belge.jpg" && await verification.File(waiting.Id, default) is null && (await verification.Mine(ali, default)).Verified, "Onayda rozet verilir ve belge adı silinir");
        await sql.ExecuteAsync("UPDATE dbo.Users SET DisplayName=N'Başka Ad' WHERE Id=@ali", new { ali });
        check(!(await verification.Mine(ali, default)).Verified, "Ad değişince doğrulanmış rozeti düşer");

        // ---- Öne çıkan ilan ----
        var listings = new MarketplaceRepository(factory);
        await listings.Feature(listing, 7, default);
        await sql.ExecuteAsync("UPDATE dbo.Listings SET OlusturulmaTarihi=DATEADD(day,-5,OlusturulmaTarihi) WHERE Id=@listing", new { listing });
        check((await listings.Search(new ListingQuery { Page = 1, PageSize = 10 }, null, default)).Items[0] is { Featured: true } top && top.Id == listing, "Öne çıkan ilan varsayılan sıralamada üsttedir");

        // ---- Hal fiyatı ----
        check(MarketPriceRepository.Product("KIVI") == "Kivi" && MarketPriceRepository.Product("BİBER  DOLMA") == "Biber" && MarketPriceRepository.Product("NARENCİYE") is null && MarketPriceRepository.Product("CENNET ELMASI") == "Trabzon hurması", "Hal ürün adları doğru ürünle eşleşir");
        var prices = new MarketPriceRepository(factory);
        var day = DateTime.UtcNow.Date;
        await prices.Save("izmir", day.AddDays(-1), [new() { Name = "ELMA", Urun = "Elma", MinPrice = 10, MaxPrice = 30, AvgPrice = 20 }], default);
        await prices.Save("izmir", day, [new() { Name = "ELMA", Urun = "Elma", MinPrice = 20, MaxPrice = 30, AvgPrice = 25 }], default);
        var latest = await prices.Latest("izmir", "Elma", default);
        check(latest.Day == day && latest.Items.Single().OncekiOrtalama == 20, "Son bülten önceki fiyatla birlikte okunur");
        await prices.Save("turkiye", day, [new() { Name = "ELMA", Urun = "Elma", Hacim = 500, AvgPrice = 32 }], default);
        check((await prices.Latest("turkiye", "Elma", default)).Items.Single() is { Hacim: 500, MinPrice: null, AvgPrice: 32 }, "Türkiye geneli ve İzmir bültenleri karışmaz");

        // ---- Nakliye ----
        await sql.ExecuteAsync("UPDATE dbo.UserProfiles SET Activity='Carrier', City=N'Mersin' WHERE UserId=@ali", new { ali });
        var lemons = await As(buyer).Create(new() { Kind = TradeKind.Freight, Urun = "kasalı limon", Miktar = 12, Birim = "ton", Il = "Mersin", Ilce = "Erdemli", VarisIl = "Ankara", VarisIlce = "Akyurt" }, default);
        check(await sql.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.Notifications WHERE Title=N'Yeni yük ilanı' AND Link LIKE '%' + @id", new { id = lemons.ToString() }) == 1, "Yük ilanı yalnızca güzergâhtaki nakliyeciye bildirilir");
        async Task<int> Loads(string? from, string? to) => (await As(null).Search(new() { Kind = TradeKind.Freight, Il = from, VarisIl = to }, default)).Items.Count(x => x.Id == lemons);
        check(await Loads("Mersin", "Ankara") == 1 && await Loads("Ankara", null) == 0 && await Loads(null, "Ankara") == 1, "Yükler nereden ve nereye göre süzülür");

        // ---- Anlık bildirim ----
        var push = new PushRepository(factory);
        await push.Register(buyer, "ExponentPushToken[aaaaaaaaaaaa]", default);
        await push.Claim(default);
        await engagementRepo.Notify(buyer, NotificationKinds.Message, "Yeni mesaj", "gizli içerik", null, null, default);
        var sent = await push.Claim(default);
        check(sent.Count == 1 && !sent[0].Body.Contains("gizli") && (await push.Claim(default)).Count == 0, "Bildirim bir kez gönderilir, mesaj içeriği dışarı çıkmaz");
        await push.Register(veli, "ExponentPushToken[aaaaaaaaaaaa]", default);
        check(await sql.ExecuteScalarAsync<Guid>("SELECT UserId FROM dbo.PushTokens") == veli, "Cihaz el değiştirince bildirim yeni hesaba gider");

        // ---- Hesap silme ----
        var second = await As(buyer).Create(Lot(), default);
        await As(ali).Bid(second, new() { Amount = 1000 }, default);
        await As(veli).Bid(second, new() { Amount = 1200 }, default);
        await verification.Add(veli, "VergiLevhasi", "veli.jpg", default);
        var deleted = await new AccountDeletion(factory).Delete(veli, default);
        check(deleted.Documents.Single() == "veli.jpg" && (await As(null).Detail(second, default)).TopBid == 1000, "Öndeki üye silinince belgesi silinir, önceki teklif öne geçer");
    }
}
