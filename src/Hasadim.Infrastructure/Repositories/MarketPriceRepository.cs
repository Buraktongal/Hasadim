using System.Globalization;
using System.Text;
using Dapper;
using Hasadim.Infrastructure.Database;

namespace Hasadim.Infrastructure.Repositories;

public class MarketPrice
{
    public string Name { get; set; } = "";
    public string Birim { get; set; } = "kg";
    public string? Urun { get; set; }
    // Türkiye geneli bültende en düşük/en yüksek yoktur, işlem hacmi vardır; İzmir bülteninde tersi.
    public decimal? MinPrice { get; set; }
    public decimal? MaxPrice { get; set; }
    public decimal? Hacim { get; set; }
    public decimal AvgPrice { get; set; }
    // Bir önceki bültendeki ortalama (değişim oranı için).
    public decimal? OncekiOrtalama { get; set; }
}

public class MarketPriceRepository(SqlConnectionFactory factory)
{
    public const string Izmir = "izmir", Turkiye = "turkiye";

    // Bültendeki adların başı → uygulamadaki ürün. Aksan farkları (KIVI, BROKOLI, CILEK) yok sayılır.
    private static readonly (string Prefix, string Product)[] Products = new[]
    {
        "Elma", "Armut", "Ayva", "Portakal", "Mandalina", "Limon", "Greyfurt", "Üzüm", "Kiraz", "Vişne", "Şeftali", "Nektarin", "Kayısı", "Erik", "Nar",
        "Çilek", "Ahududu", "Böğürtlen", "Dut", "Karpuz", "Kavun", "Muz", "İncir", "Kivi", "Domates", "Biber", "Patlıcan", "Salatalık", "Kabak", "Patates",
        "Soğan", "Sarımsak", "Havuç", "Lahana", "Karnabahar", "Brokoli", "Marul", "Ispanak", "Pırasa", "Fasulye", "Bezelye", "Bamya", "Enginar", "Turp", "Mantar", "Kestane"
    }.Select(p => (Fold(p), p)).Concat([("AVAKADO", "Avokado"), ("AVOKADO", "Avokado"), ("CENNET ELMASI", "Trabzon hurması"), ("HIYAR", "Salatalık"),
        ("TRABZON HURMASI", "Trabzon hurması"), ("BEYAZ LAHANA", "Lahana"), ("KIRMIZI LAHANA", "Lahana"), ("KARALAHANA", "Lahana")]).ToArray();

    private static string Fold(string value)
    {
        var upper = value.ToUpper(CultureInfo.GetCultureInfo("tr-TR")).Replace('İ', 'I');
        var text = new StringBuilder();
        foreach (var ch in upper.Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark) text.Append(ch);
        return text.ToString();
    }

    public static string? Product(string name)
    {
        var folded = Fold(name.Trim());
        foreach (var (prefix, product) in Products)
            if (folded.StartsWith(prefix, StringComparison.Ordinal) && (folded.Length == prefix.Length || !char.IsLetter(folded[prefix.Length]))) return product;
        return null;
    }

    public async Task<HashSet<DateTime>> Days(string source, DateTime from, CancellationToken ct)
    {
        await using var c = await factory.Open(ct);
        return (await c.QueryAsync<DateTime>(new CommandDefinition("SELECT DISTINCT Day FROM dbo.MarketPrices WHERE Source = @source AND Day >= @from;", new { source, from }, cancellationToken: ct))).ToHashSet();
    }

    public async Task Save(string source, DateTime day, IEnumerable<MarketPrice> prices, CancellationToken ct)
    {
        var rows = prices.DistinctBy(p => (p.Name.ToUpperInvariant(), p.Birim))
            .Select(p => new { source, day = day.Date, p.Name, p.Birim, p.Urun, p.MinPrice, p.MaxPrice, p.AvgPrice, p.Hacim }).ToList();
        if (rows.Count == 0) return;
        await using var c = await factory.Open(ct);
        using var tx = c.BeginTransaction();
        await c.ExecuteAsync(new CommandDefinition("DELETE dbo.MarketPrices WHERE Source = @source AND Day = @day;", new { source, day = day.Date }, tx, cancellationToken: ct));
        await c.ExecuteAsync(new CommandDefinition("INSERT dbo.MarketPrices(Source, Day, Name, Birim, Urun, MinPrice, MaxPrice, AvgPrice, Hacim) VALUES(@source, @day, @Name, @Birim, @Urun, @MinPrice, @MaxPrice, @AvgPrice, @Hacim);", rows, tx, cancellationToken: ct));
        tx.Commit();
    }

    public async Task<(DateTime? Day, IReadOnlyList<MarketPrice> Items)> Latest(string source, string? product, CancellationToken ct)
    {
        await using var c = await factory.Open(ct);
        var day = await c.ExecuteScalarAsync<DateTime?>(new CommandDefinition("SELECT MAX(Day) FROM dbo.MarketPrices WHERE Source = @source;", new { source }, cancellationToken: ct));
        if (day is null) return (null, []);
        var items = (await c.QueryAsync<MarketPrice>(new CommandDefinition("""
            SELECT m.Name, m.Birim, m.Urun, m.MinPrice, m.MaxPrice, m.AvgPrice, m.Hacim,
                (SELECT TOP (1) o.AvgPrice FROM dbo.MarketPrices o WHERE o.Source = m.Source AND o.Name = m.Name AND o.Birim = m.Birim AND o.Day < m.Day ORDER BY o.Day DESC) AS OncekiOrtalama
            FROM dbo.MarketPrices m WHERE m.Source = @source AND m.Day = @day AND (@product IS NULL OR m.Urun = @product) ORDER BY m.Name;
            """, new { source, day, product }, cancellationToken: ct))).ToList();
        return (day, items);
    }
}
