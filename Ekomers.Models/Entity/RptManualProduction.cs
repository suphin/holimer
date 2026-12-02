using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;

namespace Ekomers.Models.Entity;

public enum ManualProductionStatus
{
    [Display(Name = "Planlandı")] Planned = 0,
    [Display(Name = "Üretimde")] InProgress = 1,
    [Display(Name = "Tamamlandı")] Completed = 2,
    [Display(Name = "İptal")] Cancelled = 3
}

[Table("RptManualProduction")]
[Index(nameof(IsArchived), nameof(PlannedDate))]
public sealed class RptManualProduction
{
    [Key] public int ID { get; set; }
    [Column(TypeName = "date")] public DateTime PlannedDate { get; set; }
    [MaxLength(200)] public string ProductionName { get; set; } = "";
    public int? RecipeId { get; set; }
    [MaxLength(450)] public string? RecipeLabel { get; set; }
    public int PlannedQuantity { get; set; }
    [Column(TypeName = "date")] public DateTime? ProducedDate { get; set; }
    public int? ActualQuantity { get; set; }
    [Precision(18, 2)] public decimal? TotalCostExcludingVat { get; set; }
    public ManualProductionStatus Status { get; set; }
    [MaxLength(150)] public string? Responsible { get; set; }
    [MaxLength(2000)] public string? Notes { get; set; }
    public bool IsArchived { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    [MaxLength(256)] public string CreatedBy { get; set; } = "";
    public DateTime UpdatedAtUtc { get; set; }
    [MaxLength(256)] public string UpdatedBy { get; set; } = "";
    [Timestamp] public byte[] Version { get; set; } = [];
}

[Table("RptManualProductionHistory")]
[Index(nameof(ProductionId), nameof(ChangedAtUtc))]
public sealed class RptManualProductionHistory
{
    [Key] public int ID { get; set; }
    public int ProductionId { get; set; }
    [ForeignKey(nameof(ProductionId))] public RptManualProduction Production { get; set; } = null!;
    public DateTime ChangedAtUtc { get; set; }
    [MaxLength(256)] public string ChangedBy { get; set; } = "";
    [MaxLength(30)] public string Action { get; set; } = "";
    public string? BeforeJson { get; set; }
    public string AfterJson { get; set; } = "";
}
