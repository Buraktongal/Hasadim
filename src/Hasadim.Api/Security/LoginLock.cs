using Hasadim.Infrastructure.Identity;

namespace Hasadim.Api.Security;

// 5 hatalı şifreden sonraki geçici kilit: ekranda geri sayım için kalan süre ve hesap sahibine uyarı e-postası.
public static class LoginLock
{
    public static object Reply(AppUser u) => new
    {
        mesaj = "Çok fazla hatalı deneme yapıldı. Süre dolunca tekrar dene veya şifreni yenile.",
        code = "locked",
        retryAfterSeconds = Math.Max(1, (int)Math.Ceiling(((u.LockoutEnd ?? DateTimeOffset.UtcNow) - DateTimeOffset.UtcNow).TotalSeconds))
    };

    // E-posta girişi bekletmez ve gönderilemezse giriş yanıtını değiştirmez.
    public static void Mail(AccountMail mail, AppUser u, ILogger logger)
    {
        if (!mail.Enabled || !u.EmailConfirmed || string.IsNullOrWhiteSpace(u.Email)) return;
        var address = u.Email;
        _ = Task.Run(async () =>
        {
            try
            {
                await mail.Send(address, "Hasadım: hesabın geçici olarak kilitlendi",
                    "Hesabına 5 kez hatalı şifreyle giriş denendi, bu yüzden girişi 15 dakika kapattık.\n\n" +
                    "Deneyen sen değilsen giriş sayfasındaki “Şifremi unuttum” bölümünden yeni bir şifre belirle.", CancellationToken.None);
            }
            catch (Exception e) { logger.LogWarning(e, "Kilit uyarısı e-postası gönderilemedi."); }
        });
    }
}
