using Ekomers.Models.Enums;
using Ekomers.Models.ViewModels.Purchasing;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Ekomers.Web.Controllers;

public sealed partial class SatinalmaYonetimiController
{
    [HttpGet]
    public async Task<IActionResult> SiparisKalemleri([FromQuery] PurchaseOrderItemsVM model, CancellationToken ct)
    {
        ViewBag.Modul = "YeniSatinalma";
        model.Product = model.Product?.Trim();
        model.Supplier = model.Supplier?.Trim();
        model.OrderNumber = model.OrderNumber?.Trim();
        if (model.StartDate.HasValue && model.EndDate.HasValue && model.StartDate.Value.Date > model.EndDate.Value.Date)
            ModelState.AddModelError(nameof(model.EndDate), "Bitiş tarihi başlangıç tarihinden önce olamaz.");
        if (model.EndDate?.Date == DateTime.MaxValue.Date)
            ModelState.AddModelError(nameof(model.EndDate), "Geçerli bir bitiş tarihi giriniz.");
        if (model.Status.HasValue && !Enum.IsDefined(model.Status.Value))
            ModelState.AddModelError(nameof(model.Status), "Geçerli bir kalem durumu seçiniz.");
        if (!ModelState.IsValid) return View(model);

        var query = from line in _context.PurPurchaseOrderLines.AsNoTracking()
                    join order in _context.PurPurchaseOrders.AsNoTracking() on line.PurchaseOrderId equals order.ID
                    join supplier in _context.PurSuppliers.AsNoTracking() on order.SupplierId equals supplier.ID
                    join material in _context.PrdMaterials.AsNoTracking() on line.MaterialId equals material.ID
                    join unit in _context.PrdUnits.AsNoTracking() on line.UnitId equals unit.ID
                    where line.IsDelete != true && order.IsDelete != true
                    select new PurchaseOrderItemVM
                    {
                        LineId = line.ID, OrderId = order.ID, Sequence = line.Sequence,
                        OrderNumber = order.OrderNumber, OrderDate = order.OrderDate,
                        SupplierCode = supplier.Code, SupplierName = supplier.Name,
                        MaterialCode = material.Code, MaterialName = material.Name, Unit = unit.Name,
                        OrderedQuantity = line.OrderedQuantity, ReceivedQuantity = line.ReceivedQuantity,
                        NetUnitPrice = line.NetUnitPrice, NetTotal = line.NetTotal,
                        TaxTotal = line.TaxTotal, GrandTotal = line.GrandTotal, CurrencyCode = order.CurrencyCode,
                        Status = order.Status == PurPurchaseOrderStatus.Cancelled
                            ? PurPurchaseOrderLineStatus.Cancelled : line.Status
                    };
        if (!string.IsNullOrEmpty(model.Product))
            query = query.Where(x => x.MaterialCode.Contains(model.Product) || x.MaterialName.Contains(model.Product));
        if (!string.IsNullOrEmpty(model.Supplier))
            query = query.Where(x => x.SupplierCode.Contains(model.Supplier) || x.SupplierName.Contains(model.Supplier));
        if (!string.IsNullOrEmpty(model.OrderNumber))
            query = query.Where(x => x.OrderNumber.Contains(model.OrderNumber));
        if (model.StartDate.HasValue)
        {
            var start = model.StartDate.Value.Date;
            query = query.Where(x => x.OrderDate >= start);
        }
        if (model.EndDate.HasValue)
        {
            var endExclusive = model.EndDate.Value.Date.AddDays(1);
            query = query.Where(x => x.OrderDate < endExclusive);
        }
        query = model.Status.HasValue
            ? query.Where(x => x.Status == model.Status.Value)
            : query.Where(x => x.Status != PurPurchaseOrderLineStatus.Cancelled);

        model.TotalCount = await query.CountAsync(ct);
        model.OrderCount = await query.Select(x => x.OrderId).Distinct().CountAsync(ct);
        model.Totals = await query.GroupBy(x => x.CurrencyCode)
            .Select(x => new PurchaseOrderItemTotalVM
            {
                CurrencyCode = x.Key,
                NetTotal = x.Sum(y => y.NetTotal),
                TaxTotal = x.Sum(y => y.TaxTotal),
                GrandTotal = x.Sum(y => y.GrandTotal)
            }).OrderBy(x => x.CurrencyCode).ToListAsync(ct);
        model.Page = Math.Clamp(model.Page, 1, model.PageCount);
        model.Items = await query.OrderByDescending(x => x.OrderDate).ThenByDescending(x => x.OrderId)
            .ThenBy(x => x.Sequence).ThenBy(x => x.LineId)
            .Skip((model.Page - 1) * PurchaseOrderItemsVM.PageSize).Take(PurchaseOrderItemsVM.PageSize).ToListAsync(ct);
        return View(model);
    }
}
