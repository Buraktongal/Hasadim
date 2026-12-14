using System.ComponentModel.DataAnnotations;
using Hasadim.Api.Hosting;
using Hasadim.Api.Media;
using Hasadim.Application;
using Hasadim.Infrastructure.Repositories;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Hasadim.Api.Controllers;

// Alım talepleri, nakliye ilanları ve açık artırmalar.
[ApiController, Route("api/talepler")]
public class TradeController(TradeService service) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] TradeQuery query, CancellationToken ct) => Ok(await service.Search(query, ct));

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Detail(Guid id, CancellationToken ct) => Ok(await service.Detail(id, ct));

    [Authorize, HttpPost]
    public async Task<IActionResult> Create(TradeCreateRequest request, CancellationToken ct)
    {
        var id = await service.Create(request, ct);
        return Ok(new { id, mesaj = "Yayımlandı. Teklif gelince bildirim alacaksın." });
    }

    [Authorize, HttpPost("{id:guid}/teklif")]
    public async Task<IActionResult> Bid(Guid id, TradeBidRequest request, CancellationToken ct) =>
        Ok(new { id = await service.Bid(id, request, ct), mesaj = "Teklifin iletildi." });

    [Authorize, HttpPost("{id:guid}/teklif/{bid:guid}/kabul")]
    public async Task<IActionResult> Accept(Guid id, Guid bid, CancellationToken ct)
    {
        await service.Accept(id, bid, ct);
        return Ok(new { mesaj = "Teklifi kabul ettin. Telefon numarası teklifin yanında görünüyor." });
    }

    [Authorize, HttpPost("{id:guid}/teklif/{bid:guid}/ret")]
    public async Task<IActionResult> Reject(Guid id, Guid bid, CancellationToken ct)
    {
        await service.Reject(id, bid, ct);
        return Ok(new { mesaj = "Teklif reddedildi." });
    }

    [Authorize, HttpPost("{id:guid}/teklif/{bid:guid}/geri-cek")]
    public async Task<IActionResult> Withdraw(Guid id, Guid bid, CancellationToken ct)
    {
        await service.Withdraw(id, bid, ct);
        return Ok(new { mesaj = "Teklifin geri çekildi." });
    }

    [Authorize, HttpPost("{id:guid}/kapat")]
    public async Task<IActionResult> Close(Guid id, CancellationToken ct)
    {
        await service.Close(id, ct);
        return Ok(new { mesaj = "Talep kapatıldı." });
    }
}

// Puan ve yorum: yalnızca kabul edilmiş bir teklifin tarafları yazabilir, herkes okuyabilir.
[ApiController, Route("api/reviews")]
public class ReviewsController(TradeService service) : ControllerBase
{
    [HttpGet("{userId:guid}")]
    public async Task<IActionResult> List(Guid userId, [FromQuery] int page = 1, CancellationToken ct = default) => Ok(await service.Reviews(userId, page, ct));

    [Authorize, HttpPost]
    public async Task<IActionResult> Create(ReviewRequest request, CancellationToken ct)
    {
        await service.Review(request, ct);
        return Ok(new { mesaj = "Değerlendirmen kaydedildi. Teşekkürler." });
    }
}

// Hal fiyatları: Türkiye geneli (Ticaret Bakanlığı Hal Kayıt Sistemi) veya İzmir hali bülteni.
[ApiController, Route("api/hal-fiyatlari")]
public class MarketPricesController(MarketPriceRepository prices) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Latest([FromQuery, StringLength(100)] string? urun, [FromQuery, RegularExpression("^(turkiye|izmir)$")] string kaynak = MarketPriceRepository.Turkiye, CancellationToken ct = default)
    {
        var (day, items) = await prices.Latest(kaynak, string.IsNullOrWhiteSpace(urun) ? null : urun.Trim(), ct);
        // Çeşitlerin işlem hacmine göre ağırlıklı kg ortalaması.
        var sold = items.Where(x => x.Birim == "kg" && x.Hacim > 0).ToList();
        var volume = sold.Sum(x => x.Hacim!.Value);
        return Ok(new { kaynak, tarih = day, ortalama = volume > 0 ? Math.Round(sold.Sum(x => x.AvgPrice * x.Hacim!.Value) / volume, 2) : (decimal?)null, hacim = volume, items });
    }
}

// Belgeyle doğrulama: belge özel klasörde tutulur, yalnızca yönetici görür, karar verilince silinir.
[ApiController, Authorize, Route("api/verification")]
public class VerificationController(VerificationRepository repo, ICurrentUser current, IWebHostEnvironment env, IConfiguration config) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Mine(CancellationToken ct)
    {
        var (verified, last) = await repo.Mine(current.Id!.Value, ct);
        return Ok(new { verified, last = last is null ? null : new { last.Kind, last.Status, last.Note, last.CreatedAt } });
    }

    [HttpPost, RequestSizeLimit(7_000_000)]
    public async Task<IActionResult> Upload(IFormFile file, [FromForm] string kind, CancellationToken ct)
    {
        if (kind is not ("VergiLevhasi" or "CKS")) return BadRequest(new { mesaj = "Belge türünü seç." });
        if (file.Length is < 12 or > 6_000_000) return BadRequest(new { mesaj = "Belge fotoğrafı en fazla 6 MB olabilir." });
        var folder = StoragePaths.Folder(config, env, "belgeler");
        var name = await PhotoProcessor.Save(file, folder, ct);
        try { await repo.Add(current.Id!.Value, kind, name, ct); }
        catch { StoragePaths.DeleteFiles(folder, [name]); throw; }
        return Ok(new { mesaj = "Belgen alındı. İnceleme sonucunu bildirimlerinde göreceksin." });
    }
}

public class PushTokenRequest
{
    [Required, StringLength(200), RegularExpression(@"^Expo(nent)?PushToken\[[A-Za-z0-9_-]{10,150}\]$", ErrorMessage = "Cihaz anahtarı geçersiz.")]
    public string Token { get; set; } = "";
}

// Mobil uygulamanın anlık bildirim anahtarı.
[ApiController, Authorize, Route("api/me/push-token")]
public class PushTokenController(PushRepository repo, ICurrentUser current) : ControllerBase
{
    [HttpPost]
    public async Task<IActionResult> Register(PushTokenRequest request, CancellationToken ct)
    {
        await repo.Register(current.Id!.Value, request.Token, ct);
        return Ok();
    }

    [HttpPost("remove")]
    public async Task<IActionResult> Remove(PushTokenRequest request, CancellationToken ct)
    {
        await repo.Remove(current.Id!.Value, request.Token, ct);
        return Ok();
    }
}
