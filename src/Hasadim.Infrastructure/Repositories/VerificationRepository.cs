using Dapper;
using Hasadim.Application;
using Hasadim.Infrastructure.Database;
using Microsoft.Data.SqlClient;

namespace Hasadim.Infrastructure.Repositories;

public class VerificationView
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public string DisplayName { get; set; } = "";
    public string BusinessName { get; set; } = "";
    public string Kind { get; set; } = "";
    public byte Status { get; set; }
    public string? Note { get; set; }
    public DateTime CreatedAt { get; set; }
}

// Belgeyle doğrulama: üye belge yükler, yönetici karar verir. Belge adı karar anında silinir ve çağırana döner.
public class VerificationRepository(SqlConnectionFactory factory)
{
    private const string Columns = "v.Id, v.UserId, u.DisplayName, p.BusinessName, v.Kind, v.Status, v.Note, v.CreatedAt FROM dbo.Verifications v JOIN dbo.Users u ON u.Id = v.UserId JOIN dbo.UserProfiles p ON p.UserId = v.UserId";

    public async Task<(bool Verified, VerificationView? Last)> Mine(Guid user, CancellationToken ct)
    {
        await using var c = await factory.Open(ct);
        var verified = await c.ExecuteScalarAsync<int>(new CommandDefinition("SELECT COUNT(*) FROM dbo.VerifiedUsers WHERE UserId = @user;", new { user }, cancellationToken: ct)) > 0;
        var last = await c.QueryFirstOrDefaultAsync<VerificationView>(new CommandDefinition("SELECT TOP (1) " + Columns + " WHERE v.UserId = @user ORDER BY v.CreatedAt DESC;", new { user }, cancellationToken: ct));
        return (verified, last);
    }

    public async Task Add(Guid user, string kind, string file, CancellationToken ct)
    {
        await using var c = await factory.Open(ct);
        try
        {
            await c.ExecuteAsync(new CommandDefinition("""
                INSERT dbo.Verifications(Id, UserId, Kind, VerifiedName, FileName)
                SELECT NEWID(), u.Id, @kind, CONCAT(u.DisplayName, N'|', p.BusinessName), @file
                FROM dbo.Users u JOIN dbo.UserProfiles p ON p.UserId = u.Id WHERE u.Id = @user;
                """, new { user, kind, file }, cancellationToken: ct));
        }
        catch (SqlException e) when (e.Number is 2601 or 2627) { throw new AppException(409, "İncelenmeyi bekleyen bir belgen zaten var."); }
    }

    public async Task<IReadOnlyList<VerificationView>> Waiting(CancellationToken ct)
    {
        await using var c = await factory.Open(ct);
        return (await c.QueryAsync<VerificationView>(new CommandDefinition("SELECT TOP (100) " + Columns + " WHERE v.Status = 0 ORDER BY v.CreatedAt;", cancellationToken: ct))).ToList();
    }

    public async Task<string?> File(Guid id, CancellationToken ct)
    {
        await using var c = await factory.Open(ct);
        return await c.QuerySingleOrDefaultAsync<string?>(new CommandDefinition("SELECT FileName FROM dbo.Verifications WHERE Id = @id AND Status = 0;", new { id }, cancellationToken: ct));
    }

    // Belge yüklendikten sonra ad değiştiyse onay yeni ada geçmez (VerifiedUsers görünümü adı karşılaştırır).
    public async Task<(Guid UserId, string? File)?> Decide(Guid id, bool approve, string? note, Guid admin, CancellationToken ct)
    {
        await using var c = await factory.Open(ct);
        var rows = (await c.QueryAsync<(Guid, string?)>(new CommandDefinition("""
            DECLARE @out TABLE(UserId uniqueidentifier, FileName nvarchar(100));
            UPDATE dbo.Verifications SET Status = @status, Note = @note, FileName = NULL, DecidedAt = SYSUTCDATETIME(), DecidedBy = @admin
            OUTPUT inserted.UserId, deleted.FileName INTO @out WHERE Id = @id AND Status = 0;
            SELECT UserId, FileName FROM @out;
            """, new { id, status = (byte)(approve ? 1 : 2), note, admin }, cancellationToken: ct))).ToList();
        return rows.Count == 0 ? null : rows[0];
    }

    public async Task<bool> Revoke(Guid user, Guid admin, CancellationToken ct)
    {
        await using var c = await factory.Open(ct);
        return await c.ExecuteAsync(new CommandDefinition("UPDATE dbo.Verifications SET Status = 3, DecidedAt = SYSUTCDATETIME(), DecidedBy = @admin WHERE UserId = @user AND Status = 1;", new { user, admin }, cancellationToken: ct)) > 0;
    }
}
