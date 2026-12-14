using Hasadim.Application;
using Microsoft.AspNetCore.Http;
using SkiaSharp;

namespace Hasadim.Api.Media;

/// <summary>
/// Yüklenen fotoğrafı çözüp yeniden JPEG olarak kodlar. Dosyadaki EXIF bilgileri (GPS konumu, cihaz, tarih)
/// böylece hiç kaydedilmez; fotoğraf doğru yöne çevrilir ve uzun kenarı en fazla <see cref="MaxSide"/> piksel olur.
/// </summary>
public static class PhotoProcessor
{
    public const int MaxSide = 1600;
    private const int Quality = 85;
    // Küçük dosyada dev boyut bildiren görseller belleği tüketmesin.
    private const long MaxPixels = 100_000_000;
    private static readonly SemaphoreSlim Gate = new(2);

    /// <summary>Fotoğrafı klasöre kaydeder ve sunucuda üretilen dosya adını döndürür.</summary>
    public static async Task<string> Save(IFormFile file, string folder, CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        await file.CopyToAsync(buffer, ct);
        byte[] jpeg;
        await Gate.WaitAsync(ct);
        try { jpeg = Clean(buffer.ToArray()); }
        finally { Gate.Release(); }

        Directory.CreateDirectory(folder);
        var name = Guid.NewGuid().ToString("N") + ".jpg";
        var path = Path.Combine(folder, name);
        try { await File.WriteAllBytesAsync(path, jpeg, ct); }
        catch { File.Delete(path); throw; }
        return name;
    }

    public static byte[] Clean(byte[] source)
    {
        using var data = SKData.CreateCopy(source);
        using var codec = SKCodec.Create(data);
        if (codec is null || codec.EncodedFormat is not (SKEncodedImageFormat.Jpeg or SKEncodedImageFormat.Png or SKEncodedImageFormat.Webp))
            throw new AppException(400, "JPG, PNG veya WebP fotoğraf seçin.");
        if ((long)codec.Info.Width * codec.Info.Height > MaxPixels)
            throw new AppException(400, "Fotoğrafın boyutları çok büyük. Daha küçük bir fotoğraf seçin.");

        // JPEG'de çözme sırasında küçültme belleği azaltır; diğer biçimlerde boyut aynı kalır.
        var wanted = Math.Min(1f, (float)MaxSide / Math.Max(codec.Info.Width, codec.Info.Height));
        var size = codec.GetScaledDimensions(wanted);
        if (Math.Max(size.Width, size.Height) < MaxSide && wanted < 1f) size = codec.Info.Size;
        using var bitmap = new SKBitmap(new SKImageInfo(size.Width, size.Height, SKColorType.Rgba8888, SKAlphaType.Premul, SKColorSpace.CreateSrgb()));
        if (codec.GetPixels(bitmap.Info, bitmap.GetPixels()) != SKCodecResult.Success)
            throw new AppException(400, "Fotoğraf dosyası bozuk veya okunamıyor.");

        var origin = codec.EncodedOrigin;
        var swap = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        var scale = Math.Min(1f, (float)MaxSide / Math.Max(size.Width, size.Height));
        var width = Math.Max(1, (int)Math.Round(size.Width * scale));
        var height = Math.Max(1, (int)Math.Round(size.Height * scale));

        using var surface = SKSurface.Create(new SKImageInfo(swap ? height : width, swap ? width : height, SKColorType.Rgba8888, SKAlphaType.Premul, SKColorSpace.CreateSrgb()));
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.White); // JPEG saydamlık taşımaz.
        canvas.Concat(Orientation(origin, width, height));
        using var image = SKImage.FromBitmap(bitmap);
        canvas.DrawImage(image, new SKRect(0, 0, width, height), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        using var result = surface.Snapshot();
        using var encoded = result.Encode(SKEncodedImageFormat.Jpeg, Quality);
        return encoded.ToArray();
    }

    // EXIF yön bilgisini piksellere uygular (w, h: çevrilmeden önceki boyut).
    private static SKMatrix Orientation(SKEncodedOrigin origin, int w, int h) => origin switch
    {
        SKEncodedOrigin.TopRight => new(-1, 0, w, 0, 1, 0, 0, 0, 1),
        SKEncodedOrigin.BottomRight => new(-1, 0, w, 0, -1, h, 0, 0, 1),
        SKEncodedOrigin.BottomLeft => new(1, 0, 0, 0, -1, h, 0, 0, 1),
        SKEncodedOrigin.LeftTop => new(0, 1, 0, 1, 0, 0, 0, 0, 1),
        SKEncodedOrigin.RightTop => new(0, -1, h, 1, 0, 0, 0, 0, 1),
        SKEncodedOrigin.RightBottom => new(0, -1, h, -1, 0, w, 0, 0, 1),
        SKEncodedOrigin.LeftBottom => new(0, 1, 0, -1, 0, w, 0, 0, 1),
        _ => SKMatrix.CreateIdentity()
    };
}
