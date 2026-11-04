using System.Globalization;
using System.Net;
using Ekomers.Models.Entity.Purchasing;
using Ekomers.Models.Enums;
using Microsoft.EntityFrameworkCore;

namespace Ekomers.Web.Controllers;

public sealed partial class SatinalmaYonetimiController
{
    private async Task QueueQuotationApprovalEmailsAsync(PurSupplierQuotation quotation, PurPurchaseOrder order,
        PurPurchaseOrderLine line, string? note, DateTime approvedAt, CancellationToken ct)
    {
        var recipients = await GetApprovalEmailRecipientsAsync(PurQuotationApprovalEmailSettings.SettingsId, ct);
        if (string.IsNullOrWhiteSpace(recipients))
            return;

        var material = await _context.PrdMaterials.AsNoTracking()
            .Where(x => x.ID == line.MaterialId).Select(x => new { x.Code, x.Name }).SingleAsync(ct);
        var unit = await _context.PrdUnits.AsNoTracking()
            .Where(x => x.ID == line.UnitId).Select(x => x.Name).SingleAsync(ct);
        var supplier = await _context.PurSuppliers.AsNoTracking()
            .Where(x => x.ID == quotation.SupplierId).Select(x => x.Name).SingleAsync(ct);

        var tr = CultureInfo.GetCultureInfo("tr-TR");
        var body = $"""
            <p>Satınalma teklif satırı onaylandı ve siparişe aktarıldı.</p>
            <ul>
              <li><strong>Teklif</strong> {Encode(quotation.QuotationNumber)}</li>
              <li><strong>Sipariş</strong> {Encode(order.OrderNumber)}</li>
              <li><strong>Tedarikçi</strong> {Encode(supplier)}</li>
              <li><strong>Ürün</strong> {Encode(material.Code)} · {Encode(material.Name)}</li>
              <li><strong>Onaylanan miktar</strong> {line.OrderedQuantity.ToString("0.######", tr)} {Encode(unit)}</li>
              <li><strong>Satır tutarı (KDV hariç)</strong> {line.NetTotal.ToString("N2", tr)} {Encode(order.CurrencyCode)}</li>
              <li><strong>Satır tutarı (KDV dahil)</strong> {line.GrandTotal.ToString("N2", tr)} {Encode(order.CurrencyCode)}</li>
              <li><strong>Onaylayan</strong> {Encode(CurrentUser)}</li>
              <li><strong>Onay zamanı</strong> {approvedAt.ToString("dd.MM.yyyy HH:mm", tr)}</li>
              <li><strong>Onay notu</strong> {Encode(Clean(note) ?? "—")}</li>
            </ul>
            """;

        QueueApprovalEmails(recipients, $"Satınalma teklif onayı · {quotation.QuotationNumber}", body,
            quotationId: quotation.ID);
    }

    private async Task QueueRequestSubmissionEmailsAsync(PurPurchaseRequest request,
        IReadOnlyList<PurPurchaseRequestLine> lines, DateTime submittedAt, CancellationToken ct)
    {
        var recipients = await GetApprovalEmailRecipientsAsync(PurQuotationApprovalEmailSettings.RequestSubmissionSettingsId, ct);
        if (string.IsNullOrWhiteSpace(recipients))
            return;

        var materialIds = lines.Select(line => line.MaterialId).Distinct().ToArray();
        var unitIds = lines.Select(line => line.UnitId).Distinct().ToArray();
        var materials = await _context.PrdMaterials.AsNoTracking()
            .Where(material => materialIds.Contains(material.ID))
            .ToDictionaryAsync(material => material.ID, material => material.Code + " · " + material.Name, ct);
        var units = await _context.PrdUnits.AsNoTracking().Where(unit => unitIds.Contains(unit.ID))
            .ToDictionaryAsync(unit => unit.ID, unit => unit.Name, ct);

        var tr = CultureInfo.GetCultureInfo("tr-TR");
        var items = string.Join(Environment.NewLine, lines.OrderBy(line => line.Sequence).Select(line => $"""
            <tr>
              <td>{Encode(materials.GetValueOrDefault(line.MaterialId) ?? $"#{line.MaterialId}")}</td>
              <td>{line.RequestedQuantity.ToString("0.######", tr)} {Encode(units.GetValueOrDefault(line.UnitId))}</td>
              <td>{Encode(line.Reason ?? "—")}</td>
            </tr>
            """));
        var body = $"""
            <p>Satınalma talebi onaya gönderildi.</p>
            <ul>
              <li><strong>Talep</strong> {Encode(request.RequestNumber)}</li>
              <li><strong>Talep eden</strong> {Encode(request.RequestedUserId)}</li>
              <li><strong>Onaya gönderen</strong> {Encode(request.SubmittedUserId)}</li>
              <li><strong>Gönderim zamanı</strong> {submittedAt.ToString("dd.MM.yyyy HH:mm", tr)}</li>
              <li><strong>Öncelik</strong> {Encode(request.Priority.ToTurkish())}</li>
              <li><strong>İhtiyaç tarihi</strong> {request.NeededDate?.ToString("dd.MM.yyyy", tr) ?? "—"}</li>
            </ul>
            <p><strong>Talep açıklaması</strong> {Encode(request.Notes ?? "—")}</p>
            <table border="1" cellpadding="5" cellspacing="0">
              <thead><tr><th>Ürün</th><th>Miktar</th><th>Gerekçe</th></tr></thead>
              <tbody>{items}</tbody>
            </table>
            """;

        QueueApprovalEmails(recipients, $"Satınalma talebi onay bekliyor · {request.RequestNumber}", body,
            purchaseRequestId: request.ID);
    }

    private Task<string?> GetApprovalEmailRecipientsAsync(int settingsId, CancellationToken ct) =>
        _context.PurQuotationApprovalEmailSettings.AsNoTracking()
            .Where(x => x.ID == settingsId && x.IsEnabled)
            .Select(x => x.Recipients)
            .SingleOrDefaultAsync(ct);

    private void QueueApprovalEmails(string recipients, string subject, string body,
        int? quotationId = null, int? purchaseRequestId = null)
    {
        var queuedAt = DateTime.UtcNow;
        foreach (var address in recipients.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            _context.PurQuotationApprovalEmails.Add(new PurQuotationApprovalEmail
            {
                QuotationId = quotationId,
                PurchaseRequestId = purchaseRequestId,
                Recipient = address,
                Subject = subject,
                Body = body,
                CreatedAtUtc = queuedAt,
                NextAttemptAtUtc = queuedAt
            });
        }
    }

    private static string Encode(string? value) => WebUtility.HtmlEncode(value ?? string.Empty);
}
