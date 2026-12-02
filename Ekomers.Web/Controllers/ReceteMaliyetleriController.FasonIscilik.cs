using System.Globalization;
using Ekomers.Data.Services;
using Ekomers.Models.Entity.Production;
using Ekomers.Models.ViewModels.Production;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace Ekomers.Web.Controllers;

public sealed partial class ReceteMaliyetleriController
{
    private const string LaborCostEditPolicy = "ReferansMaliyetDuzenle";

    [HttpGet, Authorize(Policy = LaborCostEditPolicy)]
    public async Task<IActionResult> FasonIscilik(int? recipeId, CancellationToken ct)
    {
        ViewBag.Modul = "YeniUretim";
        var recipes = await LaborRecipes().OrderBy(x => x.RecipeCode).ToListAsync(ct);
        var model = new RecipeLaborCostVM
        {
            Recipes = recipes.Select(x => new SelectListItem(
                $"{x.RecipeCode} · {x.RecipeName} | {x.ProductCode} - {x.ProductName}",
                x.RecipeId.ToString(CultureInfo.InvariantCulture))).ToList()
        };

        if (recipeId.HasValue)
        {
            var recipe = recipes.SingleOrDefault(x => x.RecipeId == recipeId);
            if (recipe == null)
                return NotFound();

            var now = DateTime.Now;
            var rate = await _context.PrdRecipeLaborRates.AsNoTracking()
                .Where(x => x.RecipeId == recipe.RecipeId && x.UnitId == recipe.UnitId && x.EffectiveAt <= now)
                .OrderByDescending(x => x.EffectiveAt).ThenByDescending(x => x.ID)
                .FirstOrDefaultAsync(ct);

            model.RecipeId = recipe.RecipeId;
            model.UnitId = recipe.UnitId;
            model.UnitName = ProductionUnitNormalizer.DisplayName(recipe.UnitCode, recipe.UnitName);
            model.UnitCostTry = rate?.UnitCostTry;
            model.EffectiveAt = rate?.EffectiveAt;
        }

        return View(model);
    }

    [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = LaborCostEditPolicy)]
    public async Task<IActionResult> FasonIscilikKaydet(int recipeId, int unitId, string? unitCost, CancellationToken ct)
    {
        if (!ModelState.IsValid || recipeId <= 0)
            return BadRequest();

        var recipe = await LaborRecipes().SingleOrDefaultAsync(x => x.RecipeId == recipeId, ct);
        if (recipe == null)
            return NotFound();

        if (recipe.UnitId != unitId)
        {
            TempData["error"] = "Reçetenin üretim birimi değişti. Güncel birim için tutarı yeniden giriniz.";
            return RedirectToAction(nameof(FasonIscilik), new { recipeId });
        }

        if (!decimal.TryParse(unitCost?.Trim().Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var cost) ||
            cost > 999999999999.999999m || decimal.Round(cost, 6) != cost)
        {
            TempData["error"] = "Fason işçilik tutarını sıfır veya pozitif bir sayı olarak, en fazla altı ondalık basamakla giriniz.";
            return RedirectToAction(nameof(FasonIscilik), new { recipeId });
        }

        var user = User.Identity?.Name;
        _context.PrdRecipeLaborRates.Add(new PrdRecipeLaborRate
        {
            RecipeId = recipeId,
            UnitId = unitId,
            UnitCostTry = cost,
            EffectiveAt = DateTime.Now,
            CreatedBy = user?.Length > 256 ? user[..256] : user
        });
        await _context.SaveChangesAsync(ct);
        TempData["success"] = "Fason işçilik maliyeti kaydedildi.";
        return RedirectToAction(nameof(FasonIscilik), new { recipeId });
    }

    private IQueryable<LaborRecipe> LaborRecipes() =>
        from recipe in _context.PrdRecipes.AsNoTracking()
        join product in _context.PrdMaterials.AsNoTracking() on recipe.ProductMaterialId equals product.ID
        from version in _context.PrdRecipeVersions
            .Where(x => x.RecipeId == recipe.ID && x.IsDelete != true)
            .OrderByDescending(x => x.VersionNumber).ThenByDescending(x => x.ID).Take(1)
        join unit in _context.PrdUnits.AsNoTracking() on version.UnitId equals unit.ID
        where recipe.IsDelete != true && product.IsDelete != true
        select new LaborRecipe
        {
            RecipeId = recipe.ID,
            RecipeCode = recipe.Code,
            RecipeName = recipe.Name,
            ProductCode = product.Code,
            ProductName = product.Name,
            UnitId = unit.ID,
            UnitCode = unit.Code,
            UnitName = unit.Name
        };

    private sealed class LaborRecipe
    {
        public int RecipeId { get; init; }
        public string RecipeCode { get; init; } = string.Empty;
        public string RecipeName { get; init; } = string.Empty;
        public string ProductCode { get; init; } = string.Empty;
        public string ProductName { get; init; } = string.Empty;
        public int UnitId { get; init; }
        public string UnitCode { get; init; } = string.Empty;
        public string UnitName { get; init; } = string.Empty;
    }
}
