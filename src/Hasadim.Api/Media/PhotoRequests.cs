using System.Text.RegularExpressions;

namespace Hasadim.Api.Media;

public static partial class PhotoRequests
{
    [GeneratedRegex("^/api/(?:meyve-ilanlari/[0-9a-f-]{36}/photos?(?:/[0-9a-f-]{36})?|profiles/[0-9a-f-]{36}/(?:photo|cover))$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PhotoPath();

    /// <summary>Yalnızca fotoğraf okuma istekleri; yükleme ve silme genel sınıra tabidir.</summary>
    public static bool IsPhoto(HttpRequest request) =>
        HttpMethods.IsGet(request.Method) && PhotoPath().IsMatch(request.Path.Value ?? "");
}
