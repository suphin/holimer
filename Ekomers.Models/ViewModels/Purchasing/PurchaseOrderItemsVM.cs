using System.ComponentModel.DataAnnotations;
using Ekomers.Models.Enums;

namespace Ekomers.Models.ViewModels.Purchasing;

public sealed class PurchaseOrderItemsVM
{
    [MaxLength(100), Display(Name = "Ürün kodu / adı")]
    public string? Product { get; set; }
    [MaxLength(100), Display(Name = "Tedarikçi kodu / unvanı")]
    public string? Supplier { get; set; }
    [MaxLength(100), Display(Name = "Sipariş numarası")]
    public string? OrderNumber { get; set; }
    [DataType(DataType.Date), Display(Name = "Başlangıç tarihi")]
    public DateTime? StartDate { get; set; }
    [DataType(DataType.Date), Display(Name = "Bitiş tarihi")]
    public DateTime? EndDate { get; set; }
    [Display(Name = "Kalem durumu")]
    public PurPurchaseOrderLineStatus? Status { get; set; }
    public int Page { get; set; } = 1;
    public const int PageSize = 50;
    public int TotalCount { get; set; }
    public int OrderCount { get; set; }
    public int PageCount => Math.Max(1, (int)Math.Ceiling(TotalCount / (double)PageSize));
    public List<PurchaseOrderItemVM> Items { get; set; } = [];
    public List<PurchaseOrderItemTotalVM> Totals { get; set; } = [];
}

public sealed class PurchaseOrderItemVM
{
    public int LineId { get; set; }
    public int OrderId { get; set; }
    public int Sequence { get; set; }
    public string OrderNumber { get; set; } = string.Empty;
    public DateTime OrderDate { get; set; }
    public string SupplierCode { get; set; } = string.Empty;
    public string SupplierName { get; set; } = string.Empty;
    public string MaterialCode { get; set; } = string.Empty;
    public string MaterialName { get; set; } = string.Empty;
    public string Unit { get; set; } = string.Empty;
    public decimal OrderedQuantity { get; set; }
    public decimal ReceivedQuantity { get; set; }
    public decimal RemainingQuantity => Math.Max(0, OrderedQuantity - ReceivedQuantity);
    public decimal NetUnitPrice { get; set; }
    public decimal NetTotal { get; set; }
    public decimal TaxTotal { get; set; }
    public decimal GrandTotal { get; set; }
    public string CurrencyCode { get; set; } = string.Empty;
    public PurPurchaseOrderLineStatus Status { get; set; }
}

public sealed class PurchaseOrderItemTotalVM
{
    public string CurrencyCode { get; set; } = string.Empty;
    public decimal NetTotal { get; set; }
    public decimal TaxTotal { get; set; }
    public decimal GrandTotal { get; set; }
}
