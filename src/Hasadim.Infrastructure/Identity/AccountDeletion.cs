using Dapper;
using Hasadim.Infrastructure.Database;
using Hasadim.Infrastructure.Repositories;

namespace Hasadim.Infrastructure.Identity;

// Hesap silme: kişisel bilgiler kalıcı olarak temizlenir. Kullanıcı satırı
// anonim olarak kalır; böylece karşı tarafın mesaj ve teklif geçmişi bozulmaz.
// Silinen hesapla tekrar giriş yapılamaz (e-posta, şifre, telefon ve bağlı
// Google/Apple hesapları kaldırılır; güvenlik damgası yenilenir).
public sealed record DeletedFiles(IReadOnlyList<string> Profile, IReadOnlyList<string> ListingUrls, IReadOnlyList<string> Documents);

public class AccountDeletion(SqlConnectionFactory factory)
{
    // Silinen profil/kapak dosya adlarını ve ilan fotoğrafı adreslerini döndürür (dosyaları çağıran siler).
    public async Task<DeletedFiles> Delete(Guid user, CancellationToken ct)
    {
        await using var c = await factory.Open(ct);
        using var tx = c.BeginTransaction();
        var files = (await c.QueryAsync<(string? Photo, string? Cover)>(new CommandDefinition(
            "SELECT PhotoFile, CoverFile FROM dbo.UserProfiles WHERE UserId = @user;", new { user }, tx, cancellationToken: ct)))
            .SelectMany(x => new[] { x.Photo, x.Cover }).OfType<string>().ToList();
        var listingUrls = (await c.QueryAsync<string>(new CommandDefinition(
            ListingPhotoCleanup.Sql("l.OwnerId = @user"), new { user }, tx, cancellationToken: ct, commandTimeout: 60))).ToList();
        var documents = (await c.QueryAsync<string>(new CommandDefinition(
            "SELECT FileName FROM dbo.Verifications WHERE UserId = @user AND FileName IS NOT NULL;", new { user }, tx, cancellationToken: ct))).ToList();
        var anonymous = "silinmis-" + user.ToString("N");
        await c.ExecuteAsync(new CommandDefinition("""
            UPDATE dbo.Offers SET Status = 3, RespondedAt = SYSUTCDATETIME() WHERE Status IN (0, 4) AND (BuyerId = @user OR SellerId = @user);
            UPDATE dbo.TradeRequests SET Status = 2 WHERE OwnerId = @user AND Status = 0;
            UPDATE b SET Status = 2, RespondedAt = SYSUTCDATETIME() FROM dbo.TradeBids b JOIN dbo.TradeRequests r ON r.Id = b.RequestId WHERE r.OwnerId = @user AND b.Status = 0;
            UPDATE dbo.TradeRequests SET Aciklama = N'' WHERE OwnerId = @user;
            -- Açık artırmada önde olan üye silinirse sıradaki en yüksek teklif öne geçer.
            DECLARE @led TABLE(RequestId uniqueidentifier);
            UPDATE b SET Status = 3, RespondedAt = SYSUTCDATETIME() OUTPUT inserted.RequestId INTO @led FROM dbo.TradeBids b WHERE b.BidderId = @user AND b.Status = 0;
            UPDATE b SET Status = 0, RespondedAt = NULL FROM dbo.TradeBids b
            WHERE b.Id IN (SELECT (SELECT TOP (1) t.Id FROM dbo.TradeBids t WHERE t.RequestId = l.RequestId AND t.Status = 4 AND t.BidderId <> @user ORDER BY t.Amount DESC) FROM @led l);
            UPDATE dbo.TradeBids SET Note = NULL WHERE BidderId = @user;
            UPDATE dbo.Reviews SET Comment = NULL WHERE AuthorId = @user;
            DELETE dbo.Reviews WHERE TargetId = @user;
            DELETE dbo.Verifications WHERE UserId = @user;
            DELETE dbo.PushTokens WHERE UserId = @user;
            DELETE dbo.Favorites WHERE UserId = @user;
            DELETE dbo.SavedSearches WHERE UserId = @user;
            DELETE dbo.Notifications WHERE UserId = @user;
            DELETE dbo.UserBlocks WHERE BlockerId = @user OR BlockedId = @user;
            DELETE dbo.UserSettings WHERE UserId = @user;
            DELETE dbo.UserLogins WHERE UserId = @user;
            DELETE dbo.UserSessions WHERE UserId = @user;
            DELETE dbo.QrLogins WHERE UserId = @user;
            DELETE dbo.Feedback WHERE UserId = @user;
            DELETE dbo.UserSuspensions WHERE UserId = @user;
            DELETE dbo.LoginEvents WHERE UserId = @user;
            DELETE dbo.PhoneChallenges WHERE UserId = @user;
            DELETE dbo.RecoveryCodes WHERE UserId = @user;
            DELETE dbo.UserRoles WHERE UserId = @user;
            UPDATE dbo.UserProfiles
            SET BusinessName = N'', City = N'', District = N'', About = N'', Phone = N'', ShowPhone = 0, PhotoFile = NULL, CoverFile = NULL
            WHERE UserId = @user;
            UPDATE dbo.Users
            SET UserName = @anonymous, NormalizedUserName = UPPER(@anonymous),
                Email = @email, NormalizedEmail = UPPER(@email), EmailConfirmed = 0,
                PasswordHash = NULL, SecurityStamp = CONVERT(nvarchar(64), NEWID()), ConcurrencyStamp = CONVERT(nvarchar(64), NEWID()),
                PhoneNumber = NULL, PhoneNumberConfirmed = 0, TwoFactorEnabled = 0, AuthenticatorKey = NULL,
                LockoutEnabled = 1, LockoutEnd = '9999-12-31T00:00:00+00:00', AccessFailedCount = 0,
                DisplayName = N'Silinmiş üye', DeletedAt = SYSUTCDATETIME()
            WHERE Id = @user AND DeletedAt IS NULL;
            """, new { user, anonymous, email = anonymous + "@silindi.invalid" }, tx, cancellationToken: ct, commandTimeout: 60));
        tx.Commit();
        return new(files, listingUrls, documents);
    }
}
