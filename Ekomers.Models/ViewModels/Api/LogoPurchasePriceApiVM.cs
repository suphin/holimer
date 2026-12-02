namespace Ekomers.Models.ViewModels.Api;

public sealed class LogoPurchasePriceApiVM
{
    public int FirmNumber { get; set; }
    public int PeriodNumber { get; set; }
    public int InvoiceRef { get; set; }
    public int InvoiceLineRef { get; set; }
    public string InvoiceNumber { get; set; } = string.Empty;
    public string? DocumentNumber { get; set; }
    public DateTime InvoiceDate { get; set; }
    public string MaterialCode { get; set; } = string.Empty;
    public string MaterialName { get; set; } = string.Empty;
    public string? UnitCode { get; set; }
    public decimal Quantity { get; set; }
    public string? SupplierCode { get; set; }
    public string? SupplierName { get; set; }
    public decimal? NetLineAmountTry { get; set; }
    public decimal? NetUnitPriceTry { get; set; }
}
