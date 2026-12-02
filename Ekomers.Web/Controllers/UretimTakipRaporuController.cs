using System.Text.Json;
using ClosedXML.Excel;
using Ekomers.Data;
using Ekomers.Models.Entity;
using Ekomers.Models.ViewModels.Raporlar;
using Ekomers.Web.Infrastructure.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Ekomers.Web.Controllers;

[Authorize(Policy = ReportPermissions.UretimTakip)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class UretimTakipRaporuController(ApplicationDbContext context) : Controller
{
    private void Module() => ViewBag.Modul = "Rapor";
    private string Actor
    {
        get
        {
            var name = User.Identity?.Name ?? User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value ?? "";
            return name[..Math.Min(256, name.Length)];
        }
    }
    private static bool IsOpen(RptManualProduction row) => row.Status is ManualProductionStatus.Planned or ManualProductionStatus.InProgress;

    private IQueryable<RptManualProduction> Filter(ManualProductionFilterVM filter)
    {
        var query = context.RptManualProductions.AsNoTracking().Where(x => !x.IsArchived);
        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var term = filter.Search.Trim();
            query = query.Where(x => x.ProductionName.Contains(term) || (x.Responsible != null && x.Responsible.Contains(term)) || (x.Notes != null && x.Notes.Contains(term)) || (x.RecipeLabel != null && x.RecipeLabel.Contains(term)));
        }
        if (filter.StartDate.HasValue) query = query.Where(x => x.PlannedDate >= filter.StartDate.Value.Date);
        if (filter.EndDate.HasValue) query = query.Where(x => x.PlannedDate <= filter.EndDate.Value.Date);
        if (filter.Status.HasValue) query = query.Where(x => x.Status == filter.Status.Value);
        if (filter.OverdueOnly)
        {
            var today = ManualProductionEditVM.Today;
            query = query.Where(x => x.PlannedDate < today && (x.Status == ManualProductionStatus.Planned || x.Status == ManualProductionStatus.InProgress));
        }
        return query;
    }

    [HttpGet]
    public async Task<IActionResult> Index([FromQuery] ManualProductionFilterVM filter, CancellationToken ct)
    {
        Module();
        var model = new ManualProductionReportVM { Filter = filter };
        if (!ModelState.IsValid) return View("Index", model);
        var query = Filter(filter);
        model.Count = await query.CountAsync(ct);
        filter.Page = Math.Clamp(filter.Page, 1, model.PageCount);
        var active = query.Where(x => x.Status != ManualProductionStatus.Cancelled);
        var today = ManualProductionEditVM.Today;
        var totals = await active.GroupBy(x => 1).Select(g => new {
            Planned = g.Sum(x => (decimal)x.PlannedQuantity),
            Actual = g.Sum(x => (decimal)(x.ActualQuantity ?? 0)),
            Cost = g.Sum(x => x.TotalCostExcludingVat ?? 0),
            Missing = g.Count(x => !x.TotalCostExcludingVat.HasValue),
            Overdue = g.Count(x => x.PlannedDate < today && (x.Status == ManualProductionStatus.Planned || x.Status == ManualProductionStatus.InProgress)),
            Running = g.Count(x => x.Status == ManualProductionStatus.InProgress)
        }).SingleOrDefaultAsync(ct);
        if (totals != null)
        {
            model.PlannedTotal = totals.Planned; model.ActualTotal = totals.Actual;
            model.CostTotal = totals.Cost; model.MissingCostCount = totals.Missing;
            model.OverdueCount = totals.Overdue; model.InProgressCount = totals.Running;
        }
        model.Rows = await query.OrderBy(x => x.PlannedDate).ThenBy(x => x.ID).Skip((filter.Page - 1) * 50).Take(50).ToListAsync(ct);
        return View("Index", model);
    }

    [HttpGet, Authorize(Policy = ReportPermissions.UretimTakipYonet)]
    public async Task<IActionResult> Duzenle(int id, CancellationToken ct)
    {
        Module();
        if (id == 0) return await EditViewAsync(new ManualProductionEditVM { PlannedDate = ManualProductionEditVM.Today }, ct);
        var row = await context.RptManualProductions.AsNoTracking().SingleOrDefaultAsync(x => x.ID == id && !x.IsArchived, ct);
        if (row == null) return NotFound();
        return await EditViewAsync(new ManualProductionEditVM {
            Id = row.ID, Version = Convert.ToBase64String(row.Version), PlannedDate = row.PlannedDate,
            ProductionName = row.ProductionName, RecipeId = row.RecipeId, PlannedQuantity = row.PlannedQuantity,
            ProducedDate = row.ProducedDate, ActualQuantity = row.ActualQuantity, TotalCostExcludingVat = row.TotalCostExcludingVat,
            Status = row.Status, Responsible = row.Responsible, Notes = row.Notes
        }, ct);
    }

    [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = ReportPermissions.UretimTakipYonet)]
    public async Task<IActionResult> Duzenle(ManualProductionEditVM model, CancellationToken ct)
    {
        Module();
        if (model.TotalCostExcludingVat.HasValue && decimal.Round(model.TotalCostExcludingVat.Value, 2) != model.TotalCostExcludingVat.Value)
            ModelState.AddModelError(nameof(model.TotalCostExcludingVat), "Maliyeti en fazla iki ondalık basamakla girin.");
        if (model.Id < 0) return BadRequest();
        var row = model.Id == 0 ? new RptManualProduction { CreatedAtUtc = DateTime.UtcNow, CreatedBy = Actor }
            : await context.RptManualProductions.SingleOrDefaultAsync(x => x.ID == model.Id && !x.IsArchived, ct);
        if (row == null) return NotFound();
        var existingRecipeId = row.RecipeId;
        var recipe = model.RecipeId.HasValue ? await context.PrdRecipes.AsNoTracking()
            .Where(x => x.ID == model.RecipeId && ((x.IsDelete != true && x.IsActive != false) || x.ID == existingRecipeId))
            .Select(x => new { x.ID, x.Code, x.Name }).SingleOrDefaultAsync(ct) : null;
        if (model.RecipeId.HasValue && recipe == null)
            ModelState.AddModelError(nameof(model.RecipeId), "Geçerli ve aktif bir reçete seçin.");
        if (!ModelState.IsValid) return await EditViewAsync(model, ct);
        if (model.Id > 0 && !SetVersion(row, model.Version))
        { ModelState.AddModelError("", "Kayıt sürümü geçersiz. Sayfayı yeniden açın."); return await EditViewAsync(model, ct); }
        var before = model.Id == 0 ? null : Snapshot(row);
        row.PlannedDate = model.PlannedDate!.Value.Date;
        row.ProductionName = model.ProductionName.Trim();
        row.RecipeId = recipe?.ID;
        row.RecipeLabel = recipe == null ? null : RecipeText(recipe.Code, recipe.Name);
        row.PlannedQuantity = model.PlannedQuantity!.Value;
        row.ProducedDate = model.ProducedDate?.Date;
        row.ActualQuantity = model.ActualQuantity;
        row.TotalCostExcludingVat = model.TotalCostExcludingVat;
        row.Status = model.Status; row.Responsible = model.Responsible?.Trim(); row.Notes = model.Notes?.Trim();
        row.UpdatedAtUtc = DateTime.UtcNow; row.UpdatedBy = Actor;
        if (model.Id == 0) context.RptManualProductions.Add(row);
        context.RptManualProductionHistories.Add(History(row, before, model.Id == 0 ? "Oluşturuldu" : "Düzenlendi"));
        try { await context.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException)
        { ModelState.AddModelError("", "Bu kayıt başka bir kullanıcı tarafından değiştirildi. Sayfayı yeniden açıp güncel bilgilerle tekrar deneyin."); return await EditViewAsync(model, ct); }
        TempData["success"] = "Üretim kaydı kaydedildi.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = ReportPermissions.UretimTakipYonet)]
    public async Task<IActionResult> Arsivle(int id, string? version, CancellationToken ct)
    {
        var row = await context.RptManualProductions.SingleOrDefaultAsync(x => x.ID == id && !x.IsArchived, ct);
        if (row == null) return NotFound();
        if (!SetVersion(row, version)) return BadRequest("Kayıt sürümü geçersiz. Sayfayı yenileyin.");
        var before = Snapshot(row);
        row.IsArchived = true; row.UpdatedAtUtc = DateTime.UtcNow; row.UpdatedBy = Actor;
        context.RptManualProductionHistories.Add(History(row, before, "Arşivlendi"));
        try { await context.SaveChangesAsync(ct); TempData["success"] = "Kayıt rapordan kaldırılıp arşivlendi."; }
        catch (DbUpdateConcurrencyException) { TempData["error"] = "Kayıt başka bir kullanıcı tarafından değiştirildi. Sayfayı yenileyip tekrar deneyin."; }
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public async Task<IActionResult> Gecmis(int id, CancellationToken ct)
    {
        Module();
        var row = await context.RptManualProductions.AsNoTracking().SingleOrDefaultAsync(x => x.ID == id, ct);
        if (row == null) return NotFound();
        ViewBag.ProductionName = row.ProductionName;
        return View(await context.RptManualProductionHistories.AsNoTracking().Where(x => x.ProductionId == id)
            .OrderByDescending(x => x.ID).Take(100).ToListAsync(ct));
    }

    [HttpGet]
    public async Task<IActionResult> Excel([FromQuery] ManualProductionFilterVM filter, CancellationToken ct)
    {
        if (!ModelState.IsValid) return await Index(filter, ct);
        var rows = await Filter(filter).OrderBy(x => x.PlannedDate).ThenBy(x => x.ID).Take(20001).ToListAsync(ct);
        if (rows.Count > 20000)
        { TempData["error"] = "Excel için en fazla 20.000 kayıt alınabilir. Tarih veya arama filtresini daraltın."; return RedirectToAction(nameof(Index), new { filter.Search, filter.StartDate, filter.EndDate, filter.Status, filter.OverdueOnly }); }
        using var workbook = new XLWorkbook();
        var sheet = workbook.Worksheets.Add("Üretim Takip");
        string[] headers = ["Üretilecek Tarih", "Üretimin Adı", "Planlanan Adet", "Üretilen Tarih", "Gerçekleşen Adet", "Toplam Maliyet (KDV Hariç, TL)", "Durum", "Adet Farkı (Gerçekleşen - Planlanan)", "Sorumlu", "Açıklama", "Reçete"];
        for (var i = 0; i < headers.Length; i++) sheet.Cell(1, i + 1).Value = headers[i];
        var number = 2;
        foreach (var row in rows)
        {
            ct.ThrowIfCancellationRequested();
            sheet.Cell(number, 1).Value = row.PlannedDate; sheet.Cell(number, 1).Style.DateFormat.Format = "dd.MM.yyyy";
            sheet.Cell(number, 2).Value = row.ProductionName; sheet.Cell(number, 3).Value = row.PlannedQuantity;
            if (row.ProducedDate.HasValue) { sheet.Cell(number, 4).Value = row.ProducedDate.Value; sheet.Cell(number, 4).Style.DateFormat.Format = "dd.MM.yyyy"; }
            if (row.ActualQuantity.HasValue) { sheet.Cell(number, 5).Value = row.ActualQuantity.Value; sheet.Cell(number, 8).Value = (long)row.ActualQuantity.Value - row.PlannedQuantity; }
            if (row.TotalCostExcludingVat.HasValue) sheet.Cell(number, 6).Value = row.TotalCostExcludingVat.Value;
            sheet.Cell(number, 6).Style.NumberFormat.Format = "#,##0.00";
            sheet.Cell(number, 7).Value = StatusLabel(row.Status) + (IsOpen(row) && row.PlannedDate < ManualProductionEditVM.Today ? " · Gecikti" : "");
            sheet.Cell(number, 9).Value = row.Responsible ?? ""; sheet.Cell(number, 10).Value = row.Notes ?? ""; sheet.Cell(number, 11).Value = row.RecipeLabel ?? "";
            number++;
        }
        sheet.Range(1, 1, Math.Max(1, number - 1), headers.Length).SetAutoFilter();
        sheet.Row(1).Style.Font.Bold = true; sheet.SheetView.FreezeRows(1); sheet.Columns().Width = 22; sheet.Column(2).Width = 45; sheet.Column(10).Width = 60;
        using var output = new MemoryStream(); workbook.SaveAs(output);
        return File(output.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"UretimTakip_{ManualProductionEditVM.Today:yyyyMMdd}.xlsx");
    }

    private async Task<ViewResult> EditViewAsync(ManualProductionEditVM model, CancellationToken ct)
    {
        var recipes = await context.PrdRecipes.AsNoTracking()
            .Where(x => (x.IsDelete != true && x.IsActive != false) || x.ID == model.RecipeId)
            .OrderBy(x => x.Code).ThenBy(x => x.ID)
            .Select(x => new { x.ID, x.Code, x.Name, Inactive = x.IsActive == false || x.IsDelete == true }).ToListAsync(ct);
        model.RecipeOptions = recipes.Select(x => new Microsoft.AspNetCore.Mvc.Rendering.SelectListItem(
            RecipeText(x.Code, x.Name) + (x.Inactive ? " (Pasif)" : ""), x.ID.ToString())).ToList();
        return View("Duzenle", model);
    }
    private static string RecipeText(string code, string name)
    {
        var label = code + " - " + name;
        return label[..Math.Min(450, label.Length)];
    }

    private bool SetVersion(RptManualProduction row, string? encoded)
    {
        byte[] version;
        try { version = Convert.FromBase64String(encoded ?? ""); } catch (FormatException) { return false; }
        if (version.Length != 8) return false;
        context.Entry(row).Property(x => x.Version).OriginalValue = version;
        return true;
    }
    private RptManualProductionHistory History(RptManualProduction row, string? before, string action) => new() {
        Production = row, Action = action, ChangedBy = Actor, ChangedAtUtc = DateTime.UtcNow,
        BeforeJson = before, AfterJson = Snapshot(row)
    };
    private static string Snapshot(RptManualProduction row) => JsonSerializer.Serialize(new {
        row.PlannedDate, row.ProductionName, row.RecipeId, row.RecipeLabel, row.PlannedQuantity, row.ProducedDate, row.ActualQuantity,
        row.TotalCostExcludingVat, row.Status, row.Responsible, row.Notes, row.IsArchived
    });
    public static string StatusLabel(ManualProductionStatus status) => status switch {
        ManualProductionStatus.Planned => "Planlandı", ManualProductionStatus.InProgress => "Üretimde",
        ManualProductionStatus.Completed => "Tamamlandı", ManualProductionStatus.Cancelled => "İptal", _ => ""
    };
}
