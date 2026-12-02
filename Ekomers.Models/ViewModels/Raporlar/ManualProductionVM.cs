using System.ComponentModel.DataAnnotations;
using Ekomers.Models.Entity;

namespace Ekomers.Models.ViewModels.Raporlar;

public sealed class ManualProductionEditVM : IValidatableObject
{
    public int Id { get; set; }
    public string? Version { get; set; }
    [Required(ErrorMessage = "Üretilecek tarihi girin."), DataType(DataType.Date)]
    [Display(Name = "Üretilecek Tarih")] public DateTime? PlannedDate { get; set; }
    [Required(ErrorMessage = "Üretimin adını girin."), StringLength(200), Display(Name = "Üretimin Adı")]
    public string ProductionName { get; set; } = "";
    [Range(1, int.MaxValue), Display(Name = "Reçete")] public int? RecipeId { get; set; }
    [Microsoft.AspNetCore.Mvc.ModelBinding.BindNever]
    public List<Microsoft.AspNetCore.Mvc.Rendering.SelectListItem> RecipeOptions { get; set; } = [];
    [Required(ErrorMessage = "Planlanan adedi girin."), Range(1, 1000000000), Display(Name = "Planlanan Adet")]
    public int? PlannedQuantity { get; set; }
    [DataType(DataType.Date), Display(Name = "Üretilen Tarih")] public DateTime? ProducedDate { get; set; }
    [Range(0, 1000000000), Display(Name = "Gerçekleşen Adet")] public int? ActualQuantity { get; set; }
    [Range(typeof(decimal), "0", "9999999999999999.99", ParseLimitsInInvariantCulture = true, ErrorMessage = "Maliyet sıfır veya pozitif bir tutar olmalıdır."), Display(Name = "Toplam Maliyet (KDV Hariç, TL)")]
    public decimal? TotalCostExcludingVat { get; set; }
    [EnumDataType(typeof(ManualProductionStatus)), Display(Name = "Durum")] public ManualProductionStatus Status { get; set; }
    [StringLength(150), Display(Name = "Sorumlu")] public string? Responsible { get; set; }
    [StringLength(2000), Display(Name = "Açıklama")] public string? Notes { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (PlannedDate is { Year: < 1900 or > 9998 })
            yield return new("Geçerli bir üretim tarihi girin.", [nameof(PlannedDate)]);
        if (ProducedDate.HasValue && (ProducedDate.Value.Year < 1900 || ProducedDate.Value.Date > Today))
            yield return new("Üretilen tarih bugün veya geçmiş bir tarih olmalıdır.", [nameof(ProducedDate)]);
        if (ActualQuantity.HasValue != ProducedDate.HasValue)
            yield return new("Gerçekleşen adet ve üretilen tarihi birlikte girin.", [nameof(ActualQuantity), nameof(ProducedDate)]);
        if (Status == ManualProductionStatus.Planned && (ProducedDate.HasValue || ActualQuantity.HasValue))
            yield return new("Gerçekleşme girdiğinizde durumu Üretimde veya Tamamlandı olarak seçin.", [nameof(Status)]);
        if (Status == ManualProductionStatus.Completed && (!ProducedDate.HasValue || ActualQuantity is null or <= 0))
            yield return new("Tamamlanan üretimde tarih ve sıfırdan büyük gerçekleşen adet gereklidir.", [nameof(ActualQuantity)]);
        if (Status == ManualProductionStatus.Completed && !TotalCostExcludingVat.HasValue)
            yield return new("Tamamlanan üretimin KDV hariç toplam maliyetini girin.", [nameof(TotalCostExcludingVat)]);
    }

    public static DateTime Today => TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTime.UtcNow, "Turkey Standard Time").Date;
}

public sealed class ManualProductionFilterVM : IValidatableObject
{
    [StringLength(200)] public string? Search { get; set; }
    [DataType(DataType.Date)] public DateTime? StartDate { get; set; }
    [DataType(DataType.Date)] public DateTime? EndDate { get; set; }
    [EnumDataType(typeof(ManualProductionStatus))] public ManualProductionStatus? Status { get; set; }
    public bool OverdueOnly { get; set; }
    public int Page { get; set; } = 1;
    public IEnumerable<ValidationResult> Validate(ValidationContext context)
    {
        if (StartDate > EndDate) yield return new("Başlangıç tarihi bitiş tarihinden sonra olamaz.", [nameof(EndDate)]);
    }
}

public sealed class ManualProductionReportVM
{
    public ManualProductionFilterVM Filter { get; set; } = new();
    public IReadOnlyList<RptManualProduction> Rows { get; set; } = [];
    public int Count { get; set; }
    public int PageCount => Math.Max(1, (int)Math.Ceiling(Count / 50d));
    public decimal PlannedTotal { get; set; }
    public decimal ActualTotal { get; set; }
    public decimal CostTotal { get; set; }
    public int MissingCostCount { get; set; }
    public int OverdueCount { get; set; }
    public int InProgressCount { get; set; }
}
