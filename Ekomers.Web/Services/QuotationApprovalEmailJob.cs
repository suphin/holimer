using Ekomers.Common.Services;
using Ekomers.Data;
using Ekomers.Models.Entity.Purchasing;
using Microsoft.EntityFrameworkCore;

namespace Ekomers.Web.Services;

public sealed class QuotationApprovalEmailJob(
    ApplicationDbContext context, IEmailSenderService emailSender, ILogger<QuotationApprovalEmailJob> logger)
{
    private const int MaxFailures = 5;

    public async Task ProcessDueEmailsAsync(CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var ids = await DueEmails(now)
            .OrderBy(x => x.NextAttemptAtUtc).ThenBy(x => x.ID)
            .Select(x => x.ID).Take(30).ToListAsync(ct);

        foreach (var id in ids)
            await SendAsync(id, ct);
    }

    private IQueryable<PurQuotationApprovalEmail> DueEmails(DateTime now) =>
        context.PurQuotationApprovalEmails.Where(email =>
            email.NextAttemptAtUtc <= now && email.SentAtUtc == null
            && context.PurQuotationApprovalEmailSettings.Any(settings => settings.IsEnabled
                && settings.ID == (email.PurchaseRequestId.HasValue
                    ? PurQuotationApprovalEmailSettings.RequestSubmissionSettingsId
                    : PurQuotationApprovalEmailSettings.SettingsId)));

    private async Task SendAsync(int id, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var token = Guid.NewGuid();
        var row = context.PurQuotationApprovalEmails.Where(x => x.ID == id);
        // Move the next attempt past the send timeout so overlapping jobs cannot claim the same row.
        var claimed = await DueEmails(now).Where(x => x.ID == id)
            .ExecuteUpdateAsync(update => update
                .SetProperty(x => x.NextAttemptAtUtc, now.AddMinutes(10))
                .SetProperty(x => x.ClaimToken, token), ct);
        if (claimed == 0)
            return;

        var email = await row.AsNoTracking().SingleAsync(ct);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(45));
        var sent = await emailSender.SendEmailAsync(email.Recipient, email.Subject, email.Body,
            cancellationToken: timeout.Token);

        var completed = DateTime.UtcNow;
        var failures = email.FailedAttempts + (sent ? 0 : 1);
        DateTime? nextAttempt = !sent && failures < MaxFailures
            ? completed.AddMinutes(Math.Pow(2, failures - 1))
            : null;
        await row.Where(x => x.ClaimToken == token).ExecuteUpdateAsync(update => update
            .SetProperty(x => x.SentAtUtc, sent ? completed : (DateTime?)null)
            .SetProperty(x => x.NextAttemptAtUtc, nextAttempt)
            .SetProperty(x => x.FailedAttempts, failures)
            .SetProperty(x => x.ClaimToken, (Guid?)null), CancellationToken.None);

        if (!sent)
            logger.LogWarning("Satınalma bildirimi e-postası gönderilemedi. NotificationId={NotificationId}, FailedAttempts={FailedAttempts}", id, failures);
    }
}
