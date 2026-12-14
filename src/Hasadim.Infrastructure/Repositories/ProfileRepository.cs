using Dapper;
using Hasadim.Application;
using Hasadim.Core;
using Hasadim.Infrastructure.Database;
namespace Hasadim.Infrastructure.Repositories;
public class ProfileRepository(SqlConnectionFactory factory):IProfileRepository
{
 public async Task<SellerProfile?> Find(Guid id,CancellationToken ct){await using var c=await factory.Open(ct);return await c.QuerySingleOrDefaultAsync<SellerProfile>(new CommandDefinition("SELECT p.*,u.DisplayName,u.Email,u.EmailConfirmed,u.CreatedAt,CAST(CASE WHEN u.PhoneNumberConfirmed=1 AND LEN(p.Phone)>0 AND p.Phone=u.PhoneNumber THEN 1 ELSE 0 END AS bit) AS PhoneVerified,CAST(CASE WHEN EXISTS(SELECT 1 FROM dbo.VerifiedUsers v WHERE v.UserId=u.Id) THEN 1 ELSE 0 END AS bit) AS Verified,(SELECT g.Rating FROM dbo.UserRatings g WHERE g.UserId=u.Id) AS Rating,COALESCE((SELECT g.ReviewCount FROM dbo.UserRatings g WHERE g.UserId=u.Id),0) AS ReviewCount,(SELECT COUNT(*) FROM dbo.Listings l WHERE l.OwnerId=u.Id AND l.Active=1 AND l.Hidden=0 AND l.IsDeleted=0 AND l.Status=4 AND (l.ExpiresAt IS NULL OR l.ExpiresAt>SYSUTCDATETIME())) AS ActiveListingCount FROM dbo.UserProfiles p JOIN dbo.Users u ON u.Id=p.UserId WHERE p.UserId=@id",new{id},cancellationToken:ct));}
 public async Task<bool> Update(Guid id,ProfileRequest r,CancellationToken ct)
 {
  await using var c=await factory.Open(ct);using var tx=c.BeginTransaction();
  var p=new{id,displayName=r.DisplayName.Trim(),r.AccountType,r.Activity,business=r.AccountType=="Business"?(r.BusinessName??"").Trim():"",city=r.City.Trim(),district=r.District.Trim(),about=(r.About??"").Trim(),phone=PhoneNumbers.Normalize(r.Phone)??(r.Phone??"").Trim(),normalized=PhoneNumbers.Normalize(r.Phone),r.ShowPhone,r.Version,stamp=Guid.NewGuid().ToString("N")};
  // Consistent lock order with Identity: Users, then profile.
  await c.ExecuteAsync(new CommandDefinition("SELECT Id FROM dbo.Users WITH(UPDLOCK) WHERE Id=@id",new{id},tx,cancellationToken:ct));
  var changed=await c.ExecuteAsync(new CommandDefinition("UPDATE dbo.UserProfiles SET AccountType=@AccountType,Activity=@Activity,BusinessName=@business,City=@city,District=@district,About=@about,Phone=@phone,ShowPhone=@ShowPhone WHERE UserId=@id AND Version=@Version",p,tx,cancellationToken:ct));
  if(changed!=1){tx.Rollback();return false;}
  await c.ExecuteAsync(new CommandDefinition("UPDATE dbo.Users SET DisplayName=@displayName,ConcurrencyStamp=@stamp,"+
   // Numara değişirse doğrulama düşer; doğrulanmış eski numarayla giriş yapılamaz.
   "PhoneNumberConfirmed=CASE WHEN PhoneNumber=@normalized THEN PhoneNumberConfirmed ELSE 0 END,"+
   "PhoneNumber=CASE WHEN PhoneNumber=@normalized THEN PhoneNumber ELSE @normalized END WHERE Id=@id",p,tx,cancellationToken:ct));tx.Commit();return true;
 }
 public async Task<string?> SetPhoto(Guid id,string? name,CancellationToken ct){await using var c=await factory.Open(ct);var old=await c.QueryAsync<string?>(new CommandDefinition("UPDATE dbo.UserProfiles SET PhotoFile=@name,PhotoX=50,PhotoY=50,PhotoZoom=100 OUTPUT deleted.PhotoFile WHERE UserId=@id",new{id,name},cancellationToken:ct));return old.SingleOrDefault();}
 public async Task<string?> SetCover(Guid id,string? name,CancellationToken ct){await using var c=await factory.Open(ct);var old=await c.QueryAsync<string?>(new CommandDefinition("UPDATE dbo.UserProfiles SET CoverFile=@name,CoverX=50,CoverY=50,CoverZoom=100 OUTPUT deleted.CoverFile WHERE UserId=@id",new{id,name},cancellationToken:ct));return old.SingleOrDefault();}
 // Sütun adı sabit iki seçenekten seçilir (kullanıcı girdisi SQL'e eklenmez).
 public async Task SetFrame(Guid id,string target,int x,int y,int zoom,CancellationToken ct)
 {
  var sql=target=="cover"?"UPDATE dbo.UserProfiles SET CoverX=@x,CoverY=@y,CoverZoom=@zoom WHERE UserId=@id":"UPDATE dbo.UserProfiles SET PhotoX=@x,PhotoY=@y,PhotoZoom=@zoom WHERE UserId=@id";
  await using var c=await factory.Open(ct);await c.ExecuteAsync(new CommandDefinition(sql,new{id,x=(byte)x,y=(byte)y,zoom=(short)zoom},cancellationToken:ct));
 }
 // Satıcı arama: ad veya firma adında geçen, yayında ilanı olan kullanıcılar (arayanın engellediği kişiler hariç).
 // LIKE özel karakterleri (%, _, [) kaçışlanır; önce adı aranan kelimeyle başlayanlar, sonra ilan sayısı çok olanlar gelir.
 public async Task<IReadOnlyList<SellerSearchRow>> Search(string term,Guid? viewer,int take,CancellationToken ct)
 {
  var escaped=term.Replace("[","[[]").Replace("%","[%]").Replace("_","[_]");
  await using var c=await factory.Open(ct);
  var rows=await c.QueryAsync<SellerSearchRow>(new CommandDefinition("""
   SELECT TOP (@take) x.UserId,x.DisplayName,x.AccountType,x.BusinessName,x.City,x.District,x.Activity,x.PhotoFile,x.ActiveListingCount,x.EmailConfirmed
   FROM (
    SELECT p.UserId,u.DisplayName,p.AccountType,p.BusinessName,p.City,p.District,p.Activity,p.PhotoFile,u.EmailConfirmed,
     (SELECT COUNT(*) FROM dbo.Listings l WHERE l.OwnerId=u.Id AND l.Active=1 AND l.Hidden=0 AND l.IsDeleted=0 AND l.Status=4 AND (l.ExpiresAt IS NULL OR l.ExpiresAt>SYSUTCDATETIME())) AS ActiveListingCount,
     CASE WHEN u.DisplayName LIKE @prefix OR (p.AccountType='Business' AND p.BusinessName LIKE @prefix) THEN 0 ELSE 1 END AS Rank
    FROM dbo.UserProfiles p JOIN dbo.Users u ON u.Id=p.UserId
    WHERE (u.DisplayName LIKE @contains OR (p.AccountType='Business' AND p.BusinessName LIKE @contains))
      AND (@viewer IS NULL OR NOT EXISTS(SELECT 1 FROM dbo.UserBlocks b WHERE b.BlockerId=@viewer AND b.BlockedId=u.Id))
   ) x
   WHERE x.ActiveListingCount>0
   ORDER BY x.Rank, x.ActiveListingCount DESC, x.DisplayName
   """,new{take,viewer,prefix=escaped+"%",contains="%"+escaped+"%"},cancellationToken:ct));
  return rows.ToList();
 }
}
