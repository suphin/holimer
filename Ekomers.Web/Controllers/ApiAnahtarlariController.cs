using System.Security.Cryptography;
using Ekomers.Data;
using Ekomers.Models.Entity;
using Ekomers.Models.ViewModels;
using Ekomers.Web.Infrastructure.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;

namespace Ekomers.Web.Controllers;

[Authorize(Roles = "Admin")]
public sealed class ApiAnahtarlariController : Controller
{
    private readonly ApplicationDbContext _context;

    public ApiAnahtarlariController(ApplicationDbContext context)
    {
        _context = context;
    }

    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        ViewBag.Modul = "SistemYonetimi";
        var now = DateTime.Now;
        var rows = await _context.ApiAccessTokens.AsNoTracking()
            .Where(x => x.IsDelete != true)
            .OrderByDescending(x => x.CreateDate)
            .Select(x => new ApiAccessTokenRowVM
            {
                Id = x.ID,
                Name = x.Name,
                TokenPrefix = x.TokenPrefix,
                Scope = x.Scope,
                CreatedAt = x.CreateDate ?? DateTime.MinValue,
                ExpiresAt = x.ExpiresAt,
                LastUsedAt = x.LastUsedAt,
                LastUsedIp = x.LastUsedIp,
                UseCount = x.UseCount,
                IsEnabled = x.IsActive == true && (!x.ExpiresAt.HasValue || x.ExpiresAt > now)
            })
            .ToListAsync(ct);

