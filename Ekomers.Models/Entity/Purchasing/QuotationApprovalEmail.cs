using System.ComponentModel.DataAnnotations;

namespace Ekomers.Models.Entity.Purchasing;

public sealed class PurQuotationApprovalEmailSettings
{
    public const int SettingsId = 1;
    public const int RequestSubmissionSettingsId = 2;
    public const int RecipientListLimit = 4000;

    public int ID { get; set; } = SettingsId;
    public bool IsEnabled { get; set; }

    [MaxLength(RecipientListLimit)]
    public string Recipients { get; set; } = string.Empty;
}

public sealed class PurQuotationApprovalEmail
{
    public int ID { get; set; }
    public int? QuotationId { get; set; }
    public int? PurchaseRequestId { get; set; }

    [MaxLength(254)]
    public string Recipient { get; set; } = string.Empty;

    [MaxLength(250)]
    public string Subject { get; set; } = string.Empty;
    public string Body { get; set; } = string.Empty;
    public DateTime CreatedAtUtc { get; set; }
    public DateTime? NextAttemptAtUtc { get; set; }
    public DateTime? SentAtUtc { get; set; }
    public int FailedAttempts { get; set; }
    public Guid? ClaimToken { get; set; }
}
