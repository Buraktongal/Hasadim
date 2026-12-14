using Hasadim.Api.Media;
using Hasadim.Application;
using SkiaSharp;

static class PhotoTests
{
    public static void Run(Action<bool, string> check)
    {
        // 2000x1000; sol yarı kırmızı, sağ yarı mavi. EXIF: yön 6 (saat yönünde 90°) ve GPS bölümü.
        using var surface = SKSurface.Create(new SKImageInfo(2000, 1000));
        surface.Canvas.Clear(SKColors.Red);
        using (var paint = new SKPaint { Color = SKColors.Blue }) surface.Canvas.DrawRect(1000, 0, 1000, 1000, paint);
        using var image = surface.Snapshot();
        using var jpeg = image.Encode(SKEncodedImageFormat.Jpeg, 95);
        var source = WithExif(jpeg.ToArray());
        check(Contains(source, "Exif"u8), "Test fotoğrafı EXIF/GPS içerir");
        var clean = PhotoProcessor.Clean(source);
        check(!Contains(clean, "Exif"u8), "Kaydedilen fotoğrafta EXIF/GPS bilgisi kalmaz");
        using var result = SKBitmap.Decode(clean);
        check(result.Width == 800 && result.Height == 1600, "Fotoğraf yönü uygulanır ve uzun kenar 1600 piksele iner");
        var top = result.GetPixel(400, 200); var bottom = result.GetPixel(400, 1400);
        check(top.Red > 200 && top.Blue < 60 && bottom.Blue > 200 && bottom.Red < 60, "Döndürülen fotoğrafın içeriği doğru yerde");

        using var small = SKSurface.Create(new SKImageInfo(40, 30));
        small.Canvas.Clear(SKColors.Transparent);
        using var smallImage = small.Snapshot();
        foreach (var format in new[] { SKEncodedImageFormat.Png, SKEncodedImageFormat.Webp })
        {
            using var encoded = smallImage.Encode(format, 90);
            using var converted = SKBitmap.Decode(PhotoProcessor.Clean(encoded.ToArray()));
            check(converted.Width == 40 && converted.Height == 30 && converted.GetPixel(5, 5).Green > 250, format + " beyaz zeminli JPEG'e çevrilir, büyütülmez");
        }
        foreach (var bad in new[] { new byte[] { 255, 216, 255, 0, 1, 2, 3, 4, 5, 6, 7, 8 }, jpeg.ToArray()[..300], "<svg></svg>....."u8.ToArray() })
        {
            var status = 0;
            try { PhotoProcessor.Clean(bad); } catch (AppException e) { status = e.Status; }
            check(status == 400, "Bozuk veya sahte fotoğraf 400 ile reddedilir");
        }
    }

    static bool Contains(byte[] data, ReadOnlySpan<byte> value) => data.AsSpan().IndexOf(value) >= 0;

    static byte[] WithExif(byte[] jpeg)
    {
        byte[] exif = [
            .. "Exif\0\0MM"u8, 0, 42, 0, 0, 0, 8,
            0, 2,
            0x01, 0x12, 0, 3, 0, 0, 0, 1, 0, 6, 0, 0,        // Orientation = 6
            0x88, 0x25, 0, 4, 0, 0, 0, 1, 0, 0, 0, 38,       // GPS IFD
            0, 0, 0, 0,
            0, 1, 0, 1, 0, 2, 0, 0, 0, 2, (byte)'N', 0, 0, 0, 0, 0, 0, 0];
        var length = exif.Length + 2;
        return [jpeg[0], jpeg[1], 0xFF, 0xE1, (byte)(length >> 8), (byte)length, .. exif, .. jpeg[2..]];
    }
}