        return View(new ApiAccessTokenManagementVM
        {
            Tokens = rows,
            NewToken = TempData["NewApiToken"] as string
        });
    }

    [HttpGet]
    public IActionResult Test()
    {
        ViewBag.Modul = "SistemYonetimi";
        return View();
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Olustur(ApiAccessTokenFormVM input, CancellationToken ct)
    {
        ValidateExpiration(input.ExpiresAt, nameof(input.ExpiresAt));
        var scopes = BuildScope(input.SelectedScopes, [], nameof(input.SelectedScopes));

        if (!ModelState.IsValid)
        {
            TempData["error"] = string.Join(" ", ModelState.Values.SelectMany(x => x.Errors).Select(x => x.ErrorMessage));
            return RedirectToAction(nameof(Index));
        }

        var rawToken = "rct_" + WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        var now = DateTime.Now;
        _context.ApiAccessTokens.Add(new ApiAccessToken
        {
            Name = input.Name.Trim(),
            TokenPrefix = rawToken[..Math.Min(12, rawToken.Length)],
            TokenHash = ApiTokenSecurity.ComputeHash(rawToken),
            Scope = scopes,
            ExpiresAt = input.ExpiresAt?.Date.AddDays(1),
            IsActive = true,
            IsDelete = false,
            CreateDate = now,
            CreateUserID = User.Identity?.Name
        });
        await _context.SaveChangesAsync(ct);

        TempData["NewApiToken"] = rawToken;
        TempData["success"] = "API anahtarı oluşturuldu. Anahtar yalnızca bu kez gösterilecektir.";
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public async Task<IActionResult> Duzenle(int id, CancellationToken ct)
    {
        var token = await FindTokenForEditingAsync(id, ct);
        if (token == null)
            return NotFound();

        var storedScopes = ApiTokenSecurity.ParseScopes(token.Scope).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return ShowEditForm(token, new ApiAccessTokenEditInputVM
        {
            Name = token.Name,
            ExpiresAt = FormExpiration(token.ExpiresAt),
            SelectedScopes = ApiTokenDefaults.ReadPermissions.Select(x => x.Scope).Where(storedScopes.Contains).ToArray(),
            Version = token.UpdateDate?.Ticks ?? 0
        });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Duzenle(int id, [Bind(Prefix = "Input")] ApiAccessTokenEditInputVM input, CancellationToken ct)
    {
        var token = await FindTokenForEditingAsync(id, ct);
        if (token == null)
            return NotFound();

        if (input.Version != (token.UpdateDate?.Ticks ?? 0))
            return EditConflict(id);

        var expiryChanged = input.ExpiresAt?.Date != FormExpiration(token.ExpiresAt);
        if (expiryChanged)
            ValidateExpiration(input.ExpiresAt, "Input.ExpiresAt");

        var permissions = ApiTokenDefaults.ReadPermissions;
        var otherScopes = ApiTokenSecurity.ParseScopes(token.Scope).Where(scope =>
            !permissions.Any(permission => StringComparer.OrdinalIgnoreCase.Equals(permission.Scope, scope)));
        var scopes = BuildScope(input.SelectedScopes, otherScopes, "Input.SelectedScopes");
        if (!ModelState.IsValid)
            return ShowEditForm(token, input);

        var name = input.Name.Trim();
        var expiry = expiryChanged ? input.ExpiresAt?.Date.AddDays(1) : token.ExpiresAt;
        var now = DateTime.Now;
        var userName = User.Identity?.Name;
        var affected = await _context.ApiAccessTokens
            .Where(x => x.ID == id && x.IsDelete != true && x.UpdateDate == token.UpdateDate)
            .ExecuteUpdateAsync(update => update
                .SetProperty(x => x.Name, name)
                .SetProperty(x => x.ExpiresAt, expiry)
                .SetProperty(x => x.Scope, scopes)
                .SetProperty(x => x.UpdateDate, now)
                .SetProperty(x => x.UpdateUserID, userName), ct);

        if (affected == 0)
            return EditConflict(id);

        TempData["success"] = "API anahtarı ayarları güncellendi.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> IptalEt(int id, CancellationToken ct)
    {
        var token = await _context.ApiAccessTokens.FirstOrDefaultAsync(x => x.ID == id && x.IsDelete != true, ct);
        if (token == null)
            return NotFound();

        token.IsActive = false;
        token.UpdateDate = DateTime.Now;
        token.UpdateUserID = User.Identity?.Name;
        await _context.SaveChangesAsync(ct);
        TempData["success"] = "API anahtarı iptal edildi.";
        return RedirectToAction(nameof(Index));
    }

    private Task<ApiAccessToken?> FindTokenForEditingAsync(int id, CancellationToken ct) =>
        _context.ApiAccessTokens.AsNoTracking()
            .Where(x => x.ID == id && x.IsDelete != true)
            .Select(x => new ApiAccessToken
            {
                ID = x.ID,
                Name = x.Name,
                TokenPrefix = x.TokenPrefix,
                ExpiresAt = x.ExpiresAt,
                Scope = x.Scope,
                IsActive = x.IsActive,
                UpdateDate = x.UpdateDate
            })
            .FirstOrDefaultAsync(ct);

    private ViewResult ShowEditForm(ApiAccessToken token, ApiAccessTokenEditInputVM input)
    {
        ViewBag.Modul = "SistemYonetimi";
        return View("Duzenle", new ApiAccessTokenEditVM
        {
            Id = token.ID,
            TokenPrefix = token.TokenPrefix,
            IsRevoked = token.IsActive != true,
            Input = input
        });
    }

    private IActionResult EditConflict(int id)
    {
        TempData["error"] = "API anahtarı siz düzenlerken güncellendi. Güncel ayarları kontrol edip tekrar kaydedin.";
        return RedirectToAction(nameof(Duzenle), new { id });
    }

    private static DateTime? FormExpiration(DateTime? expiresAt)
    {
        if (!expiresAt.HasValue)
            return null;

        var expiry = expiresAt.Value;
        return expiry.TimeOfDay == TimeSpan.Zero && expiry > DateTime.MinValue ? expiry.AddDays(-1) : expiry.Date;
    }

    private void ValidateExpiration(DateTime? expiresAt, string field)
    {
        if (expiresAt?.Date < DateTime.Today)
            ModelState.AddModelError(field, "Son kullanma tarihi geçmişte olamaz.");
        else if (expiresAt?.Date == DateTime.MaxValue.Date)
            ModelState.AddModelError(field, "Son kullanma tarihi 31.12.9999'dan önce olmalıdır.");
    }

    private string BuildScope(string[] selected, IEnumerable<string> otherScopes, string field)
    {
        var known = ApiTokenDefaults.ReadPermissions.Select(x => x.Scope).ToHashSet(StringComparer.Ordinal);
        if (selected.Any(scope => !known.Contains(scope)))
            ModelState.AddModelError(field, "Listede olmayan bir API yetkisi seçildi.");

        var scope = string.Join(' ', selected.Where(known.Contains).Concat(otherScopes).Distinct(StringComparer.OrdinalIgnoreCase));
        if (scope.Length == 0)
            ModelState.AddModelError(field, "En az bir okuma yetkisi seçiniz.");
        else if (scope.Length > 200)
            ModelState.AddModelError(field, "Seçilen yetkiler anahtarın yetki sınırını aşıyor.");

        return scope;
    }
}
