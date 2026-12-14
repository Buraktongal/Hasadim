using Hasadim.Api.Media;
using Hasadim.Api.Security;
using System.Text.Json;
using Hasadim.Application;
using Hasadim.Core;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Hasadim.Api.Controllers;

[ApiController]
[Route("api/meyve-ilanlari")]
public class ListingsController(
    MarketplaceService service,
    IWebHostEnvironment env,
    IConfiguration config) : ControllerBase
{
    private const long MaxPhotoSize = 5_000_000;
    private const long MaxUploadSize = 52_000_000;

    private static readonly JsonSerializerOptions JsonOptions =
        new(JsonSerializerDefaults.Web);

    private string Folder =>
        Hasadim.Api.Hosting.StoragePaths.Folder(config, env, "photos");

    [HttpGet]
    public async Task<IActionResult> List(
        [FromQuery] ListingQuery query,
        CancellationToken ct)
    {
        return Ok(await service.Search(query, ct));
    }

    // Kategori menüsü için yayındaki ilan sayıları.
    [HttpGet("kategoriler")]
    public async Task<IActionResult> Categories(CancellationToken ct)
    {
        return Ok(await service.Categories(ct));
    }

    // Harita: il bazında ilan sayıları ve en yeni 500 ilanın konumu.
    [HttpGet("harita")]
    public async Task<IActionResult> Map([FromQuery] MapQuery query, CancellationToken ct)
    {
        return Ok(await service.Map(query, ct));
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Detail(
        Guid id,
        CancellationToken ct)
    {
        return Ok(await service.Detail(id, ct));
    }

    [HttpPost("{id:guid}/view")]
    public async Task<IActionResult> RecordView(Guid id, CancellationToken ct)
        => Ok(new { viewCount = await service.RecordView(id, ct) });

    // Fotoğrafsız eski oluşturma endpoint'i yayın yapamaz.
    [Authorize]
    [HttpPost]
    public IActionResult Create()
    {
        return BadRequest(new
        {
            mesaj =
                "İlan oluştururken en az bir fotoğraf ekleyin. " +
                "with-photos endpoint'ini kullanın."
        });
    }

    [Authorize]
    [HttpPost("with-photos")]
    [RequireHuman("listing")]
    [RequestSizeLimit(MaxUploadSize)]
    public async Task<IActionResult> CreateWithPhotos(
        [FromForm] string listing,
        [FromForm] List<IFormFile> files,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(listing))
        {
            return BadRequest(new
            {
                mesaj = "İlan bilgileri gerekli."
            });
        }

        ListingRequest? request;

        try
        {
            request = JsonSerializer.Deserialize<ListingRequest>(
                listing,
                JsonOptions
            );
        }
        catch (JsonException)
        {
            return BadRequest(new
            {
                mesaj = "İlan bilgileri geçerli JSON biçiminde değil."
            });
        }

        if (request is null)
        {
            return BadRequest(new
            {
                mesaj = "İlan bilgileri gerekli."
            });
        }

        if (!TryValidateModel(request))
        {
            return ValidationProblem(ModelState);
        }

        var names = await SaveFiles(files, ct);

        Guid id;

        try
        {
            var photoReferences = names
                .Select(name =>
                    "/api/meyve-ilanlari/photo-file/" + name)
                .ToArray();

            // Sunucu kontrollerinden geçen ilan ve fotoğraflar tek işlemde yayımlanır.
            id = await service.Create(request, ct, photoReferences);
        }
        catch
        {
            Cleanup(names);
            throw;
        }

        return CreatedAtAction(
            nameof(Detail),
            new { id },
            new
            {
                id,
                mesaj = "İlanın yayımlandı. 30 gün boyunca yayında kalacak."
            }
        );
    }

    [Authorize]
    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Update(
        Guid id,
        [FromBody] ListingRequest request,
        CancellationToken ct)
    {
        await service.Update(id, request, ct);

        return Ok(new
        {
            id,
            mesaj = "Değişikliklerin kaydedildi. İlanın mevcut yayın bitiş tarihi korundu."
        });
    }

    [Authorize]
    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(
        Guid id,
        CancellationToken ct)
    {
        // Kayıt silindikten sonra fotoğraf dosyaları da diskten kaldırılır.
        Cleanup((await service.Delete(id, ct)).Select(ExtractFileName));

        return NoContent();
    }

    // İlan sahibi: taslak veya düzeltme bekleyen ilanı gönderir.
    [Authorize]
    [HttpPost("{id:guid}/submit-review")]
    public async Task<IActionResult> SubmitForReview(
        Guid id,
        [FromBody] ListingWorkflowRequest request,
        CancellationToken ct)
    {
        await service.SubmitForReview(id, request, ct);

        return Ok(new
        {
            id,
            mesaj = "İlan yayımlandı. 30 gün boyunca yayında kalacak."
        });
    }

    [Authorize]
    [HttpPost("{id:guid}/sold")]
    public async Task<IActionResult> MarkAsSold(
        Guid id,
        [FromBody] ListingWorkflowRequest request,
        CancellationToken ct)
    {
        await service.MarkAsSold(id, request, ct);

        return Ok(new
        {
            id,
            mesaj = "İlan satıldı olarak işaretlendi."
        });
    }

    // Süresi dolan ilanı aynı bilgi ve fotoğraflarla 30 gün daha yayına alır.
    [Authorize]
    [HttpPost("{id:guid}/renew")]
    public async Task<IActionResult> Renew(
        Guid id,
        [FromBody] ListingWorkflowRequest request,
        CancellationToken ct)
    {
        await service.Renew(id, request, ct);

        return Ok(new
        {
            id,
            mesaj = "İlan yeniden yayımlandı. 30 gün boyunca yayında kalacak."
        });
    }

    [Authorize]
    [HttpPost("{id:guid}/favorite")]
    public async Task<IActionResult> Favorite(
        Guid id,
        CancellationToken ct)
    {
        await service.Favorite(id, true, ct);

        return Ok();
    }

    [Authorize]
    [HttpDelete("{id:guid}/favorite")]
    public async Task<IActionResult> Unfavorite(
        Guid id,
        CancellationToken ct)
    {
        await service.Favorite(id, false, ct);

        return NoContent();
    }

    [Authorize]
    [HttpPost("{id:guid}/report")]
    public async Task<IActionResult> Report(
        Guid id,
        [FromBody] ReportRequest request,
        CancellationToken ct)
    {
        await service.Report(id, request.Reason, ct);

        return Ok(new
        {
            mesaj = "Bildiriminiz alındı."
        });
    }

    [Authorize]
    [HttpPost("{id:guid}/photos")]
    [RequestSizeLimit(MaxUploadSize)]
    public async Task<IActionResult> Photos(
        Guid id,
        [FromForm] List<IFormFile> files,
        CancellationToken ct)
    {
        // Uygun olmayan ilanda dosyaları diske yazmadan reddet.
        // Yayındaki (süresi dolmamış) ilanlara da fotoğraf eklenebilir.
        await service.CheckEditable(id, ct);

        var names = await SaveFiles(files, ct);

        try
        {
            var photoReferences = names
                .Select(name =>
                    "/api/meyve-ilanlari/photo-file/" + name)
                .ToArray();

            // Application ve Repository durumu yeniden kontrol eder.
            await service.AddPhotos(id, photoReferences, ct);
        }
        catch
        {
            Cleanup(names);
            throw;
        }

        return Ok(new
        {
            id,
            mesaj = "Fotoğraflar eklendi."
        });
    }

    [Authorize]
    [HttpDelete("{id:guid}/photos/{photoId:guid}")]
    public async Task<IActionResult> RemovePhoto(
        Guid id,
        Guid photoId,
        CancellationToken ct)
    {
        var url = await service.RemovePhoto(id, photoId, ct);

        // Kayıt silindikten sonra dosya da kaldırılır.
        Cleanup([ExtractFileName(url)]);

        return Ok(new
        {
            id,
            mesaj = "Fotoğraf kaldırıldı."
        });
    }

    [Authorize]
    [HttpPost("{id:guid}/photos/{photoId:guid}/cover")]
    public async Task<IActionResult> SetCover(
        Guid id,
        Guid photoId,
        CancellationToken ct)
    {
        await service.SetCover(id, photoId, ct);

        return Ok(new
        {
            id,
            mesaj = "Kapak fotoğrafı güncellendi."
        });
    }

    [HttpGet("{id:guid}/photo")]
    public async Task<IActionResult> GetPhoto(
        Guid id,
        [FromQuery] string? file,
        CancellationToken ct)
    {
        // Taslak/gizli/süresi dolmuş ilan erişimini kontrol eder.
        var listing = await service.Detail(id, ct);

        string? url;

        if (file is null)
        {
            url = listing.Photos.FirstOrDefault()?.Url;
        }
        else
        {
            // Eski fotoğraf adresleriyle uyumluluk.
            url = listing.Photos
                .Select(photo => photo.Url)
                .FirstOrDefault(value =>
                    value.EndsWith(
                        "file=" + file,
                        StringComparison.Ordinal
                    ));
        }

        if (url is null)
        {
            return NotFound();
        }

        return ImageFile(ExtractFileName(url));
    }

    [HttpGet("{id:guid}/photos/{photoId:guid}")]
    public async Task<IActionResult> GetGalleryPhoto(
        Guid id,
        Guid photoId,
        CancellationToken ct)
    {
        var listing = await service.Detail(id, ct);

        var photo = listing.Photos.FirstOrDefault(
            item => item.Id == photoId
        );

        if (photo is null)
        {
            return NotFound();
        }

        return ImageFile(ExtractFileName(photo.Url));
    }

    internal static string ExtractFileName(string url)
    {
        return url.Split("file=").Last().Split('/').Last();
    }

    private IActionResult ImageFile(string name)
    {
        if (string.IsNullOrWhiteSpace(name) ||
            Path.GetFileName(name) != name ||
            name.Contains('/') ||
            name.Contains('\\'))
        {
            return NotFound();
        }

        var mime = Path.GetExtension(name).ToLowerInvariant() switch
        {
            ".jpg" => "image/jpeg",
            ".png" => "image/png",
            ".webp" => "image/webp",
            _ => null
        };

        if (mime is null)
        {
            return NotFound();
        }

        var path = Path.Combine(Folder, name);

        if (!System.IO.File.Exists(path))
        {
            return NotFound();
        }

        return PhysicalFile(path, mime);
    }

    private void Cleanup(IEnumerable<string> names) =>
        Hasadim.Api.Hosting.StoragePaths.DeleteFiles(Folder, names);

    private async Task<List<string>> SaveFiles(
        List<IFormFile> files,
        CancellationToken ct)
    {
        if (files.Count < 1 || files.Count > 10)
        {
            throw new AppException(
                400,
                "1–10 fotoğraf seçin."
            );
        }

        var names = new List<string>();

        try
        {
            foreach (var file in files)
            {
                if (file.Length < 12 || file.Length > MaxPhotoSize)
                {
                    throw new AppException(
                        400,
                        "Fotoğraf dosyası geçerli olmalı ve 5 MB'ı aşmamalıdır."
                    );
                }

                // Yeniden kodlanır: EXIF/GPS bilgisi kaydedilmez, büyük fotoğraf küçültülür.
                names.Add(await PhotoProcessor.Save(file, Folder, ct));
            }

            return names;
        }
        catch
        {
            Cleanup(names);
            throw;
        }
    }
}
