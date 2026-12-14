using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Hasadim.Application;
using Hasadim.Api.Media;
using Hasadim.Api.Security;
using Hasadim.DependencyInjection;
using Hasadim.Infrastructure.Database;
using Hasadim.Infrastructure.Identity;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using System.Threading.RateLimiting;
var hostArgs = args.Where(x => x != "--migrate" && x != "--bootstrap-admin" && x != "--seed-demo").ToArray();
var builder = WebApplication.CreateBuilder(hostArgs);
const bool confirm = true;
builder.Services.AddHasadim(confirm);
builder.Services.AddHttpContextAccessor(); builder.Services.AddScoped<ICurrentUser, CurrentUser>(); builder.Services.AddScoped<AccountMail>(); builder.Services.AddScoped<RegistrationStore>(); builder.Services.AddSingleton<ISmsSender, SmsSender>();
var keys = Hasadim.Api.Hosting.StoragePaths.Folder(builder.Configuration, builder.Environment, "keys");
builder.Services.AddDataProtection().SetApplicationName("Hasadim.Api.v2").PersistKeysToFileSystem(new DirectoryInfo(keys));
builder.Services.ConfigureApplicationCookie(o =>
{
    o.Cookie.Name = "__Host-Hasadim"; o.Cookie.Path = "/"; o.Cookie.HttpOnly = true; o.Cookie.SecurePolicy = CookieSecurePolicy.Always; o.Cookie.SameSite = SameSiteMode.Lax;
    o.ExpireTimeSpan = TimeSpan.FromMinutes(30); o.SlidingExpiration = true;
    o.Events.OnRedirectToLogin = c => { c.Response.StatusCode = 401; return Task.CompletedTask; };
    o.Events.OnRedirectToAccessDenied = c => { c.Response.StatusCode = 403; return Task.CompletedTask; };
    // Oturum takibi: her girişte bir oturum kaydı açılır (kimliği çerez özelliklerinde saklanır).
    // Kullanıcı Hesap güvenliği sayfasından bir oturumu kapatınca o cihazın çerezi bir sonraki istekte reddedilir.
    o.Events.OnSigningIn = async c =>
    {
        if (c.Properties.Items.ContainsKey(SessionCookie.Key)) return; // oturum yenilemesi, yeni giriş değil
        if (!Guid.TryParse(c.Principal?.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)) return;
        var store = c.HttpContext.RequestServices.GetRequiredService<SessionStore>();
        var id = await store.Start(userId, c.Principal!.FindFirstValue("amr"), c.HttpContext.Request.Headers.UserAgent.ToString(), CancellationToken.None);
        c.Properties.Items[SessionCookie.Key] = id.ToString();
    };
    var stampCheck = o.Events.OnValidatePrincipal;
    o.Events.OnValidatePrincipal = async c =>
    {
        if (stampCheck is not null) await stampCheck(c);
        if (c.Principal is null || SessionCookie.Id(c.Properties) is not Guid sid) return;
        var store = c.HttpContext.RequestServices.GetRequiredService<SessionStore>();
        if (!await store.Touch(sid, c.HttpContext.RequestAborted))
        {
            c.RejectPrincipal();
            await c.HttpContext.SignOutAsync(IdentityConstants.ApplicationScheme);
        }
    };
    o.Events.OnSigningOut = async c =>
    {
        try
        {
            var current = await c.HttpContext.AuthenticateAsync(IdentityConstants.ApplicationScheme);
            if (SessionCookie.Id(current.Properties) is Guid sid)
                await c.HttpContext.RequestServices.GetRequiredService<SessionStore>().End(sid, CancellationToken.None);
        }
        catch (Exception) { /* Çıkış her durumda tamamlanır. */ }
    };
});
builder.Services.Configure<Microsoft.AspNetCore.Authentication.Cookies.CookieAuthenticationOptions>(IdentityConstants.TwoFactorUserIdScheme, o => { o.Cookie.HttpOnly = true; o.Cookie.SecurePolicy = CookieSecurePolicy.Always; o.Cookie.SameSite = SameSiteMode.Strict; o.ExpireTimeSpan = TimeSpan.FromMinutes(5); });
// Kimlik doğrulama: Bearer başlığı olan istekler mobil anahtar şemasına, diğerleri çereze gider.
builder.Services.AddAuthentication(o =>
{
    o.DefaultScheme = MobileTokenHandler.PolicyScheme;
    o.DefaultAuthenticateScheme = MobileTokenHandler.PolicyScheme;
    o.DefaultChallengeScheme = MobileTokenHandler.PolicyScheme;
    o.DefaultForbidScheme = MobileTokenHandler.PolicyScheme;
})
.AddScheme<AuthenticationSchemeOptions, MobileTokenHandler>(MobileTokenHandler.Scheme, null)
.AddPolicyScheme(MobileTokenHandler.PolicyScheme, "Hasadım", o =>
    o.ForwardDefaultSelector = c => MobileTokenHandler.HasBearer(c.Request) ? MobileTokenHandler.Scheme : IdentityConstants.ApplicationScheme);
