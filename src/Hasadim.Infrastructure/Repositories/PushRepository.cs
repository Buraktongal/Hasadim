using Dapper;
using Hasadim.Application;
using Hasadim.Infrastructure.Database;

namespace Hasadim.Infrastructure.Repositories;

public record PushItem(string Token, string Title, string Body, string? Link);

public class PushRepository(SqlConnectionFactory factory)
{
    // Telefon el değiştirirse anahtar yeni hesaba geçer. Bir hesapta en fazla 10 cihaz tutulur.
    public async Task Register(Guid user, string token, CancellationToken ct)
    {
        await using var c = await factory.Open(ct);
        using var tx = c.BeginTransaction(System.Data.IsolationLevel.Serializable);
        await c.ExecuteAsync(new CommandDefinition("""
            DELETE dbo.PushTokens WHERE Token = @token;
            INSERT dbo.PushTokens(Token, UserId) VALUES(@token, @user);
            DELETE dbo.PushTokens WHERE UserId = @user AND Token NOT IN (SELECT TOP (10) Token FROM dbo.PushTokens WHERE UserId = @user ORDER BY CreatedAt DESC);
            """, new { user, token }, tx, cancellationToken: ct));
        tx.Commit();
    }

    public async Task Remove(Guid? user, string token, CancellationToken ct)
    {
        await using var c = await factory.Open(ct);
        await c.ExecuteAsync(new CommandDefinition("DELETE dbo.PushTokens WHERE Token = @token AND (@user IS NULL OR UserId = @user);", new { user, token }, cancellationToken: ct));
    }

    // Son bir saatte eklenmiş, okunmamış ve cihazı olan bildirimleri işaretleyip alır. İşaretleme atomiktir:
    // birden çok sunucu çalışsa da aynı bildirim iki kez gönderilmez.
    public async Task<IReadOnlyList<PushItem>> Claim(CancellationToken ct)
    {
        await using var c = await factory.Open(ct);
        return (await c.QueryAsync<PushItem>(new CommandDefinition("""
            DECLARE @out TABLE(UserId uniqueidentifier, Kind nvarchar(30), Title nvarchar(150), Body nvarchar(400), Link nvarchar(300));
            UPDATE TOP (50) n SET PushedAt = SYSUTCDATETIME()
            OUTPUT inserted.UserId, inserted.Kind, inserted.Title, inserted.Body, inserted.Link INTO @out
            FROM dbo.Notifications n
            WHERE n.PushedAt IS NULL AND n.ReadAt IS NULL AND n.CreatedAt > DATEADD(hour, -1, SYSUTCDATETIME())
              AND EXISTS(SELECT 1 FROM dbo.PushTokens t WHERE t.UserId = n.UserId);
            -- Özel mesajın içeriği üçüncü taraf bildirim sunucularına gönderilmez.
            SELECT t.Token, o.Title, CASE WHEN o.Kind = @message THEN N'Okumak için uygulamayı aç.' ELSE o.Body END AS Body, o.Link
            FROM @out o JOIN dbo.PushTokens t ON t.UserId = o.UserId;
            """, new { message = NotificationKinds.Message }, cancellationToken: ct))).ToList();
    }
}
