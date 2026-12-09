using System.ComponentModel.DataAnnotations;

namespace Ekomers.Models.ViewModels.Production;

public sealed class FasonWarehouseEditVM
{
    [Range(1, int.MaxValue)] public int Id { get; set; }
    public string? WarehouseCode { get; set; }
    [Required(ErrorMessage = "Firma kodu zorunludur."), StringLength(50)]
    [Display(Name = "Müşteri Firma Kodu")]
    public string CustomerCode { get; set; } = "";
    [Required(ErrorMessage = "Firma unvanı zorunludur."), StringLength(250)]
    [Display(Name = "Müşteri Firma Unvanı")]
    public string CustomerName { get; set; } = "";
    [Required(ErrorMessage = "Depo adı zorunludur."), StringLength(300)]
    [Display(Name = "Depo Adı")]
    public string WarehouseName { get; set; } = "";
    [StringLength(500), Display(Name = "Not")]
    public string? Notes { get; set; }
}