builder.Services.AddAntiforgery(o => { o.HeaderName = "X-CSRF-TOKEN"; o.Cookie.SecurePolicy = CookieSecurePolicy.Always; o.Cookie.SameSite = SameSiteMode.Strict; });
builder.Services.AddControllers(o => o.Filters.Add<CsrfFilter>());
builder.Services.Configure<ForwardedHeadersOptions>(o => o.ForwardedHeaders = ForwardedHeaders.XForwardedFor);
builder.Services.AddHttpClient("expo", c => c.Timeout = TimeSpan.FromSeconds(15));
builder.Services.AddHttpClient("hal", c => c.Timeout = TimeSpan.FromSeconds(30));
builder.Services.AddHostedService<Hasadim.Api.Hosting.TradeWorker>();
builder.Services.AddHostedService<Hasadim.Api.Hosting.MarketPriceWorker>();
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = 429;
    o.AddPolicy("auth", c => RateLimitPartition.GetFixedWindowLimiter(c.Connection.RemoteIpAddress?.ToString() ?? "unknown", _ => new FixedWindowRateLimiterOptions { PermitLimit = 30, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    // Her sayfanın okuduğu oturum bilgisi: giriş denemesi sayılmaz, yalnızca genel sınıra tabidir.
    o.AddPolicy("read", _ => RateLimitPartition.GetNoLimiter("read"));
    // Yönetim API: kullanıcı başına dakikada 120 istek (toplu veri çekmeyi sınırlar).
    // QR girişi: tarayıcı 2 dakika boyunca ~2 saniyede bir sorar.
    o.AddPolicy("qr", c => RateLimitPartition.GetFixedWindowLimiter(c.Connection.RemoteIpAddress?.ToString() ?? "unknown", _ => new FixedWindowRateLimiterOptions { PermitLimit = 120, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    o.AddPolicy("admin", c => RateLimitPartition.GetFixedWindowLimiter(c.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? c.Connection.RemoteIpAddress?.ToString() ?? "unknown", _ => new FixedWindowRateLimiterOptions { PermitLimit = 120, Window = TimeSpan.FromMinutes(1) }));
    // Fotoğraflar ayrı sayılır: tek sayfada onlarcası yüklenir, mobil operatörlerde de bir IP'yi çok kişi paylaşır.
    o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(c => PhotoRequests.IsPhoto(c.Request)
        ? RateLimitPartition.GetFixedWindowLimiter("photo:" + (c.Connection.RemoteIpAddress?.ToString() ?? "unknown"), _ => new FixedWindowRateLimiterOptions { PermitLimit = 1500, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 })
        : RateLimitPartition.GetFixedWindowLimiter(c.Connection.RemoteIpAddress?.ToString() ?? "unknown", _ => new FixedWindowRateLimiterOptions { PermitLimit = 180, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
});
var app = builder.Build();
if (!app.Environment.IsDevelopment() && !args.Contains("--migrate") && !args.Contains("--bootstrap-admin") && string.IsNullOrWhiteSpace(builder.Configuration["Mail:Host"])) throw new InvalidOperationException("Production için SMTP ve e-posta doğrulaması gereklidir.");
if (args.Contains("--migrate"))
{
    using var scope = app.Services.CreateScope(); await scope.ServiceProvider.GetRequiredService<MigrationRunner>().Run(app.Environment.IsDevelopment()); Console.WriteLine("Migration tamamlandı."); return;
}
if (app.Environment.IsDevelopment() || args.Contains("--bootstrap-admin"))
{
    using var scope = app.Services.CreateScope(); if (app.Environment.IsDevelopment()) await scope.ServiceProvider.GetRequiredService<MigrationRunner>().Run(true);
    var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>(); if (!await roles.RoleExistsAsync("Admin")) { var rr = await roles.CreateAsync(new IdentityRole<Guid> { Id = Guid.NewGuid(), Name = "Admin" }); if (!rr.Succeeded) throw new InvalidOperationException("Rol oluşturulamadı."); }
    var email = builder.Configuration["BootstrapAdmin:Email"]; var password = builder.Configuration["BootstrapAdmin:Password"];
    if (args.Contains("--bootstrap-admin") && (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))) throw new InvalidOperationException("BootstrapAdmin ayarları gerekli.");
    if (!string.IsNullOrWhiteSpace(email) && !string.IsNullOrWhiteSpace(password))
    {
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>(); var u = await users.FindByEmailAsync(email);
        if (u is null) { u = new AppUser { UserName = email, Email = email, DisplayName = "Hasadım Yönetim", EmailConfirmed = true }; var r = await users.CreateAsync(u, password); if (!r.Succeeded) throw new InvalidOperationException(string.Join(";", r.Errors.Select(x => x.Description))); var rr = await users.AddToRoleAsync(u, "Admin"); if (!rr.Succeeded) throw new InvalidOperationException("Yönetici rolü atanamadı."); }
        else if (!await users.IsInRoleAsync(u, "Admin")) throw new InvalidOperationException("Yönetici için kullanılmamış bir e-posta seçin.");
    }
}
if (args.Contains("--bootstrap-admin")) { Console.WriteLine("Yönetici hesabı hazır."); return; }
// Geliştirme ortamı için demo verisi: tüm kullanıcı ve ilanları siler, 6 hesap, 100 ilan (6 kategori), örnek teklif ve kayıtlı arama oluşturur.
if (args.Contains("--seed-demo"))
{
    if (!app.Environment.IsDevelopment()) throw new InvalidOperationException("Demo verisi yalnızca Development ortamında yüklenebilir.");
    using var scope = app.Services.CreateScope();
    await Hasadim.Api.Development.DemoSeeder.Run(scope.ServiceProvider, app.Environment.ContentRootPath, Hasadim.Api.Hosting.StoragePaths.Root(app.Configuration, app.Environment), CancellationToken.None);
    Console.WriteLine("Demo verisi yüklendi: 100 ilan (75 meyve, 25 tahıl/yem/bal/kuruyemiş/arazi), örnek teklif ve kayıtlı aramalar.");
    Console.WriteLine("Hesaplar (e-posta / şifre):");
    foreach (var a in Hasadim.Api.Development.DemoSeeder.Accounts)
        Console.WriteLine($"  {(a.IsAdmin ? "Yönetici" : "Kullanıcı"),-9} {a.Email,-24} {a.Password}");
    return;
}
app.UseForwardedHeaders();
app.UseExceptionHandler(handler => handler.Run(async c =>
{
    var error = c.Features.Get<Microsoft.AspNetCore.Diagnostics.IExceptionHandlerFeature>()?.Error;
    c.Response.StatusCode = error is AppException a ? a.Status : 500;
    await c.Response.WriteAsJsonAsync(new { mesaj = error is AppException e ? e.Message : "İşlem tamamlanamadı. Sunucu kayıtlarını kontrol edin." });
}));
if (!app.Environment.IsDevelopment()) app.UseHsts();
// Yayında API, web sitesiyle aynı sunucuda yalnızca 127.0.0.1 üzerinden (http) dinleyebilir; dışarıya açık değildir.
// O iç bağlantıda https'e yönlendirme yapılmaz. Dışarıdan gelen her istek https'e yönlendirilir.
app.UseWhen(c => c.Request.IsHttps || c.Connection.LocalIpAddress is not { } local || !System.Net.IPAddress.IsLoopback(local), b => b.UseHttpsRedirection());
app.Use(async (c, next) => { c.Response.Headers["Cache-Control"] = "no-store"; c.Response.Headers["X-Content-Type-Options"] = "nosniff"; await next(); });
app.UseRouting(); app.UseAuthentication(); app.UseAuthorization(); app.UseRateLimiter(); app.MapControllers();
app.MapGet("/api/csrf", (IAntiforgery a, HttpContext c) => Results.Ok(new { token = a.GetAndStoreTokens(c).RequestToken }));
app.MapGet("/api/health", () => Results.Ok(new { status = "ok" })); app.Run();
