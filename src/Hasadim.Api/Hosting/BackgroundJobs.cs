using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Hasadim.Application;
using Hasadim.Infrastructure.Repositories;

namespace Hasadim.Api.Hosting;

/// <summary>Süresi dolan talep ve açık artırmaları sonuçlandırır, bekleyen bildirimleri telefonlara gönderir.</summary>
public class TradeWorker(IServiceScopeFactory scopes, IHttpClientFactory http, IConfiguration config, ILogger<TradeWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(15));
        try
        {
            while (await timer.WaitForNextTickAsync(stop))
            {
                await Run("Talep sonuçlandırma", s => s.GetRequiredService<TradeService>().Finish(stop), stop);
                if (config.GetValue("Push:Enabled", true)) await Run("Anlık bildirim", s => Push(s.GetRequiredService<PushRepository>(), stop), stop);
            }
        }
        catch (OperationCanceledException) { }
    }

    private async Task Run(string name, Func<IServiceProvider, Task> job, CancellationToken stop)
    {
        try
        {
            using var scope = scopes.CreateScope();
            await job(scope.ServiceProvider);
        }
        catch (Exception e) when (!stop.IsCancellationRequested) { logger.LogWarning(e, "{Job} tamamlanamadı; sonraki turda tekrar denenecek.", name); }
    }

    // Expo Push API: en fazla 100 bildirim tek istekte gider. Kaldırılmış uygulamanın anahtarı silinir.
    private async Task Push(PushRepository repo, CancellationToken stop)
    {
        var items = await repo.Claim(stop);
        foreach (var batch in items.Chunk(100))
        {
            using var response = await http.CreateClient("expo").PostAsJsonAsync("https://exp.host/--/api/v2/push/send",
                batch.Select(x => new { to = x.Token, title = x.Title, body = x.Body, sound = "default", channelId = "default", data = new { link = x.Link } }), stop);
            response.EnsureSuccessStatusCode();
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(stop));
            if (!json.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array) continue;
            var i = 0;
            foreach (var ticket in data.EnumerateArray())
            {
                var token = i < batch.Length ? batch[i++].Token : null;
                if (token is not null && ticket.TryGetProperty("details", out var d) && d.ValueKind == JsonValueKind.Object &&
                    d.TryGetProperty("error", out var error) && error.GetString() == "DeviceNotRegistered")
                    await repo.Remove(null, token, stop);
            }
        }
    }
}

