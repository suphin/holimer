using System.ComponentModel.DataAnnotations;
using System.Net.Mail;
using Ekomers.Data;
using Ekomers.Models.Entity.Purchasing;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Ekomers.Web.Controllers;

[Authorize(Roles = "Admin")]
public sealed class TeklifOnayBildirimleriController(ApplicationDbContext context) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken ct, bool requestSubmission = false)
    {
        var settingsId = GetSettingsId(requestSubmission);
        var settings = await context.PurQuotationApprovalEmailSettings.AsNoTracking().SingleAsync(x => x.ID == settingsId, ct);
        return await SettingsViewAsync(new QuotationApprovalEmailSettingsForm
        {
            RequestSubmission = requestSubmission,
            IsEnabled = settings.IsEnabled,
            Recipients = settings.Recipients
        }, ct);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Kaydet(QuotationApprovalEmailSettingsForm form, CancellationToken ct)
    {
        if (!ModelState.IsValid)
            return await SettingsViewAsync(form, ct);

        var addresses = (form.Recipients ?? string.Empty)
            .Split(['\r', '\n', ',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (addresses.Any(address => address.Length > 254
                || !MailAddress.TryCreate(address, out var parsed)
                || parsed.Address != address))
            ModelState.AddModelError(nameof(form.Recipients), "Geçerli e-posta adresleri girin.");
        if (form.IsEnabled && addresses.Length == 0)
            ModelState.AddModelError(nameof(form.Recipients), "Bildirimleri açmak için en az bir alıcı girin.");

        if (!ModelState.IsValid)
            return await SettingsViewAsync(form, ct);

        var recipients = string.Join('\n', addresses);
        var settingsId = GetSettingsId(form.RequestSubmission);
        await context.PurQuotationApprovalEmailSettings
            .Where(x => x.ID == settingsId)
            .ExecuteUpdateAsync(update => update
                .SetProperty(x => x.IsEnabled, form.IsEnabled)
                .SetProperty(x => x.Recipients, recipients), ct);
        TempData["success"] = "Bildirim ayarları kaydedildi.";
        return RedirectToAction(nameof(Index), new { requestSubmission = form.RequestSubmission });
    }

    private static int GetSettingsId(bool requestSubmission) => requestSubmission
        ? PurQuotationApprovalEmailSettings.RequestSubmissionSettingsId
        : PurQuotationApprovalEmailSettings.SettingsId;

    private async Task<IActionResult> SettingsViewAsync(QuotationApprovalEmailSettingsForm form, CancellationToken ct)
    {
        ViewBag.Modul = "YeniSatinalma";
        form.RecentEmails = await context.PurQuotationApprovalEmails.AsNoTracking()
            .Where(x => x.PurchaseRequestId.HasValue == form.RequestSubmission)
            .OrderByDescending(x => x.ID)
            .Take(30)
            .Select(x => new QuotationApprovalEmailStatus(x.PurchaseRequestId ?? x.QuotationId, x.Recipient, x.CreatedAtUtc,
                x.SentAtUtc, x.NextAttemptAtUtc, x.FailedAttempts))
            .ToListAsync(ct);
        return View("Index", form);
    }
}

public sealed class QuotationApprovalEmailSettingsForm
{
    public bool RequestSubmission { get; set; }
    public bool IsEnabled { get; set; }

    [StringLength(PurQuotationApprovalEmailSettings.RecipientListLimit, ErrorMessage = "Alıcı listesi 4.000 karakteri aşamaz.")]
    public string? Recipients { get; set; }

    [Microsoft.AspNetCore.Mvc.ModelBinding.BindNever]
    public IReadOnlyList<QuotationApprovalEmailStatus> RecentEmails { get; set; } = [];
}

public sealed record QuotationApprovalEmailStatus(
    int? DocumentId, string Recipient, DateTime CreatedAtUtc, DateTime? SentAtUtc,
    DateTime? NextAttemptAtUtc, int FailedAttempts)
{
    public string Status => SentAtUtc.HasValue ? "Gönderildi"
        : !NextAttemptAtUtc.HasValue ? "Başarısız"
        : FailedAttempts > 0 ? "Yeniden denenecek" : "Kuyrukta";
}