/// <summary>
/// Günlük hal bültenlerini alır: Türkiye geneli ortalamalar (Ticaret Bakanlığı Hal Kayıt Sistemi) ve
/// İzmir hali (Açık Veri Portalı, CC BY 4.0). Kaynaklara hiçbir kullanıcı bilgisi gönderilmez.
/// </summary>
public class MarketPriceWorker(IServiceScopeFactory scopes, IHttpClientFactory http, IConfiguration config, ILogger<MarketPriceWorker> logger) : BackgroundService
{
    private const int BackDays = 14;

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        if (!config.GetValue("HalPrices:Enabled", true)) return;
        using var timer = new PeriodicTimer(TimeSpan.FromHours(3));
        try
        {
            do
            {
                // Kaynaklar birbirini beklemez: biri kapalıyken diğeri güncellenir.
                if (config.GetValue("HalPrices:Turkiye", true)) await Try("Türkiye geneli", RefreshTurkiye, stop);
                if (config.GetValue("HalPrices:Izmir", true)) await Try("İzmir", RefreshIzmir, stop);
            } while (await timer.WaitForNextTickAsync(stop));
        }
        catch (OperationCanceledException) { }
    }

    private async Task Try(string source, Func<MarketPriceRepository, CancellationToken, Task> job, CancellationToken stop)
    {
        try
        {
            using var scope = scopes.CreateScope();
            await job(scope.ServiceProvider.GetRequiredService<MarketPriceRepository>(), stop);
        }
        catch (Exception e) when (!stop.IsCancellationRequested) { logger.LogWarning(e, "{Source} hal fiyatları alınamadı; 3 saat sonra tekrar denenecek.", source); }
    }

    // Bakanlık sayfası yalnızca son bülteni verir. Yeni bülten yoksa tek sayfa okunur; varsa sayfanın
    // kendi "Excel'e Çıkar" düğmesi kullanılarak bütün liste bir kerede alınır.
    private const string HksUrl = "https://www.hal.gov.tr/Sayfalar/FiyatDetaylari.aspx";
    private async Task RefreshTurkiye(MarketPriceRepository repo, CancellationToken stop)
    {
        var client = http.CreateClient("hal");
        var page = await client.GetStringAsync(HksUrl, stop);
        var day = BulletinDay(page) ?? throw new InvalidDataException("Hal Kayıt Sistemi sayfasında bülten tarihi bulunamadı.");
        if ((await repo.Days(MarketPriceRepository.Turkiye, day, stop)).Contains(day)) return;
        var prefix = Regex.Match(page, "name=\"([^\"]*)btnExcel\"").Groups[1].Value;
        if (prefix.Length == 0) throw new InvalidDataException("Hal Kayıt Sistemi sayfasının yapısı değişmiş.");
        var form = new Dictionary<string, string>();
        foreach (Match input in Regex.Matches(page, "<input[^>]*type=\"hidden\"[^>]*>"))
        {
            var name = Regex.Match(input.Value, "name=\"([^\"]*)\"").Groups[1].Value;
            if (name.Length > 0) form[name] = WebUtility.HtmlDecode(Regex.Match(input.Value, "value=\"([^\"]*)\"").Groups[1].Value);
        }
        form[prefix + "rblExcelOptions"] = "2"; // tüm sayfalar
        form[prefix + "btnExcel"] = "Excel'e Çıkar";
        using var response = await client.PostAsync(HksUrl, new FormUrlEncodedContent(form), stop);
        response.EnsureSuccessStatusCode();
        var sheet = System.Text.Encoding.Unicode.GetString(await response.Content.ReadAsByteArrayAsync(stop));
        var prices = ParseTurkiye(sheet);
        if (BulletinDay(sheet) != day || prices.Count == 0) throw new InvalidDataException("Hal Kayıt Sistemi bülteni okunamadı.");
        await repo.Save(MarketPriceRepository.Turkiye, day, prices, stop);
    }

    // "Bülten Tarihi : 15.12.2026 (14.12.2026 Tarihli Veriler Kullanılmıştır.)" → verinin ait olduğu gün.
    public static DateTime? BulletinDay(string html)
    {
        var m = Regex.Match(WebUtility.HtmlDecode(html), @"\((\d{2}\.\d{2}\.\d{4})\s+Tarihli Veriler");
        return m.Success && DateTime.TryParseExact(m.Groups[1].Value, "dd.MM.yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : null;
    }

    // Aynı çeşidin geleneksel, iyi tarım ve organik satırları işlem hacmine göre ağırlıklı ortalamayla birleşir.
    public static List<MarketPrice> ParseTurkiye(string html)
    {
        var rows = new List<(string Product, string Name, string Unit, decimal Price, decimal Volume)>();
        foreach (Match tr in Regex.Matches(html, "<tr[^>]*>(.*?)</tr>", RegexOptions.Singleline))
        {
            var cells = Regex.Matches(tr.Groups[1].Value, "<td[^>]*>(.*?)</td>", RegexOptions.Singleline)
                .Select(m => Regex.Replace(WebUtility.HtmlDecode(Regex.Replace(m.Groups[1].Value, "<[^>]+>", "")), @"\s+", " ").Trim()).ToArray();
            if (cells.Length != 6 || !decimal.TryParse(cells[3], NumberStyles.Number, Tr, out var price) || !decimal.TryParse(cells[4], NumberStyles.Number, Tr, out var volume) || price <= 0 || volume <= 0) continue;
            // "ELMA STARKING" / "ELMA, STARKİNG" gibi tekrarlar tek ad olur; "DOMATES" / "SALKIM" → "DOMATES SALKIM".
            string product = cells[0], kind = cells[1].Replace(",", "");
            var same = string.Compare(product, kind, Tr, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) == 0 || product.Replace('İ', 'I') == kind.Replace('İ', 'I');
            var name = same ? product : kind.StartsWith(product + " ", StringComparison.Ordinal) ? kind : product + " " + kind;
            var unit = cells[5].ToLower(Tr);
            if (product.Length == 0 || name.Length > 100 || unit.Length is 0 or > 10) continue;
            rows.Add((product, DisplayName(name), unit, price, volume));
        }
        return rows.GroupBy(x => (x.Name, x.Unit)).Select(g => new MarketPrice
        {
            Name = g.Key.Name, Birim = g.Key.Unit, Urun = MarketPriceRepository.Product(g.First().Product),
            Hacim = g.Sum(x => x.Volume), AvgPrice = Math.Round(g.Sum(x => x.Price * x.Volume) / g.Sum(x => x.Volume), 2)
        }).ToList();
    }

    private async Task RefreshIzmir(MarketPriceRepository repo, CancellationToken stop)
    {
        var today = DateTime.UtcNow.AddHours(3).Date; // Türkiye saati
        var known = await repo.Days(MarketPriceRepository.Izmir, today.AddDays(-BackDays), stop);
        for (var day = today; day > today.AddDays(-BackDays); day = day.AddDays(-1))
        {
            if (known.Contains(day)) continue;
            using var response = await http.CreateClient("hal").GetAsync($"https://openapi.izmir.bel.tr/api/ibb/halfiyatlari/sebzemeyve/{day:yyyy-MM-dd}", stop);
            if (response.StatusCode is HttpStatusCode.NoContent or HttpStatusCode.NotFound) continue; // bülten yok (ör. pazar)
            response.EnsureSuccessStatusCode();
            await repo.Save(MarketPriceRepository.Izmir, day, Parse(await response.Content.ReadAsStringAsync(stop), day), stop);
            await Task.Delay(300, stop);
        }
    }

    // Bültende bazı adlar Türkçe karaktersiz ve hepsi büyük harfle yazılır: "ARMUT DEVECI" → "Armut Deveci".
    private static readonly CultureInfo Tr = new("tr-TR");
    private static readonly Dictionary<string, string> Spelling = new()
    {
        ["DEVECI"] = "DEVECİ", ["S.MARIA"] = "S.MARİA", ["BROKOLI"] = "BROKOLİ", ["CILEK"] = "ÇİLEK", ["DENIZ"] = "DENİZ", ["ANJELIKA"] = "ANJELİKA", ["CALI"] = "ÇALI",
        ["HINDISTAN"] = "HİNDİSTAN", ["CEVIZI"] = "CEVİZİ", ["KEREVIZ"] = "KEREVİZ", ["KIVI"] = "KİVİ", ["ITHAL"] = "İTHAL", ["YERLI"] = "YERLİ", ["SEMIZ"] = "SEMİZ"
    };
    private static string DisplayName(string name) => Regex.Replace(
        string.Join(' ', name.Split(' ').Select(w => Spelling.GetValueOrDefault(w, w))).ToLower(Tr), @"(^|[\s(.])\p{L}", m => m.Value.ToUpper(Tr));

    public static List<MarketPrice> Parse(string json, DateTime day)
    {
        var list = new List<MarketPrice>();
        using var document = JsonDocument.Parse(json);
        // Başka bir günün bülteni dönerse o güne yazılmaz.
        if (!document.RootElement.TryGetProperty("BultenTarihi", out var date) || !date.TryGetDateTime(out var bulletin) || bulletin.Date != day.Date ||
            !document.RootElement.TryGetProperty("HalFiyatListesi", out var rows) || rows.ValueKind != JsonValueKind.Array) return list;
        foreach (var x in rows.EnumerateArray())
        {
            var name = string.Join(' ', (x.GetProperty("MalAdi").GetString() ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries));
            var unit = (x.GetProperty("Birim").GetString() ?? "").Trim() switch { "KG" => "kg", "ADET" => "adet", "BAĞ" => "bağ", var other => other };
            var min = x.GetProperty("AsgariUcret").GetDecimal();
            var max = x.GetProperty("AzamiUcret").GetDecimal();
            var avg = x.GetProperty("OrtalamaUcret").GetDecimal();
            if (name.Length is 0 or > 100 || unit.Length is 0 or > 10 || min <= 0 || max < min) continue;
            list.Add(new() { Name = DisplayName(name), Birim = unit, Urun = MarketPriceRepository.Product(name), MinPrice = min, MaxPrice = max, AvgPrice = avg });
        }
        return list;
    }
}
