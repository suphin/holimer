using Ekomers.Data;
using Ekomers.Data.Services;
using Ekomers.Models.Entity.Production;
using Ekomers.Models.Entity.Purchasing;
using Ekomers.Models.Enums;
using Ekomers.Models.ViewModels.Production;
using ClosedXML.Excel;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using System.Globalization;

namespace Ekomers.Web.Controllers;

[Authorize(Policy = "AdminOrUretim")]
public sealed partial class UretimYonetimiController : Controller
{
    private const string PlanningSessionKey="PrdProductionPlanningList";
    private const string EditingPlanHeaderSessionKey="PrdEditingPlanHeaderId";
    private static readonly bool LegacyStockImportEnabled=true;
    private readonly ApplicationDbContext _context;
    private readonly IProductionOrderCleanupService _productionOrderCleanupService;
    public UretimYonetimiController(ApplicationDbContext context,IProductionOrderCleanupService productionOrderCleanupService)
    {
        _context=context;
        _productionOrderCleanupService=productionOrderCleanupService;
    }

    public IActionResult Dashboard() => ModulSayfasi("Üretim Paneli", "Üretim sürecinin genel görünümü bu ekranda yer alacak.");

    [HttpGet]
    public async Task<IActionResult> MalzemeKullanimRaporu(string? search,string materialType="all",string versionScope="active",CancellationToken ct=default)
    {
        ViewBag.Modul="YeniUretim";
        search=string.IsNullOrWhiteSpace(search)?null:search.Trim();
        materialType=materialType is "raw" or "packaging" or "other"?materialType:"all";
        versionScope=versionScope=="all"?"all":"active";
        var model=new MaterialUsageReportVM{Search=search,MaterialType=materialType,VersionScope=versionScope};
        if(string.IsNullOrWhiteSpace(search))return View(model);

        var materialQuery=
            from material in _context.PrdMaterials.AsNoTracking()
            join unit in _context.PrdUnits.AsNoTracking() on material.UnitId equals unit.ID
            where material.IsDelete!=true
                &&_context.PrdRecipeItems.Any(item=>item.MaterialId==material.ID&&item.IsDelete!=true)
                &&(EF.Functions.Like(material.Code,"%"+search+"%")||EF.Functions.Like(material.Name,"%"+search+"%")||(material.LogoCode!=null&&EF.Functions.Like(material.LogoCode,"%"+search+"%")))
                &&(materialType=="all"
                    ||(materialType=="raw"&&material.Type==PrdMaterialType.RawMaterial)
                    ||(materialType=="packaging"&&material.Type==PrdMaterialType.Packaging)
                    ||(materialType=="other"&&material.Type==PrdMaterialType.Other))
            select new MaterialUsageMaterialVM
            {
                MaterialId=material.ID,Code=material.Code,Name=material.Name,Type=material.Type,
                BaseUnit=unit.Code+" - "+unit.Name
            };

        model.TotalMatchedMaterialCount=await materialQuery.CountAsync(ct);
        model.Materials=await materialQuery.OrderBy(x=>x.Code).Take(50).ToListAsync(ct);
        var materialIds=model.Materials.Select(x=>x.MaterialId).ToList();
        if(materialIds.Count==0)return View(model);

        model.Rows=await(
            from item in _context.PrdRecipeItems.AsNoTracking()
            join version in _context.PrdRecipeVersions.AsNoTracking() on item.RecipeVersionId equals version.ID
            join recipe in _context.PrdRecipes.AsNoTracking() on version.RecipeId equals recipe.ID
            join product in _context.PrdMaterials.AsNoTracking() on recipe.ProductMaterialId equals product.ID
            join usageUnit in _context.PrdUnits.AsNoTracking() on item.UnitId equals usageUnit.ID
            join outputUnit in _context.PrdUnits.AsNoTracking() on version.UnitId equals outputUnit.ID
            where materialIds.Contains(item.MaterialId)
                &&item.IsDelete!=true&&version.IsDelete!=true&&recipe.IsDelete!=true&&product.IsDelete!=true
                &&(versionScope=="all"||version.Status==PrdRecipeStatus.Active)
            orderby item.MaterialId,product.Code,recipe.Code,version.VersionNumber descending,item.Sequence
            select new MaterialUsageRowVM
            {
                MaterialId=item.MaterialId,RecipeId=recipe.ID,RecipeVersionId=version.ID,
                RecipeCode=recipe.Code,RecipeName=recipe.Name,ProductCode=product.Code,ProductName=product.Name,
                VersionNumber=version.VersionNumber,VersionStatus=version.Status,BaseQuantity=version.BaseQuantity,
                OutputUnit=outputUnit.Code+" - "+outputUnit.Name,Quantity=item.Quantity,
                UsageUnit=usageUnit.Code+" - "+usageUnit.Name,PlannedWasteRate=item.PlannedWasteRate,
                Sequence=item.Sequence,IsRequired=item.IsRequired,AlternativeGroupCode=item.AlternativeGroupCode,
                Notes=item.Notes,ValidFrom=version.ValidFrom,ValidTo=version.ValidTo
            }).ToListAsync(ct);

        var usageCounts=model.Rows.GroupBy(x=>x.MaterialId).ToDictionary(x=>x.Key,x=>x.Count());
        foreach(var material in model.Materials)material.UsageCount=usageCounts.GetValueOrDefault(material.MaterialId);
        return View(model);
    }

    [HttpGet]
    public async Task<IActionResult> UretilebilirUrunler(string? search,bool onlyProducible=false,CancellationToken ct=default)
    {
        ViewBag.Modul="YeniUretim";
        search=string.IsNullOrWhiteSpace(search)?null:search.Trim();
        var now=DateTime.Now;
        var today=now.Date;

        var recipeRows=await(
            from version in _context.PrdRecipeVersions.AsNoTracking()
            join recipe in _context.PrdRecipes.AsNoTracking() on version.RecipeId equals recipe.ID
            join product in _context.PrdMaterials.AsNoTracking() on recipe.ProductMaterialId equals product.ID
            join outputUnit in _context.PrdUnits.AsNoTracking() on version.UnitId equals outputUnit.ID
            where version.Status==PrdRecipeStatus.Active
                && version.IsDelete!=true
                && recipe.IsDelete!=true
                && product.IsDelete!=true
                && product.IsActive!=false
                && (search==null||EF.Functions.Like(product.Code,"%"+search+"%")||EF.Functions.Like(product.Name,"%"+search+"%")||EF.Functions.Like(recipe.Code,"%"+search+"%")||EF.Functions.Like(recipe.Name,"%"+search+"%"))
            select new
            {
                RecipeId=recipe.ID,
                RecipeCode=recipe.Code,
                RecipeName=recipe.Name,
                ProductCode=product.Code,
                ProductName=product.Name,
                VersionId=version.ID,
                version.VersionNumber,
                version.BaseQuantity,
                OutputUnitId=outputUnit.ID,
                OutputUnitCode=outputUnit.Code,
                OutputUnitName=outputUnit.Name
            }).ToListAsync(ct);
        recipeRows=recipeRows.GroupBy(x=>x.RecipeId).Select(x=>x.OrderByDescending(v=>v.VersionNumber).ThenByDescending(v=>v.VersionId).First()).ToList();

        var versionIds=recipeRows.Select(x=>x.VersionId).ToList();
        var itemRows=await(
            from item in _context.PrdRecipeItems.AsNoTracking()
            join material in _context.PrdMaterials.AsNoTracking() on item.MaterialId equals material.ID
            join itemUnit in _context.PrdUnits.AsNoTracking() on item.UnitId equals itemUnit.ID
            join materialUnit in _context.PrdUnits.AsNoTracking() on material.UnitId equals materialUnit.ID
            where versionIds.Contains(item.RecipeVersionId)
                && item.IsDelete!=true
                && material.IsDelete!=true
                && material.IsActive!=false
            select new
            {
                item.RecipeVersionId,
                MaterialId=material.ID,
                MaterialCode=material.Code,
                MaterialName=material.Name,
                item.Quantity,
                item.PlannedWasteRate,
                ItemUnitId=itemUnit.ID,
                ItemUnitCode=itemUnit.Code,
                ItemUnitName=itemUnit.Name,
                MaterialUnitId=materialUnit.ID,
                MaterialUnitCode=materialUnit.Code,
                MaterialUnitName=materialUnit.Name
            }).ToListAsync(ct);

        var materialIds=itemRows.Select(x=>x.MaterialId).Distinct().ToList();
        var warehouseIds=await _context.PrdWarehouses.AsNoTracking()
            .Where(x=>x.IsDelete!=true&&x.IsActive!=false&&(x.Type==PrdWarehouseType.Main||x.Type==PrdWarehouseType.Production))
            .Select(x=>x.ID).ToListAsync(ct);
        var stockRows=await(
            from movement in _context.PrdStockMovements.AsNoTracking()
            join unit in _context.PrdUnits.AsNoTracking() on movement.UnitId equals unit.ID
            join lot0 in _context.PrdStockLots.AsNoTracking() on movement.StockLotId equals lot0.ID into lotJoin
            from lot in lotJoin.DefaultIfEmpty()
            where materialIds.Contains(movement.MaterialId)
                && warehouseIds.Contains(movement.WarehouseId)
                && movement.IsDelete!=true
                && (movement.StockLotId==null||lot.ExpirationDate==null||lot.ExpirationDate.Value.Year<=1900||lot.ExpirationDate>=today)
            group movement by new{movement.MaterialId,movement.UnitId,unit.Code,unit.Name} into g
            select new{g.Key.MaterialId,g.Key.UnitId,UnitCode=g.Key.Code,UnitName=g.Key.Name,Quantity=g.Sum(x=>x.Direction==PrdStockDirection.In?x.Quantity:-x.Quantity)}).ToListAsync(ct);
        var reservationRows=await(
            from reservation in _context.PrdStockReservations.AsNoTracking()
            join lot in _context.PrdStockLots.AsNoTracking() on reservation.StockLotId equals lot.ID
            join material in _context.PrdMaterials.AsNoTracking() on reservation.MaterialId equals material.ID
            join unit in _context.PrdUnits.AsNoTracking() on material.UnitId equals unit.ID
            where materialIds.Contains(reservation.MaterialId)
                && warehouseIds.Contains(reservation.WarehouseId)
                && reservation.IsDelete!=true
                && (reservation.Status==PrdReservationStatus.Active||reservation.Status==PrdReservationStatus.PartiallyUsed)
                && (lot.ExpirationDate==null||lot.ExpirationDate.Value.Year<=1900||lot.ExpirationDate>=today)
            group reservation by new{reservation.MaterialId,material.UnitId,unit.Code,unit.Name} into g
            select new{g.Key.MaterialId,g.Key.UnitId,UnitCode=g.Key.Code,UnitName=g.Key.Name,Quantity=g.Sum(x=>x.ReservedQuantity-x.UsedQuantity-x.ReleasedQuantity)}).ToListAsync(ct);
        var conversionRules=await(
            from conversion in _context.PrdUnitConversions.AsNoTracking()
            join fromUnit in _context.PrdUnits.AsNoTracking() on conversion.FromUnitId equals fromUnit.ID
            join toUnit in _context.PrdUnits.AsNoTracking() on conversion.ToUnitId equals toUnit.ID
            where conversion.IsDelete!=true&&conversion.IsActive!=false&&conversion.Factor>0
            select new CapacityUnitConversionRule
            {
                MaterialId=conversion.MaterialId,
                FromUnitId=fromUnit.ID,
                FromCode=fromUnit.Code,
                FromName=fromUnit.Name,
                ToUnitId=toUnit.ID,
                ToCode=toUnit.Code,
                ToName=toUnit.Name,
                Factor=conversion.Factor
            }).ToListAsync(ct);

        var model=new ProductionCapacityReportVM
        {
            Search=search,
            OnlyProducible=onlyProducible,
            CalculationDate=now,
            WarehouseCount=warehouseIds.Count
        };
        foreach(var recipe in recipeRows.OrderBy(x=>x.ProductCode))
        {
            var product=new ProductionCapacityProductVM
            {
                RecipeVersionId=recipe.VersionId,
                RecipeCode=recipe.RecipeCode,
                RecipeName=recipe.RecipeName,
                ProductCode=recipe.ProductCode,
                ProductName=recipe.ProductName,
                VersionNumber=recipe.VersionNumber,
                BaseQuantity=recipe.BaseQuantity,
                Unit=ProductionUnitNormalizer.DisplayName(ProductionUnitNormalizer.CanonicalCode(recipe.OutputUnitCode,recipe.OutputUnitName),recipe.OutputUnitName),
                IsWholeNumberUnit=ProductionUnitNormalizer.CanonicalCode(recipe.OutputUnitCode,recipe.OutputUnitName)=="ADET"
            };
            var recipeItems=itemRows.Where(x=>x.RecipeVersionId==recipe.VersionId).ToList();
            if(recipe.BaseQuantity<=0||recipeItems.Count==0)
            {
                product.HasCalculationIssue=true;
                product.CalculationIssue=recipe.BaseQuantity<=0?"Reçete baz miktarı sıfır veya geçersiz.":"Aktif reçetede malzeme kalemi bulunmuyor.";
                model.Products.Add(product);
                continue;
            }

            foreach(var materialGroup in recipeItems.GroupBy(x=>new{x.MaterialId,x.MaterialCode,x.MaterialName,x.MaterialUnitId,x.MaterialUnitCode,x.MaterialUnitName}))
            {
                var conversionIssue=false;
                var requiredForBaseQuantity=0m;
                foreach(var item in materialGroup)
                {
                    var quantityWithWaste=item.Quantity*(1m+item.PlannedWasteRate/100m);
                    if(!TryConvertCapacityQuantity(quantityWithWaste,item.MaterialId,conversionRules,item.ItemUnitId,item.ItemUnitCode,item.ItemUnitName,item.MaterialUnitId,item.MaterialUnitCode,item.MaterialUnitName,out var converted))
                    {
                        conversionIssue=true;
                        continue;
                    }
                    requiredForBaseQuantity+=converted;
                }

                var physical=0m;
                foreach(var stock in stockRows.Where(x=>x.MaterialId==materialGroup.Key.MaterialId))
                {
                    if(!TryConvertCapacityQuantity(stock.Quantity,materialGroup.Key.MaterialId,conversionRules,stock.UnitId,stock.UnitCode,stock.UnitName,materialGroup.Key.MaterialUnitId,materialGroup.Key.MaterialUnitCode,materialGroup.Key.MaterialUnitName,out var converted))
                    {
                        conversionIssue=true;
                        continue;
                    }
                    physical+=converted;
                }
                var reserved=reservationRows.Where(x=>x.MaterialId==materialGroup.Key.MaterialId).Sum(x=>x.Quantity);
                var available=Math.Max(0,physical-reserved);
                var requiredPerProductUnit=requiredForBaseQuantity/recipe.BaseQuantity;
                var supported=!conversionIssue&&requiredPerProductUnit>0?available/requiredPerProductUnit:0;
                product.Materials.Add(new ProductionCapacityMaterialVM
                {
                    MaterialId=materialGroup.Key.MaterialId,
                    MaterialCode=materialGroup.Key.MaterialCode,
                    MaterialName=materialGroup.Key.MaterialName,
                    Unit=ProductionUnitNormalizer.DisplayName(ProductionUnitNormalizer.CanonicalCode(materialGroup.Key.MaterialUnitCode,materialGroup.Key.MaterialUnitName),materialGroup.Key.MaterialUnitName),
                    RequiredPerProductUnit=requiredPerProductUnit,
                    PhysicalStockQuantity=physical,
                    ReservedQuantity=Math.Max(0,reserved),
                    AvailableStockQuantity=available,
                    SupportedProductionQuantity=supported,
                    HasConversionIssue=conversionIssue
                });
            }

            if(product.Materials.Count==0||product.Materials.Any(x=>x.HasConversionIssue||x.RequiredPerProductUnit<=0))
            {
                product.HasCalculationIssue=true;
                product.CalculationIssue=product.Materials.Count==0?"Hesaplanabilir reçete kalemi bulunmuyor.":"Bir veya daha fazla malzemenin birim dönüşümü eksik ya da tüketim miktarı geçersiz.";
                product.MaximumProductionQuantity=0;
            }
            else
            {
                var theoreticalMaximum=product.Materials.Min(x=>x.SupportedProductionQuantity);
                product.MaximumProductionQuantity=product.IsWholeNumberUnit
                    ? Math.Floor(Math.Max(0,theoreticalMaximum))
                    : Math.Floor(Math.Max(0,theoreticalMaximum)*1_000_000m)/1_000_000m;
                var tolerance=Math.Max(0.000001m,theoreticalMaximum*0.000001m);
                foreach(var material in product.Materials)
                    material.IsLimiting=Math.Abs(material.SupportedProductionQuantity-theoreticalMaximum)<=tolerance;
            }
            model.Products.Add(product);
        }
        if(onlyProducible)model.Products=model.Products.Where(x=>x.MaximumProductionQuantity>0&&!x.HasCalculationIssue).ToList();
        return View(model);
    }

    [HttpGet]
    public async Task<IActionResult> Depolar(CancellationToken ct)
    {
        ViewBag.Modul="YeniUretim";
        var model=await _context.PrdWarehouses.AsNoTracking().Where(x=>x.IsDelete!=true).OrderBy(x=>x.Type).ThenBy(x=>x.Code).Select(x=>new WarehouseListVM{Id=x.ID,Code=x.Code,Name=x.Name,Type=x.Type,Description=x.Description,IsActive=x.IsActive!=false,LotCount=_context.PrdStockLots.Count(l=>l.WarehouseId==x.ID&&l.IsDelete!=true),MovementCount=_context.PrdStockMovements.Count(m=>m.WarehouseId==x.ID&&m.IsDelete!=true)}).ToListAsync(ct);
        return View(model);
    }

    [HttpGet,Authorize(Roles="Admin")]
    public IActionResult DepoYeni()
    {
        ViewBag.Modul="YeniUretim";FillWarehouseTypes();return View("DepoForm",new WarehouseFormVM{IsActive=true});
    }

    [HttpPost,ValidateAntiForgeryToken,Authorize(Roles="Admin")]
    public async Task<IActionResult> DepoYeni(WarehouseFormVM model,CancellationToken ct)
    {
        ViewBag.Modul="YeniUretim";NormalizeWarehouseForm(model);await ValidateWarehouseForm(model,null,ct);
        if(!ModelState.IsValid){FillWarehouseTypes();return View("DepoForm",model);}
        var now=DateTime.Now;_context.PrdWarehouses.Add(new PrdWarehouse{Code=model.Code,Name=model.Name,Type=model.Type,Description=model.Description,IsActive=model.IsActive,IsDelete=false,CreateDate=now,CreateUserID=User.Identity?.Name});
        await _context.SaveChangesAsync(ct);TempData["success"]=$"{model.Code} kodlu depo oluşturuldu.";return RedirectToAction(nameof(Depolar));
    }

    [HttpGet,Authorize(Roles="Admin")]
    public async Task<IActionResult> DepoDuzenle(int id,CancellationToken ct)
    {
        ViewBag.Modul="YeniUretim";var model=await _context.PrdWarehouses.AsNoTracking().Where(x=>x.ID==id&&x.IsDelete!=true).Select(x=>new WarehouseFormVM{Id=x.ID,Code=x.Code,Name=x.Name,Type=x.Type,Description=x.Description,IsActive=x.IsActive!=false}).FirstOrDefaultAsync(ct);if(model==null)return NotFound();
        FillWarehouseTypes();return View("DepoForm",model);
    }

    [HttpPost,ValidateAntiForgeryToken,Authorize(Roles="Admin")]
    public async Task<IActionResult> DepoDuzenle(WarehouseFormVM model,CancellationToken ct)
    {
        ViewBag.Modul="YeniUretim";var warehouse=await _context.PrdWarehouses.FirstOrDefaultAsync(x=>x.ID==model.Id&&x.IsDelete!=true,ct);if(warehouse==null)return NotFound();
        NormalizeWarehouseForm(model);await ValidateWarehouseForm(model,model.Id,ct);
        if(warehouse.Type!=model.Type)
        {
            var isUsed=await _context.PrdStockMovements.AnyAsync(x=>x.WarehouseId==model.Id&&x.IsDelete!=true,ct)||await _context.PrdProductionOrders.AnyAsync(x=>(x.SourceWarehouseId==model.Id||x.ProductionWarehouseId==model.Id)&&x.IsDelete!=true,ct)||await _context.PrdWarehouseTasks.AnyAsync(x=>(x.SourceWarehouseId==model.Id||x.TargetWarehouseId==model.Id)&&x.IsDelete!=true,ct);
            if(isUsed)ModelState.AddModelError(nameof(model.Type),"Hareket veya üretim kaydı bulunan deponun türü değiştirilemez.");
        }
        if(!ModelState.IsValid){FillWarehouseTypes();return View("DepoForm",model);}
        warehouse.Code=model.Code;warehouse.Name=model.Name;warehouse.Type=model.Type;warehouse.Description=model.Description;warehouse.IsActive=model.IsActive;warehouse.UpdateDate=DateTime.Now;warehouse.UpdateUserID=User.Identity?.Name;
        await _context.SaveChangesAsync(ct);TempData["success"]=$"{model.Code} kodlu depo güncellendi.";return RedirectToAction(nameof(Depolar));
    }

    [HttpGet]
    public async Task<IActionResult> Stoklar(string? code,string? name,int? warehouseId,CancellationToken ct)
    {
        ViewBag.Modul="YeniUretim";
        return View(await BuildStockReportModel(code,name,warehouseId,true,ct));
    }

    [HttpGet]
    public async Task<IActionResult> StokHareketleri(int materialId,int warehouseId,CancellationToken ct)
    {
        ViewBag.Modul="YeniUretim";
        var header=await(from material in _context.PrdMaterials.AsNoTracking()
                         join warehouse in _context.PrdWarehouses.AsNoTracking() on warehouseId equals warehouse.ID
                         join unit in _context.PrdUnits.AsNoTracking() on material.UnitId equals unit.ID
                         where material.ID==materialId&&material.IsDelete!=true&&warehouse.IsDelete!=true
                         select new{Material=material,Warehouse=warehouse,UnitCode=unit.Code,UnitName=unit.Name}).FirstOrDefaultAsync(ct);
        if(header==null)return NotFound();

        var totalRows=await _context.PrdStockMovements.AsNoTracking()
            .Where(x=>x.MaterialId==materialId&&x.WarehouseId==warehouseId&&x.IsDelete!=true)
            .Select(x=>new{x.UnitId,x.Direction,x.Quantity}).ToListAsync(ct);
        decimal incoming=0,outgoing=0;string? conversionError=null;
        try
        {
            var converter=await ProductionStockUnitConverter.LoadAsync(_context,[materialId],ct);
            incoming=totalRows.Where(x=>x.Direction==PrdStockDirection.In).Sum(x=>converter.Quantity(materialId,x.UnitId,x.Quantity));
            outgoing=totalRows.Where(x=>x.Direction==PrdStockDirection.Out).Sum(x=>converter.Quantity(materialId,x.UnitId,x.Quantity));
        }
        catch(InvalidOperationException ex){conversionError=ex.Message;}
        catch(OverflowException){conversionError="Stok miktarı desteklenen aralığı aşıyor.";}

        var movementRows=await(from movement in _context.PrdStockMovements.AsNoTracking()
                            join unit in _context.PrdUnits.AsNoTracking() on movement.UnitId equals unit.ID
                            join lot0 in _context.PrdStockLots.AsNoTracking() on movement.StockLotId equals lot0.ID into lotJoin
                            from lot in lotJoin.DefaultIfEmpty()
                            join line0 in _context.PrdInventoryDocumentLines.AsNoTracking() on movement.InventoryDocumentLineId equals (int?)line0.ID into lineJoin
                            from line in lineJoin.DefaultIfEmpty()
                            join document0 in _context.PrdInventoryDocuments.AsNoTracking() on movement.InventoryDocumentId equals (int?)document0.ID into documentJoin
                            from document in documentJoin.DefaultIfEmpty()
                            where movement.MaterialId==materialId&&movement.WarehouseId==warehouseId&&movement.IsDelete!=true
                            orderby movement.MovementDate descending,movement.ID descending
                            select new { UnitCode=unit.Code,UnitName=unit.Name,Item=new ProductionStockMovementHistoryItemVM
                            {
                                Id=movement.ID,
                                MovementDate=movement.MovementDate,
                                Direction=movement.Direction,
                                MovementType=movement.MovementType,
                                Quantity=movement.Quantity,
                                Unit=unit.Name,
                                UnitCost=movement.UnitCost,
                                TotalCost=movement.TotalCost,
                                DocumentNumber=movement.DocumentNumber,
                                InventoryDocumentId=movement.InventoryDocumentId,
                                LotNumber=line!=null&&line.LotNumber!=null?line.LotNumber:(lot==null?null:lot.LotNumber),
                                ProductionDate=line!=null&&line.ProductionDate.HasValue?line.ProductionDate:(lot==null?null:lot.ProductionDate),
                                ExpirationDate=line!=null&&line.ExpirationDate.HasValue?line.ExpirationDate:(lot==null?null:lot.ExpirationDate),
                                MovementDescription=movement.Description,
                                LineNotes=line==null?null:line.Notes,
                                DocumentNotes=document==null?null:document.Notes
                            }}).Take(10).ToListAsync(ct);
        var movements=movementRows.Select(x=>
        {
            x.Item.Unit=ProductionUnitNormalizer.DisplayName(x.UnitCode,x.UnitName);
            return x.Item;
        }).ToList();

        return View(new ProductionStockMovementHistoryVM
        {
            MaterialId=header.Material.ID,
            WarehouseId=header.Warehouse.ID,
            MaterialCode=header.Material.Code,
            MaterialName=header.Material.Name,
            WarehouseCode=header.Warehouse.Code,
            WarehouseName=header.Warehouse.Name,
            Unit=ProductionUnitNormalizer.DisplayName(header.UnitCode,header.UnitName),
            Error=conversionError,
            IncomingQuantity=incoming,
            OutgoingQuantity=outgoing,
            Movements=movements
        });
    }

    [HttpGet]
    public async Task<IActionResult> StoklariExcelAktar(string? code,string? name,int? warehouseId,CancellationToken ct)
    {
        var model=await BuildStockReportModel(code,name,warehouseId,true,ct);
        if(model.Error!=null)return BadRequest(model.Error);
        using var workbook=new XLWorkbook();

        var summarySheet=workbook.Worksheets.Add("Özet");
        summarySheet.Cell("A1").Value="Malzeme Stok Durumu";
        summarySheet.Range("A1:D1").Merge().Style.Font.SetBold().Font.SetFontSize(16);
        summarySheet.Cell("A2").Value="Rapor tarihi";summarySheet.Cell("B2").Value=DateTime.Now;summarySheet.Cell("B2").Style.DateFormat.Format="dd.MM.yyyy HH:mm";
        summarySheet.Cell("A3").Value="Malzeme kodu filtresi";summarySheet.Cell("B3").Value=string.IsNullOrWhiteSpace(model.Code)?"Tümü":model.Code;
        summarySheet.Cell("A4").Value="Malzeme adı filtresi";summarySheet.Cell("B4").Value=string.IsNullOrWhiteSpace(model.Name)?"Tümü":model.Name;
        var selectedWarehouse=warehouseId.HasValue?model.Warehouses.FirstOrDefault(x=>x.Value==warehouseId.Value.ToString())?.Text:null;
        summarySheet.Cell("A5").Value="Depo filtresi";summarySheet.Cell("B5").Value=warehouseId.HasValue?selectedWarehouse??"Bulunamadı":"Tümü";
        summarySheet.Cell("A7").Value="Malzeme çeşidi";summarySheet.Cell("B7").Value=model.MaterialCount;
        summarySheet.Cell("A8").Value="Stok maliyeti (TRY)";summarySheet.Cell("B8").Value=model.TotalStockValue;
        summarySheet.Cell("A9").Value="Toplam giriş";summarySheet.Cell("B9").Value=model.TotalIncoming;
        summarySheet.Cell("A10").Value="Toplam çıkış";summarySheet.Cell("B10").Value=model.TotalOutgoing;
        summarySheet.Cell("A11").Value="Kritik stok malzemesi";summarySheet.Cell("B11").Value=model.CriticalMaterialCount;
        summarySheet.Range("A7:A11").Style.Font.SetBold();
        summarySheet.Range("B8:B10").Style.NumberFormat.Format="#,##0.00";
        var summaryRow=13;
        summarySheet.Cell(summaryRow,1).Value="Birim";summarySheet.Cell(summaryRow,2).Value="Toplam bakiye";
        StyleExcelHeader(summarySheet.Range(summaryRow,1,summaryRow,2));
        foreach(var unitSummary in model.UnitSummaries)
        {
            summaryRow++;summarySheet.Cell(summaryRow,1).Value=unitSummary.Unit;summarySheet.Cell(summaryRow,2).Value=unitSummary.Quantity;
        }
        if(summaryRow>13)summarySheet.Range(14,2,summaryRow,2).Style.NumberFormat.Format="#,##0.######";
        summarySheet.Columns().AdjustToContents();

        var stockSheet=workbook.Worksheets.Add("Stok Durumu");
        var stockHeaders=new[]{"Depo Kodu","Depo Adı","Malzeme Kodu","Malzeme Adı","Birim","Giren","Çıkan","Kalan","Birim Maliyet (TRY)","Toplam Maliyet (TRY)","Kritik Miktar","Kritik Stok"};
        for(var column=0;column<stockHeaders.Length;column++)stockSheet.Cell(1,column+1).Value=stockHeaders[column];
        StyleExcelHeader(stockSheet.Range(1,1,1,stockHeaders.Length));
        var stockRow=1;
        foreach(var item in model.Items)
        {
            stockRow++;
            stockSheet.Cell(stockRow,1).Value=item.WarehouseCode;stockSheet.Cell(stockRow,2).Value=item.WarehouseName;
            stockSheet.Cell(stockRow,3).Value=item.MaterialCode;stockSheet.Cell(stockRow,4).Value=item.MaterialName;stockSheet.Cell(stockRow,5).Value=item.Unit;
            stockSheet.Cell(stockRow,6).Value=item.IncomingQuantity;stockSheet.Cell(stockRow,7).Value=item.OutgoingQuantity;stockSheet.Cell(stockRow,8).Value=item.RemainingQuantity;
            stockSheet.Cell(stockRow,9).Value=item.UnitCost;stockSheet.Cell(stockRow,10).Value=item.TotalCost;
            if(item.CriticalQuantity.HasValue)stockSheet.Cell(stockRow,11).Value=item.CriticalQuantity.Value;
            stockSheet.Cell(stockRow,12).Value=item.IsCritical?"Evet":"Hayır";
            if(item.IsCritical)stockSheet.Range(stockRow,1,stockRow,stockHeaders.Length).Style.Fill.BackgroundColor=XLColor.LightPink;
        }
        if(stockRow>1)
        {
            stockSheet.Range(2,6,stockRow,8).Style.NumberFormat.Format="#,##0.######";
            stockSheet.Range(2,9,stockRow,9).Style.NumberFormat.Format="#,##0.000000";
            stockSheet.Range(2,10,stockRow,10).Style.NumberFormat.Format="#,##0.00";
            stockSheet.Range(2,11,stockRow,11).Style.NumberFormat.Format="#,##0.######";
            stockSheet.Range(1,1,stockRow,stockHeaders.Length).CreateTable();
        }
        stockSheet.SheetView.FreezeRows(1);stockSheet.Columns().AdjustToContents();

        var lotSheet=workbook.Worksheets.Add("Lot Detayı");
        var lotHeaders=new[]{"Depo Kodu","Depo Adı","Malzeme Kodu","Malzeme Adı","Lot","Son Kullanma Tarihi","Birim","Bakiye","Birim Maliyet (TRY)","Stok Değeri (TRY)","Durum"};
        for(var column=0;column<lotHeaders.Length;column++)lotSheet.Cell(1,column+1).Value=lotHeaders[column];
        StyleExcelHeader(lotSheet.Range(1,1,1,lotHeaders.Length));
        var lotRow=1;
        foreach(var item in model.Lots)
        {
            lotRow++;
            var expired=item.ExpirationDate.HasValue&&item.ExpirationDate.Value.Date<DateTime.Today;
            lotSheet.Cell(lotRow,1).Value=item.WarehouseCode;lotSheet.Cell(lotRow,2).Value=item.WarehouseName;
            lotSheet.Cell(lotRow,3).Value=item.MaterialCode;lotSheet.Cell(lotRow,4).Value=item.MaterialName;lotSheet.Cell(lotRow,5).Value=item.LotNumber;
            if(item.ExpirationDate.HasValue)lotSheet.Cell(lotRow,6).Value=item.ExpirationDate.Value;
            lotSheet.Cell(lotRow,7).Value=item.Unit;lotSheet.Cell(lotRow,8).Value=item.Quantity;lotSheet.Cell(lotRow,9).Value=item.UnitCost;lotSheet.Cell(lotRow,10).Value=item.TotalCost;
            lotSheet.Cell(lotRow,11).Value=expired?"Süresi Geçmiş":"Geçerli";
            if(expired)lotSheet.Range(lotRow,1,lotRow,lotHeaders.Length).Style.Fill.BackgroundColor=XLColor.LightPink;
        }
        if(lotRow>1)
        {
            lotSheet.Range(2,6,lotRow,6).Style.DateFormat.Format="dd.MM.yyyy";
            lotSheet.Range(2,8,lotRow,8).Style.NumberFormat.Format="#,##0.######";
            lotSheet.Range(2,9,lotRow,9).Style.NumberFormat.Format="#,##0.000000";
            lotSheet.Range(2,10,lotRow,10).Style.NumberFormat.Format="#,##0.00";
            lotSheet.Range(1,1,lotRow,lotHeaders.Length).CreateTable();
        }
        lotSheet.SheetView.FreezeRows(1);lotSheet.Columns().AdjustToContents();

        using var stream=new MemoryStream();workbook.SaveAs(stream);
        return File(stream.ToArray(),"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",$"uretim-stoklari-{DateTime.Now:yyyyMMdd-HHmm}.xlsx");
    }

    private async Task<ProductionStockReportVM> BuildStockReportModel(string? code,string? name,int? warehouseId,bool includeWarehouseOptions,CancellationToken ct)
    {
        code=code?.Trim();name=name?.Trim();
        var model=new ProductionStockReportVM{Code=code,Name=name,WarehouseId=warehouseId};
        if(includeWarehouseOptions)model.Warehouses=await _context.PrdWarehouses.AsNoTracking().Where(x=>x.IsDelete!=true&&x.IsActive!=false).OrderBy(x=>x.Type).ThenBy(x=>x.Code).Select(x=>new SelectListItem(x.Code+" - "+x.Name,x.ID.ToString())).ToListAsync(ct);
        var rawRows=await(from movement in _context.PrdStockMovements.AsNoTracking()
                       join material in _context.PrdMaterials.AsNoTracking() on movement.MaterialId equals material.ID
                       join warehouse in _context.PrdWarehouses.AsNoTracking() on movement.WarehouseId equals warehouse.ID
                       join lot0 in _context.PrdStockLots.AsNoTracking() on movement.StockLotId equals lot0.ID into lotJoin
                       from lot in lotJoin.DefaultIfEmpty()
                       where movement.IsDelete!=true&&material.IsDelete!=true&&warehouse.IsDelete!=true
                         &&(!warehouseId.HasValue||movement.WarehouseId==warehouseId.Value)
                         &&(string.IsNullOrEmpty(code)||EF.Functions.Like(material.Code,"%"+code+"%"))
                         &&(string.IsNullOrEmpty(name)||EF.Functions.Like(material.Name,"%"+name+"%"))
                       select new{movement.MaterialId,movement.WarehouseId,movement.UnitId,MaterialCode=material.Code,MaterialName=material.Name,material.CriticalQuantity,WarehouseCode=warehouse.Code,WarehouseName=warehouse.Name,LotNumber=lot==null?string.Empty:lot.LotNumber,ExpirationDate=lot==null?(DateTime?)null:lot.ExpirationDate,movement.Direction,movement.Quantity,movement.TotalCost}).ToListAsync(ct);
        try
        {
        var converter=await ProductionStockUnitConverter.LoadAsync(_context,rawRows.Select(x=>x.MaterialId).Distinct().ToList(),ct);
        var rows=rawRows.Select(x=>new{x.MaterialId,x.WarehouseId,x.MaterialCode,x.MaterialName,x.CriticalQuantity,x.WarehouseCode,x.WarehouseName,x.LotNumber,x.ExpirationDate,x.Direction,Quantity=converter.Quantity(x.MaterialId,x.UnitId,x.Quantity),x.TotalCost,Unit=converter.BaseUnitName(x.MaterialId)}).ToList();
        model.Items=rows.GroupBy(x=>new{x.MaterialId,x.WarehouseId,x.MaterialCode,x.MaterialName,x.CriticalQuantity,x.WarehouseCode,x.WarehouseName,x.Unit}).Select(g=>
        {
            var incoming=g.Where(x=>x.Direction==PrdStockDirection.In).Sum(x=>x.Quantity);var outgoing=g.Where(x=>x.Direction==PrdStockDirection.Out).Sum(x=>x.Quantity);var remaining=incoming-outgoing;var totalCost=g.Sum(x=>x.Direction==PrdStockDirection.In?x.TotalCost:-x.TotalCost);
            return new ProductionStockReportItemVM{MaterialId=g.Key.MaterialId,WarehouseId=g.Key.WarehouseId,MaterialCode=g.Key.MaterialCode,MaterialName=g.Key.MaterialName,CriticalQuantity=g.Key.CriticalQuantity,WarehouseCode=g.Key.WarehouseCode,WarehouseName=g.Key.WarehouseName,Unit=g.Key.Unit,IncomingQuantity=incoming,OutgoingQuantity=outgoing,RemainingQuantity=remaining,TotalCost=totalCost,UnitCost=remaining==0?0:totalCost/remaining};
        }).Where(x=>x.RemainingQuantity!=0||x.TotalCost!=0).OrderBy(x=>x.WarehouseCode).ThenBy(x=>x.MaterialCode).ToList();
        model.UnitSummaries=model.Items.GroupBy(x=>x.Unit).Select(g=>new ProductionStockUnitSummaryVM{Unit=g.Key,Quantity=g.Sum(x=>x.RemainingQuantity)}).OrderBy(x=>x.Unit).ToList();
        model.Lots=rows.GroupBy(x=>new{x.MaterialId,x.MaterialCode,x.MaterialName,x.WarehouseCode,x.WarehouseName,x.LotNumber,x.ExpirationDate,x.Unit}).Select(g=>{var quantity=g.Sum(x=>x.Direction==PrdStockDirection.In?x.Quantity:-x.Quantity);var totalCost=g.Sum(x=>x.Direction==PrdStockDirection.In?x.TotalCost:-x.TotalCost);return new ProductionStockBalanceVM{MaterialId=g.Key.MaterialId,MaterialCode=g.Key.MaterialCode,MaterialName=g.Key.MaterialName,WarehouseCode=g.Key.WarehouseCode,WarehouseName=g.Key.WarehouseName,LotNumber=g.Key.LotNumber,ExpirationDate=g.Key.ExpirationDate,Unit=g.Key.Unit,Quantity=quantity,TotalCost=totalCost,UnitCost=quantity==0?0:totalCost/quantity};}).Where(x=>x.Quantity!=0||x.TotalCost!=0).OrderBy(x=>x.WarehouseCode).ThenBy(x=>x.MaterialCode).ThenBy(x=>x.ExpirationDate).ToList();
        }
        catch(InvalidOperationException ex){model.Error=ex.Message;model.Items=[];model.Lots=[];model.UnitSummaries=[];}
        catch(OverflowException){model.Error="Dönüştürülmüş stok toplamları desteklenen aralığı aşıyor.";model.Items=[];model.Lots=[];model.UnitSummaries=[];}
        return model;
    }

    private static void StyleExcelHeader(IXLRange range)
    {
        range.Style.Font.SetBold().Font.SetFontColor(XLColor.White);
        range.Style.Fill.SetBackgroundColor(XLColor.FromHtml("#3699FF"));
        range.Style.Alignment.SetVertical(XLAlignmentVerticalValues.Center);
    }

    [HttpGet,Authorize(Roles="Admin")]
    public async Task<IActionResult> MevcutStokAktar(int? legacyWarehouseId,int? targetWarehouseId,CancellationToken ct)
    {
        ViewBag.Modul="YeniUretim";ViewBag.ImportEnabled=LegacyStockImportEnabled;return View(await BuildLegacyStockImportModel(legacyWarehouseId,targetWarehouseId,ct));
    }

    [HttpPost,ValidateAntiForgeryToken,Authorize(Roles="Admin")]
    public async Task<IActionResult> MevcutStokAktar(int legacyWarehouseId,int targetWarehouseId,bool confirmImport,CancellationToken ct)
    {
        if(!LegacyStockImportEnabled){TempData["error"]="Mevcut stok aktarımı şu anda kapalıdır.";return RedirectToAction(nameof(Stoklar));}
        ViewBag.Modul="YeniUretim";ViewBag.ImportEnabled=LegacyStockImportEnabled;var model=await BuildLegacyStockImportModel(legacyWarehouseId,targetWarehouseId,ct);
        if(!confirmImport)ModelState.AddModelError(string.Empty,"Aktarım onay kutusunu işaretleyiniz.");
        if(model.AlreadyImported)ModelState.AddModelError(string.Empty,"Bu eski depo, seçilen yeni depoya daha önce aktarılmış.");
        if(model.ImportableCount==0)ModelState.AddModelError(string.Empty,"Malzeme ve maliyet bilgisi eşleşen, aktarılabilir stok kalemi bulunamadı.");
        if(!ModelState.IsValid)return View(model);
        var target=await _context.PrdWarehouses.FirstOrDefaultAsync(x=>x.ID==targetWarehouseId&&x.IsActive!=false&&x.IsDelete!=true,ct);if(target==null){ModelState.AddModelError(string.Empty,"Hedef depo bulunamadı.");return View(model);}
        var matched=model.Lines.Where(x=>x.PrdMaterialId.HasValue&&x.UnitCost.HasValue&&x.Quantity>0).ToList();var materialIds=matched.Select(x=>x.PrdMaterialId!.Value).Distinct().ToList();var materials=await _context.PrdMaterials.Where(x=>materialIds.Contains(x.ID)&&x.IsDelete!=true).ToDictionaryAsync(x=>x.ID,ct);
        var existingLots=await _context.PrdStockLots.Where(x=>x.WarehouseId==targetWarehouseId&&materialIds.Contains(x.MaterialId)&&x.IsDelete!=true).ToListAsync(ct);var now=DateTime.Now;var user=User.Identity?.Name;var documentNumber=$"DEVIR-{legacyWarehouseId}-{targetWarehouseId}-{now:yyyyMMddHHmmss}";
        await using var transaction=await _context.Database.BeginTransactionAsync(ct);
        var inventoryDocument=new PrdInventoryDocument{DocumentNumber=documentNumber,Type=PrdInventoryDocumentType.Opening,Status=PrdInventoryDocumentStatus.Posted,DocumentDate=now.Date,PostingDate=now,PostedUserId=user,TargetWarehouseId=targetWarehouseId,CurrencyCode="TRY",ExchangeRate=1,TotalCost=matched.Sum(x=>x.TotalCost??0),SourceDocumentType="LegacyWarehouse",SourceDocumentId=legacyWarehouseId,Notes="Eski portal stoklarından maliyetli başlangıç aktarımı",IsActive=true,IsDelete=false,CreateDate=now,CreateUserID=user};
        _context.PrdInventoryDocuments.Add(inventoryDocument);
        var lotMap=new Dictionary<string,PrdStockLot>(StringComparer.OrdinalIgnoreCase);
        foreach(var existing in existingLots)lotMap[$"{existing.MaterialId}|{existing.LotNumber}"]=existing;
        foreach(var line in matched)
        {
            var materialId=line.PrdMaterialId!.Value;var lotNumber=string.IsNullOrWhiteSpace(line.LotNumber)?$"DEVIR-{line.LegacyMaterialId}":line.LotNumber.Trim();if(lotNumber.Length>100)lotNumber=lotNumber[..100];var key=$"{materialId}|{lotNumber}";
            if(!lotMap.ContainsKey(key)){var lot=new PrdStockLot{MaterialId=materialId,WarehouseId=targetWarehouseId,LotNumber=lotNumber,ExpirationDate=line.ExpirationDate,IsActive=true,IsDelete=false,CreateDate=now,CreateUserID=user};_context.PrdStockLots.Add(lot);lotMap[key]=lot;}
        }
        foreach(var materialGroup in matched.GroupBy(x=>x.PrdMaterialId!.Value))
        {
            var material=materials[materialGroup.Key];var critical=materialGroup.Select(x=>x.CriticalQuantity).FirstOrDefault(x=>x.HasValue&&x.Value>0);
            if(!material.CriticalQuantity.HasValue&&critical.HasValue)material.CriticalQuantity=critical.Value;
        }
        await _context.SaveChangesAsync(ct);
        var sequence=0;var documentLines=new List<(LegacyStockImportLineVM Source,PrdInventoryDocumentLine Line)>();
        foreach(var source in matched)
        {
            var materialId=source.PrdMaterialId!.Value;var lotNumber=string.IsNullOrWhiteSpace(source.LotNumber)?$"DEVIR-{source.LegacyMaterialId}":source.LotNumber.Trim();if(lotNumber.Length>100)lotNumber=lotNumber[..100];var lot=lotMap[$"{materialId}|{lotNumber}"];
            var line=new PrdInventoryDocumentLine{InventoryDocumentId=inventoryDocument.ID,Sequence=++sequence,MaterialId=materialId,UnitId=materials[materialId].UnitId,TargetStockLotId=lot.ID,LotNumber=lotNumber,ExpirationDate=source.ExpirationDate,Quantity=source.Quantity,OriginalUnitCost=source.UnitCost,CurrencyCode="TRY",ExchangeRate=1,UnitCost=source.UnitCost!.Value,TotalCost=source.TotalCost!.Value,CostSource=PrdStockCostSource.LegacyImport,Notes=source.CostSource,IsActive=true,IsDelete=false,CreateDate=now,CreateUserID=user};
            _context.PrdInventoryDocumentLines.Add(line);documentLines.Add((source,line));
        }
        await _context.SaveChangesAsync(ct);
        foreach(var entry in documentLines)
        {
            var source=entry.Source;var line=entry.Line;var materialId=source.PrdMaterialId!.Value;
            _context.PrdStockMovements.Add(new PrdStockMovement{InventoryDocumentId=inventoryDocument.ID,InventoryDocumentLineId=line.ID,MaterialId=materialId,WarehouseId=targetWarehouseId,StockLotId=line.TargetStockLotId,Direction=PrdStockDirection.In,MovementType=PrdStockMovementType.Opening,Quantity=source.Quantity,UnitId=materials[materialId].UnitId,OriginalUnitCost=source.UnitCost,CurrencyCode="TRY",ExchangeRate=1,UnitCost=source.UnitCost!.Value,TotalCost=source.TotalCost!.Value,CostSource=PrdStockCostSource.LegacyImport,MovementDate=now,DocumentNumber=documentNumber,DocumentType=PrdStockDocumentType.InventoryDocument,DocumentId=inventoryDocument.ID,Description="Mevcut portal stoklarından maliyetli başlangıç aktarımı",IsActive=true,IsDelete=false,CreateDate=now,CreateUserID=user});
        }
        await _context.SaveChangesAsync(ct);await transaction.CommitAsync(ct);TempData["success"]=$"{matched.Count} lot/stok bakiyesi {target.Code} deposuna {inventoryDocument.TotalCost:N2} ₺ değerle aktarıldı. Eşleşmeyen {model.UnmatchedCount}, maliyeti bulunamayan {model.MissingCostCount} kalem aktarılmadı.";return RedirectToAction(nameof(Stoklar));
    }
    [HttpGet]
    public async Task<IActionResult> Planlama(CancellationToken ct)
    {
        ViewBag.Modul="YeniUretim";
        var model=await BuildPlanningModel(ReadPlanningList(),ct);
        if(int.TryParse(HttpContext.Session.GetString(EditingPlanHeaderSessionKey),out var headerId))
        {
            var header=await _context.PrdProductionPlanHeaders.AsNoTracking().FirstOrDefaultAsync(x=>x.ID==headerId&&x.Status==PrdProductionPlanHeaderStatus.Draft&&x.IsDelete!=true,ct);
            if(header!=null){model.EditingPlanHeaderId=header.ID;model.EditingPlanNumber=header.PlanNumber;model.TargetProductionDate=header.TargetProductionDate;model.Notes=header.Notes;}else HttpContext.Session.Remove(EditingPlanHeaderSessionKey);
        }
        return View(model);
    }

    [HttpPost,ValidateAntiForgeryToken]
    public async Task<IActionResult> PlanlamayaEkle(int recipeVersionId,[FromForm(Name="quantity")] string quantityText,CancellationToken ct)
    {
        if(!TryParseProductionDecimal(quantityText,out var quantity)){TempData["error"]="Üretilecek miktar geçerli bir sayı olmalıdır.";return RedirectToAction(nameof(Planlama));}
        if(quantity<=0){TempData["error"]="Üretilecek miktar sıfırdan büyük olmalıdır.";return RedirectToAction(nameof(Planlama));}
        if(!await _context.PrdRecipeVersions.AnyAsync(x=>x.ID==recipeVersionId&&x.Status==PrdRecipeStatus.Active&&x.IsDelete!=true,ct)){TempData["error"]="Aktif reçete bulunamadı.";return RedirectToAction(nameof(Planlama));}
        var list=ReadPlanningList();var existing=list.FirstOrDefault(x=>x.RecipeVersionId==recipeVersionId);
        if(existing==null)list.Add(new ProductionPlanningSessionItem{RecipeVersionId=recipeVersionId,Quantity=quantity});else existing.Quantity+=quantity;
        SavePlanningList(list);return RedirectToAction(nameof(Planlama));
    }

    [HttpPost,ValidateAntiForgeryToken]
    public IActionResult PlanlamadanCikar(int recipeVersionId){var list=ReadPlanningList();list.RemoveAll(x=>x.RecipeVersionId==recipeVersionId);SavePlanningList(list);return RedirectToAction(nameof(Planlama));}

    [HttpPost,ValidateAntiForgeryToken]
    public async Task<IActionResult> PlaniKilitle(DateTime? targetProductionDate,string? notes,CancellationToken ct)
    {
        var list=ReadPlanningList();if(list.Count==0){TempData["error"]="Kilitlenecek üretim planı bulunamadı.";return RedirectToAction(nameof(Planlama));}
        if(!targetProductionDate.HasValue){TempData["error"]="Hedef üretim tarihi seçilmelidir.";return RedirectToAction(nameof(Planlama));}
        var model=await BuildPlanningModel(list,ct);
        if(model.Plans.Count!=list.Count||await _context.PrdRecipeVersions.CountAsync(x=>list.Select(s=>s.RecipeVersionId).Contains(x.ID)&&x.Status==PrdRecipeStatus.Active&&x.IsDelete!=true,ct)!=list.Count){TempData["error"]="Plan içindeki reçetelerden biri artık aktif değil. Planı kontrol edip tekrar deneyiniz.";return RedirectToAction(nameof(Planlama));}
        var sourceValidationError=await ValidatePlanningOrderSourcesAsync(list,ct);if(sourceValidationError!=null){TempData["error"]=sourceValidationError;return RedirectToAction(nameof(Planlama));}
        var now=DateTime.Now;var user=User.Identity?.Name;var prefix=$"UP-{now:yyyyMMddHHmmssfff}";
        await using var transaction=await _context.Database.BeginTransactionAsync(ct);
        PrdProductionPlanHeader header;
        if(int.TryParse(HttpContext.Session.GetString(EditingPlanHeaderSessionKey),out var editingHeaderId))
        {
            header=await _context.PrdProductionPlanHeaders.FirstOrDefaultAsync(x=>x.ID==editingHeaderId&&x.Status==PrdProductionPlanHeaderStatus.Draft&&x.IsDelete!=true,ct)??throw new InvalidOperationException("Düzenlenen taslak plan bulunamadı.");
            prefix=header.PlanNumber;var oldLines=await _context.PrdProductionPlans.Where(x=>x.ProductionPlanHeaderId==header.ID&&x.IsDelete!=true).ToListAsync(ct);var oldLineIds=oldLines.Select(x=>x.ID).ToList();var oldAllocations=await _context.PrdProductionPlanOrderAllocations.Where(x=>oldLineIds.Contains(x.ProductionPlanId)&&x.IsDelete!=true).ToListAsync(ct);var oldRequirements=await _context.PrdProductionPlanRequirements.Where(x=>x.ProductionPlanHeaderId==header.ID).ToListAsync(ct);
            foreach(var old in oldLines){old.IsDelete=true;old.IsActive=false;old.DeleteDate=now;old.DeleteUserID=user;}_context.PrdProductionPlanRequirements.RemoveRange(oldRequirements);
            foreach(var allocation in oldAllocations){allocation.IsDelete=true;allocation.IsActive=false;allocation.DeleteDate=now;allocation.DeleteUserID=user;}
            header.TargetProductionDate=targetProductionDate.Value.Date;header.Status=PrdProductionPlanHeaderStatus.Locked;header.CalculatedDate=now;header.LockedDate=now;header.LockedUserId=user;header.Notes=notes?.Trim();header.UpdateDate=now;header.UpdateUserID=user;
        }
        else
        {
            header=new PrdProductionPlanHeader{PlanNumber=prefix,PlanDate=now,TargetProductionDate=targetProductionDate.Value.Date,Status=PrdProductionPlanHeaderStatus.Locked,CalculatedDate=now,LockedDate=now,LockedUserId=user,Notes=notes?.Trim(),IsActive=true,IsDelete=false,CreateDate=now,CreateUserID=user};
            _context.PrdProductionPlanHeaders.Add(header);await _context.SaveChangesAsync(ct);
        }
        var lineSuffix=now.ToString("HHmmssfff");var newPlanLines=new List<PrdProductionPlan>();
        for(var i=0;i<model.Plans.Count;i++){var line=model.Plans[i];var planLine=new PrdProductionPlan{ProductionPlanHeaderId=header.ID,PlanNumber=$"{prefix}-{lineSuffix}-{i+1:00}",RecipeVersionId=line.RecipeVersionId,ProductMaterialId=line.ProductMaterialId,PlannedQuantity=line.Quantity,UnitId=line.UnitId,PlannedProductionDate=targetProductionDate.Value.Date,BatchNumber=string.Empty,Status=PrdProductionPlanStatus.Approved,IsConvertedToOrder=false,Notes=notes?.Trim(),IsActive=true,IsDelete=false,CreateDate=now,CreateUserID=user};newPlanLines.Add(planLine);_context.PrdProductionPlans.Add(planLine);}
        _context.PrdProductionPlanRequirements.AddRange(model.Requirements.Select(x=>new PrdProductionPlanRequirement{ProductionPlanHeaderId=header.ID,MaterialId=x.MaterialId,UnitId=x.UnitId,TheoreticalQuantity=x.TheoreticalQuantity,PlannedWasteQuantity=x.PlannedWasteQuantity,TotalRequiredQuantity=x.RequiredQuantity,PhysicalStockQuantity=x.PhysicalStockQuantity,ReservedQuantity=x.ReservedQuantity,AvailableStockQuantity=x.AvailableStockQuantity,ShortageQuantity=x.ShortageQuantity,CalculationDate=now,IsActive=true,IsDelete=false,CreateDate=now,CreateUserID=user}));
        await _context.SaveChangesAsync(ct);
        for(var i=0;i<newPlanLines.Count;i++){var sessionItem=list.First(x=>x.RecipeVersionId==model.Plans[i].RecipeVersionId);foreach(var source in sessionItem.OrderSources.Where(x=>x.Quantity>0)){_context.PrdProductionPlanOrderAllocations.Add(new PrdProductionPlanOrderAllocation{CustomerOrderLineId=source.CustomerOrderLineId,ProductionPlanId=newPlanLines[i].ID,PlannedQuantity=source.Quantity,IsActive=true,IsDelete=false,CreateDate=now,CreateUserID=user});}}
        await _context.SaveChangesAsync(ct);var sourceLineIds=list.SelectMany(x=>x.OrderSources).Select(x=>x.CustomerOrderLineId).Distinct().ToList();var orderIds=await _context.PrdCustomerOrderLines.AsNoTracking().Where(x=>sourceLineIds.Contains(x.ID)).Select(x=>x.CustomerOrderId).Distinct().ToListAsync(ct);await RefreshCustomerOrderStatusesAsync(orderIds,now,user,ct);await _context.SaveChangesAsync(ct);await transaction.CommitAsync(ct);HttpContext.Session.Remove(PlanningSessionKey);HttpContext.Session.Remove(EditingPlanHeaderSessionKey);TempData["success"]=$"{prefix} numaralı plan kilitlendi. {model.Plans.Count} ürün satırı kaydedildi; üretim emri henüz oluşturulmadı.";return RedirectToAction(nameof(PlanDetay),new{id=header.ID});
    }

    [HttpGet]
    public async Task<IActionResult> Planlar(CancellationToken ct)
    {
        ViewBag.Modul="YeniUretim";
        var model=await _context.PrdProductionPlanHeaders.AsNoTracking().Where(x=>x.IsDelete!=true).OrderByDescending(x=>x.PlanDate).Select(x=>new ProductionPlanListVM{Id=x.ID,PlanNumber=x.PlanNumber,PlanDate=x.PlanDate,TargetProductionDate=x.TargetProductionDate,Status=x.Status,ProductCount=_context.PrdProductionPlans.Count(p=>p.ProductionPlanHeaderId==x.ID&&p.IsDelete!=true),RequirementCount=_context.PrdProductionPlanRequirements.Count(r=>r.ProductionPlanHeaderId==x.ID&&r.IsDelete!=true),TotalShortageQuantity=_context.PrdProductionPlanRequirements.Where(r=>r.ProductionPlanHeaderId==x.ID&&r.IsDelete!=true).Sum(r=>(decimal?)r.ShortageQuantity)??0,PurchaseRequestId=x.PurchaseRequestId,PurchaseRequestNumber=x.PurchaseRequestNumber,PurchaseRequestCreatedDate=x.PurchaseRequestCreatedDate,Notes=x.Notes}).ToListAsync(ct);
        var legacyRequests=await FindLegacyProductionPlanRequestsAsync(model.Where(x=>!x.PurchaseRequestId.HasValue).Select(x=>x.PlanNumber),ct);
        foreach(var plan in model.Where(x=>!x.PurchaseRequestId.HasValue))
        {
            if(!legacyRequests.TryGetValue(plan.PlanNumber,out var legacyRequest))continue;
            plan.PurchaseRequestId=legacyRequest.RequestId;
            plan.PurchaseRequestNumber=legacyRequest.RequestNumber;
            plan.PurchaseRequestCreatedDate=legacyRequest.CreatedDate;
        }
        return View(model);
    }

    [HttpPost,ValidateAntiForgeryToken]
    public async Task<IActionResult> EksikHammaddelerIcinSatinalmaTalebi(List<int>? planIds,CancellationToken ct)
    {
        var selectedIds=planIds?.Where(x=>x>0).Distinct().ToList()??[];
        if(selectedIds.Count==0)
        {
            TempData["error"]="Satınalma talebi oluşturmak için en az bir üretim planı seçiniz.";
            return RedirectToAction(nameof(Planlar));
        }

        var plans=await _context.PrdProductionPlanHeaders.AsNoTracking()
            .Where(x=>selectedIds.Contains(x.ID)&&x.IsDelete!=true&&x.Status!=PrdProductionPlanHeaderStatus.Cancelled)
            .OrderBy(x=>x.TargetProductionDate)
            .Select(x=>new{x.ID,x.PlanNumber,x.TargetProductionDate,x.PurchaseRequestId,x.PurchaseRequestNumber})
            .ToListAsync(ct);
        if(plans.Count!=selectedIds.Count)
        {
            TempData["error"]="Seçilen planlardan biri bulunamadı, silinmiş veya iptal edilmiş. Listeyi yenileyip tekrar deneyiniz.";
            return RedirectToAction(nameof(Planlar));
        }

        var alreadyRequestedLabels=plans.Where(x=>x.PurchaseRequestId.HasValue)
            .Select(x=>$"{x.PlanNumber} ({x.PurchaseRequestNumber??"talep mevcut"})")
            .ToList();
        var legacyRequests=await FindLegacyProductionPlanRequestsAsync(plans.Where(x=>!x.PurchaseRequestId.HasValue).Select(x=>x.PlanNumber),ct);
        alreadyRequestedLabels.AddRange(plans
            .Where(x=>!x.PurchaseRequestId.HasValue&&legacyRequests.ContainsKey(x.PlanNumber))
            .Select(x=>$"{x.PlanNumber} ({legacyRequests[x.PlanNumber].RequestNumber})"));
        if(alreadyRequestedLabels.Count>0)
        {
            var labels=string.Join(", ",alreadyRequestedLabels);
            TempData["error"]=$"Bu üretim planları için daha önce satınalma talebi oluşturulmuş: {labels}. Aynı plan tekrar talebe dönüştürülemez.";
            return RedirectToAction(nameof(Planlar));
        }

        var requirementRows=await(
            from requirement in _context.PrdProductionPlanRequirements.AsNoTracking()
            join material in _context.PrdMaterials.AsNoTracking() on requirement.MaterialId equals material.ID
            join requirementUnit in _context.PrdUnits.AsNoTracking() on requirement.UnitId equals requirementUnit.ID
            join baseUnit in _context.PrdUnits.AsNoTracking() on material.UnitId equals baseUnit.ID
            where selectedIds.Contains(requirement.ProductionPlanHeaderId)
                && requirement.IsDelete!=true
                && requirement.ShortageQuantity>0
                && material.IsDelete!=true
                && material.IsActive!=false
                && (material.Type==PrdMaterialType.RawMaterial
                    || material.Type==PrdMaterialType.Packaging
                    || material.Type==PrdMaterialType.Other)
            select new
            {
                material.ID,
                material.Code,
                material.Name,
                BaseUnitId=baseUnit.ID,
                BaseUnitCode=baseUnit.Code,
                BaseUnitName=baseUnit.Name,
                RequirementUnitId=requirementUnit.ID,
                RequirementUnitCode=requirementUnit.Code,
                RequirementUnitName=requirementUnit.Name,
                requirement.ShortageQuantity
            }).ToListAsync(ct);

        if(requirementRows.Count==0)
        {
            TempData["error"]="Seçilen planlarda satınalma talebine aktarılacak eksik malzeme bulunamadı.";
            return RedirectToAction(nameof(Planlar));
        }

        var convertedShortages=requirementRows.Select(x=>new
        {
            Row=x,
            Quantity=ConvertProductionQuantity(x.ShortageQuantity,x.RequirementUnitId,x.RequirementUnitCode,x.RequirementUnitName,x.BaseUnitId,x.BaseUnitCode,x.BaseUnitName)
        }).ToList();
        var conversionFailures=convertedShortages.Where(x=>x.Row.ShortageQuantity>0&&x.Quantity<=0).Select(x=>x.Row.Code).Distinct().ToList();
        if(conversionFailures.Count>0)
        {
            TempData["error"]=$"Satınalma talebi oluşturulamadı. Ana birime dönüşümü eksik malzemeler: {string.Join(", ",conversionFailures.Take(8))}{(conversionFailures.Count>8?" …":"")}.";
            return RedirectToAction(nameof(Planlar));
        }

        var shortages=convertedShortages
            .GroupBy(x=>new{x.Row.ID,x.Row.Code,x.Row.Name,x.Row.BaseUnitId,x.Row.BaseUnitCode,x.Row.BaseUnitName})
            .Select(g=>new
            {
                MaterialId=g.Key.ID,
                g.Key.Code,
                g.Key.Name,
                UnitId=g.Key.BaseUnitId,
                UnitCode=g.Key.BaseUnitCode,
                UnitName=g.Key.BaseUnitName,
                Quantity=g.Sum(x=>x.Quantity)
            })
            .OrderBy(x=>x.Code)
            .ToList();

        var requestLines=shortages
            .Select(x=>new
            {
                x.MaterialId,
                x.Code,
                x.Name,
                x.UnitId,
                x.UnitName,
                GrossShortage=x.Quantity,
                Quantity=Math.Round(Math.Max(0,x.Quantity),6,MidpointRounding.AwayFromZero)
            })
            .Where(x=>x.Quantity>0)
            .ToList();

        if(requestLines.Count==0)
        {
            TempData["error"]="Seçilen planlarda satınalma talebine aktarılacak pozitif eksik miktar bulunamadı.";
            return RedirectToAction(nameof(Planlar));
        }

        var now=DateTime.Now;
        var user=User.Identity?.Name??"system";
        var planNumbers=string.Join(", ",plans.Select(x=>x.PlanNumber));
        var shortPlanNumbers=planNumbers.Length<=300?planNumbers:planNumbers[..297]+"…";
        var neededDate=plans.Min(x=>x.TargetProductionDate).Date;
        if(neededDate<DateTime.Today)neededDate=DateTime.Today;
        var request=new PurPurchaseRequest
        {
            RequestNumber=$"ST-{now:yyyyMMddHHmmssfff}",
            RequestDate=now.Date,
            NeededDate=neededDate,
            RequestedUserId=user,
            Priority=PurPurchaseRequestPriority.Normal,
            Status=PurPurchaseRequestStatus.Draft,
            Notes=$"Üretim planlarından otomatik oluşturuldu: {shortPlanNumbers}. Eksikler malzeme bazında birleştirildi; başka planların açık satınalma kayıtları bu talepten düşülmedi.",
            IsActive=true,
            IsDelete=false,
            CreateDate=now,
            CreateUserID=user
        };

        await using var transaction=await _context.Database.BeginTransactionAsync(ct);
        _context.PurPurchaseRequests.Add(request);
        await _context.SaveChangesAsync(ct);
        for(var index=0;index<requestLines.Count;index++)
        {
            var line=requestLines[index];
            var reason=$"{shortPlanNumbers} planlarının eksik malzeme ihtiyacı: {line.GrossShortage:0.######} {line.UnitName}.";
            if(reason.Length>500)reason=reason[..497]+"…";
            _context.PurPurchaseRequestLines.Add(new PurPurchaseRequestLine
            {
                PurchaseRequestId=request.ID,
                Sequence=index+1,
                MaterialId=line.MaterialId,
                UnitId=line.UnitId,
                RequestedQuantity=line.Quantity,
                ApprovedQuantity=0,
                NeededDate=neededDate,
                Status=PurPurchaseRequestLineStatus.Draft,
                Source=PurPurchaseRequestSource.Mrp,
                SourceReferenceType="ProductionPlanSelection",
                SourceReferenceId=plans.Count==1?plans[0].ID:null,
                Reason=reason,
                IsActive=true,
                IsDelete=false,
                CreateDate=now,
                CreateUserID=user
            });
        }
        await _context.SaveChangesAsync(ct);

        var markedPlanCount=await _context.PrdProductionPlanHeaders
            .Where(x=>selectedIds.Contains(x.ID)&&x.IsDelete!=true&&!x.PurchaseRequestId.HasValue)
            .ExecuteUpdateAsync(setters=>setters
                .SetProperty(x=>x.PurchaseRequestId,request.ID)
                .SetProperty(x=>x.PurchaseRequestNumber,request.RequestNumber)
                .SetProperty(x=>x.PurchaseRequestCreatedDate,now)
                .SetProperty(x=>x.UpdateDate,now)
                .SetProperty(x=>x.UpdateUserID,user),ct);
        if(markedPlanCount!=selectedIds.Count)
        {
            await transaction.RollbackAsync(ct);
            TempData["error"]="Seçilen planlardan biri için başka bir işlemde satınalma talebi oluşturuldu. Mükerrer kayıt açılmadı; listeyi yenileyiniz.";
            return RedirectToAction(nameof(Planlar));
        }

        await transaction.CommitAsync(ct);

        TempData["success"]=$"{request.RequestNumber} numaralı taslak satınalma talebi {requestLines.Count} malzeme satırıyla oluşturuldu.";
        if(User.IsInRole("Admin")||User.HasClaim("Modul","PURCHASING"))
            return RedirectToAction("TalepDetay","SatinalmaYonetimi",new{id=request.ID});
        return RedirectToAction(nameof(Planlar));
    }

    private async Task<Dictionary<string,(int RequestId,string RequestNumber,DateTime CreatedDate)>> FindLegacyProductionPlanRequestsAsync(IEnumerable<string> planNumbers,CancellationToken ct)
    {
        const string notePrefix="Üretim planlarından otomatik oluşturuldu: ";
        const string noteSuffix=". Eksikler";
        var requestedPlanNumbers=planNumbers.Where(x=>!string.IsNullOrWhiteSpace(x)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var result=new Dictionary<string,(int RequestId,string RequestNumber,DateTime CreatedDate)>(StringComparer.OrdinalIgnoreCase);
        if(requestedPlanNumbers.Count==0)return result;

        var legacyRows=await _context.PurPurchaseRequests.AsNoTracking()
            .Where(x=>x.IsDelete!=true&&x.Notes!=null&&x.Notes.StartsWith(notePrefix)
                &&_context.PurPurchaseRequestLines.Any(line=>line.PurchaseRequestId==x.ID&&line.IsDelete!=true
                    &&line.Source==PurPurchaseRequestSource.Mrp&&line.SourceReferenceType=="ProductionPlanSelection"))
            .OrderByDescending(x=>x.ID)
            .Select(x=>new{x.ID,x.RequestNumber,x.RequestDate,x.CreateDate,x.Notes})
            .ToListAsync(ct);

        foreach(var row in legacyRows)
        {
            var suffixIndex=row.Notes!.IndexOf(noteSuffix,notePrefix.Length,StringComparison.Ordinal);
            if(suffixIndex<0)continue;
            var linkedPlanNumbers=row.Notes[notePrefix.Length..suffixIndex]
                .Split(',',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries);
            foreach(var planNumber in linkedPlanNumbers)
            {
                if(requestedPlanNumbers.Contains(planNumber)&&!result.ContainsKey(planNumber))
                    result[planNumber]=(row.ID,row.RequestNumber,row.CreateDate??row.RequestDate);
            }
        }

        return result;
    }

    [HttpPost,ValidateAntiForgeryToken,Authorize(Roles="Admin")]
    public async Task<IActionResult> PlanSil(int id,string? confirmationPlanNumber,string? reason,bool confirmCascadeDelete,CancellationToken ct)
    {
        var result=await _productionOrderCleanupService.DeletePlanAsync(id,confirmationPlanNumber,reason,confirmCascadeDelete,User.Identity?.Name,ct);
        TempData[result.Succeeded?"success":"error"]=result.Message;
        return RedirectToAction(nameof(Planlar));
    }

    [HttpGet]
    public async Task<IActionResult> PlanDetay(int id,CancellationToken ct)
    {
        ViewBag.Modul="YeniUretim";
        var model=await _context.PrdProductionPlanHeaders.AsNoTracking().Where(x=>x.ID==id&&x.IsDelete!=true).Select(x=>new ProductionPlanDetailVM{Id=x.ID,PlanNumber=x.PlanNumber,PlanDate=x.PlanDate,TargetProductionDate=x.TargetProductionDate,Status=x.Status,CalculatedDate=x.CalculatedDate,LockedDate=x.LockedDate,LockedUserId=x.LockedUserId,Notes=x.Notes}).FirstOrDefaultAsync(ct);
        if(model==null)return NotFound();
        model.Lines=await(from line in _context.PrdProductionPlans.AsNoTracking() join product in _context.PrdMaterials.AsNoTracking() on line.ProductMaterialId equals product.ID join version in _context.PrdRecipeVersions.AsNoTracking() on line.RecipeVersionId equals version.ID join unit in _context.PrdUnits.AsNoTracking() on line.UnitId equals unit.ID where line.ProductionPlanHeaderId==id&&line.IsDelete!=true orderby line.ID select new ProductionPlanDetailLineVM{Id=line.ID,LineNumber=line.PlanNumber,ProductCode=product.Code,ProductName=product.Name,RecipeVersionId=version.ID,VersionNumber=version.VersionNumber,Quantity=line.PlannedQuantity,Unit=unit.Name,IsConvertedToOrder=line.IsConvertedToOrder}).ToListAsync(ct);
        model.Requirements=await(from requirement in _context.PrdProductionPlanRequirements.AsNoTracking() join material in _context.PrdMaterials.AsNoTracking() on requirement.MaterialId equals material.ID join unit in _context.PrdUnits.AsNoTracking() on requirement.UnitId equals unit.ID where requirement.ProductionPlanHeaderId==id&&requirement.IsDelete!=true orderby material.Type,material.Code select new ProductionRequirementLineVM{MaterialId=material.ID,Code=material.Code,Name=material.Name,Type=material.Type,UnitId=unit.ID,Unit=unit.Name,TheoreticalQuantity=requirement.TheoreticalQuantity,PlannedWasteQuantity=requirement.PlannedWasteQuantity,RequiredQuantity=requirement.TotalRequiredQuantity,PhysicalStockQuantity=requirement.PhysicalStockQuantity,ReservedQuantity=requirement.ReservedQuantity,AvailableStockQuantity=requirement.AvailableStockQuantity}).ToListAsync(ct);
        model.CurrentRequirements=model.Requirements.Select(CopyRequirementForLiveStock).ToList();
        var warehouseIds=await _context.PrdWarehouses.AsNoTracking().Where(x=>x.IsDelete!=true&&x.IsActive!=false&&(x.Type==PrdWarehouseType.Main||x.Type==PrdWarehouseType.Production)).Select(x=>x.ID).ToListAsync(ct);
        await ApplyCurrentStockAsync(model.CurrentRequirements,warehouseIds,ct,displayWarnings:true);model.CurrentStockCalculationDate=DateTime.Now;
        return View(model);
    }

    [HttpPost,ValidateAntiForgeryToken,Authorize(Roles="Admin")]
    public async Task<IActionResult> PlaniTasligaAl(int id,CancellationToken ct)
    {
        var header=await _context.PrdProductionPlanHeaders.FirstOrDefaultAsync(x=>x.ID==id&&x.IsDelete!=true,ct);if(header==null)return NotFound();
        if(header.Status!=PrdProductionPlanHeaderStatus.Locked){TempData["error"]="Yalnızca kilitli plan taslağa alınabilir.";return RedirectToAction(nameof(PlanDetay),new{id});}
        var lineIds=await _context.PrdProductionPlans.Where(x=>x.ProductionPlanHeaderId==id&&x.IsDelete!=true).Select(x=>x.ID).ToListAsync(ct);
        if(await _context.PrdProductionOrders.AnyAsync(x=>lineIds.Contains(x.ProductionPlanId)&&x.IsDelete!=true,ct)){TempData["error"]="Üretim emri oluşturulmuş plan tekrar taslağa alınamaz.";return RedirectToAction(nameof(PlanDetay),new{id});}
        header.Status=PrdProductionPlanHeaderStatus.Draft;header.LockedDate=null;header.LockedUserId=null;header.UpdateDate=DateTime.Now;header.UpdateUserID=User.Identity?.Name;
        var lines=await _context.PrdProductionPlans.Where(x=>x.ProductionPlanHeaderId==id&&x.IsDelete!=true).ToListAsync(ct);foreach(var line in lines)line.Status=PrdProductionPlanStatus.Draft;
        await _context.SaveChangesAsync(ct);TempData["success"]="Plan yönetici yetkisiyle taslağa alındı.";return RedirectToAction(nameof(PlanDetay),new{id});
    }

    [HttpPost,ValidateAntiForgeryToken]
    public async Task<IActionResult> TaslagiDuzenle(int id,CancellationToken ct)
    {
        var header=await _context.PrdProductionPlanHeaders.AsNoTracking().FirstOrDefaultAsync(x=>x.ID==id&&x.Status==PrdProductionPlanHeaderStatus.Draft&&x.IsDelete!=true,ct);if(header==null){TempData["error"]="Düzenlenebilir taslak plan bulunamadı.";return RedirectToAction(nameof(Planlar));}
        var planLines=await _context.PrdProductionPlans.AsNoTracking().Where(x=>x.ProductionPlanHeaderId==id&&x.IsDelete!=true).ToListAsync(ct);var planLineIds=planLines.Select(x=>x.ID).ToList();var allocations=await _context.PrdProductionPlanOrderAllocations.AsNoTracking().Where(x=>planLineIds.Contains(x.ProductionPlanId)&&x.IsDelete!=true).ToListAsync(ct);var lines=planLines.Select(x=>new ProductionPlanningSessionItem{RecipeVersionId=x.RecipeVersionId,Quantity=x.PlannedQuantity,OrderSources=allocations.Where(a=>a.ProductionPlanId==x.ID).Select(a=>new ProductionPlanningOrderSourceSessionItem{CustomerOrderLineId=a.CustomerOrderLineId,Quantity=a.PlannedQuantity}).ToList()}).ToList();
        SavePlanningList(lines);HttpContext.Session.SetString(EditingPlanHeaderSessionKey,id.ToString());return RedirectToAction(nameof(Planlama));
    }

    [HttpPost,ValidateAntiForgeryToken,Authorize(Roles="Admin")]
    public async Task<IActionResult> PlaniIptalEt(int id,CancellationToken ct)
    {
        var header=await _context.PrdProductionPlanHeaders.FirstOrDefaultAsync(x=>x.ID==id&&x.IsDelete!=true,ct);if(header==null)return NotFound();
        var lines=await _context.PrdProductionPlans.Where(x=>x.ProductionPlanHeaderId==id&&x.IsDelete!=true).ToListAsync(ct);
        var lineIds=lines.Select(x=>x.ID).ToList();
        if(lines.Any(x=>x.IsConvertedToOrder)||await _context.PrdProductionOrders.AnyAsync(x=>lineIds.Contains(x.ProductionPlanId)&&x.IsDelete!=true,ct)){TempData["error"]="Üretim emrine dönüşmüş plan iptal edilemez.";return RedirectToAction(nameof(PlanDetay),new{id});}
        var now=DateTime.Now;var actor=User.Identity?.Name;var allocations=await _context.PrdProductionPlanOrderAllocations.Where(x=>lineIds.Contains(x.ProductionPlanId)&&x.IsDelete!=true).ToListAsync(ct);var sourceLineIds=allocations.Select(x=>x.CustomerOrderLineId).Distinct().ToList();var orderIds=await _context.PrdCustomerOrderLines.AsNoTracking().Where(x=>sourceLineIds.Contains(x.ID)).Select(x=>x.CustomerOrderId).Distinct().ToListAsync(ct);header.Status=PrdProductionPlanHeaderStatus.Cancelled;header.IsActive=false;header.UpdateDate=now;header.UpdateUserID=actor;foreach(var line in lines){line.Status=PrdProductionPlanStatus.Cancelled;line.IsActive=false;}foreach(var allocation in allocations){allocation.IsDelete=true;allocation.IsActive=false;allocation.DeleteDate=now;allocation.DeleteUserID=actor;}await RefreshCustomerOrderStatusesAsync(orderIds,now,actor,ct);
        await _context.SaveChangesAsync(ct);TempData["success"]="Üretim planı iptal edildi; bağlı sipariş miktarları yeniden planlama havuzuna açıldı.";return RedirectToAction(nameof(PlanDetay),new{id});
    }
    [HttpGet]
    public async Task<IActionResult> EmirOlustur(int planHeaderId,CancellationToken ct)
    {
        ViewBag.Modul="YeniUretim";
        var model=await BuildOrderCreateModel(planHeaderId,null,null,null,ct);
        if(model==null){TempData["error"]="Üretim emrine dönüştürülebilecek kilitli plan bulunamadı.";return RedirectToAction(nameof(Planlar));}
        return View(model);
    }

    [HttpPost,ValidateAntiForgeryToken]
    public async Task<IActionResult> EmirOlustur(ProductionOrderCreateVM model,CancellationToken ct)
    {
        ViewBag.Modul="YeniUretim";
        var rebuilt=await BuildOrderCreateModel(model.PlanHeaderId,model.Lines,model.SourceWarehouseId,model.ProductionWarehouseId,ct);
        if(rebuilt==null){TempData["error"]="Plan artık üretim emrine dönüştürülebilir durumda değil.";return RedirectToAction(nameof(PlanDetay),new{id=model.PlanHeaderId});}
        rebuilt.SourceWarehouseId=model.SourceWarehouseId;rebuilt.ProductionWarehouseId=model.ProductionWarehouseId;rebuilt.AllowShortage=model.AllowShortage;
        var sourceValid=await _context.PrdWarehouses.AnyAsync(x=>x.ID==model.SourceWarehouseId&&x.Type==PrdWarehouseType.Main&&x.IsActive!=false&&x.IsDelete!=true,ct);
        var productionValid=await _context.PrdWarehouses.AnyAsync(x=>x.ID==model.ProductionWarehouseId&&x.Type==PrdWarehouseType.Production&&x.IsActive!=false&&x.IsDelete!=true,ct);
        if(!sourceValid)ModelState.AddModelError(nameof(model.SourceWarehouseId),"Geçerli bir ana depo seçiniz.");
        if(!productionValid)ModelState.AddModelError(nameof(model.ProductionWarehouseId),"Geçerli bir üretim deposu seçiniz.");
        if(model.SourceWarehouseId==model.ProductionWarehouseId)ModelState.AddModelError(string.Empty,"Kaynak depo ile üretim deposu aynı olamaz.");
        if(rebuilt.TotalShortageQuantity>0&&!model.AllowShortage)ModelState.AddModelError(nameof(model.AllowShortage),"Eksik stok bulundu. Emirleri oluşturmak için uyarıyı onaylamalısınız.");
        if(rebuilt.Lines.Any(x=>string.IsNullOrWhiteSpace(x.BatchNumber)))ModelState.AddModelError(string.Empty,"Her ürün için parti numarası girilmelidir.");
        if(!ModelState.IsValid)return View(rebuilt);

        var planIds=rebuilt.Lines.Select(x=>x.ProductionPlanId).ToList();
        var plans=await _context.PrdProductionPlans.Where(x=>planIds.Contains(x.ID)&&x.ProductionPlanHeaderId==model.PlanHeaderId&&!x.IsConvertedToOrder&&x.IsDelete!=true).OrderBy(x=>x.ID).ToListAsync(ct);
        if(plans.Count!=rebuilt.Lines.Count){TempData["error"]="Plan satırları değişti. Lütfen işlemi yeniden başlatınız.";return RedirectToAction(nameof(PlanDetay),new{id=model.PlanHeaderId});}
        var recipeVersionIds=plans.Select(x=>x.RecipeVersionId).Distinct().ToList();
        var versions=await _context.PrdRecipeVersions.Where(x=>recipeVersionIds.Contains(x.ID)&&x.IsDelete!=true).ToDictionaryAsync(x=>x.ID,ct);
        var items=await _context.PrdRecipeItems.Where(x=>recipeVersionIds.Contains(x.RecipeVersionId)&&x.IsDelete!=true).ToListAsync(ct);
        if(plans.Any(x=>!versions.ContainsKey(x.RecipeVersionId))){TempData["error"]="Plan reçetelerinden biri bulunamadı.";return RedirectToAction(nameof(PlanDetay),new{id=model.PlanHeaderId});}

        var now=DateTime.Now;var user=User.Identity?.Name;var orderPrefix=$"UE-{now:yyyyMMddHHmmssfff}";
        await using var transaction=await _context.Database.BeginTransactionAsync(ct);
        for(var i=0;i<plans.Count;i++)
        {
            var plan=plans[i];var input=rebuilt.Lines.First(x=>x.ProductionPlanId==plan.ID);var version=versions[plan.RecipeVersionId];
            var order=new PrdProductionOrder{OrderNumber=$"{orderPrefix}-{i+1:00}",ProductionPlanId=plan.ID,RecipeVersionId=plan.RecipeVersionId,ProductMaterialId=plan.ProductMaterialId,SourceWarehouseId=model.SourceWarehouseId,ProductionWarehouseId=model.ProductionWarehouseId,PlannedQuantity=plan.PlannedQuantity,ActualQuantity=0,UnitId=plan.UnitId,BatchNumber=input.BatchNumber.Trim(),PlannedProductionDate=plan.PlannedProductionDate,Status=rebuilt.TotalShortageQuantity>0?PrdProductionOrderStatus.MaterialWaiting:PrdProductionOrderStatus.Draft,Notes=input.Notes?.Trim(),IsActive=true,IsDelete=false,CreateDate=now,CreateUserID=user};
            _context.PrdProductionOrders.Add(order);await _context.SaveChangesAsync(ct);
            var orderRequirements=items.Where(x=>x.RecipeVersionId==plan.RecipeVersionId).Select(x=>
            {
                var theoretical=x.Quantity/version.BaseQuantity*plan.PlannedQuantity;var required=theoretical+(theoretical*x.PlannedWasteRate/100m);
                return new PrdMaterialRequirement{ProductionOrderId=order.ID,RecipeItemId=x.ID,MaterialId=x.MaterialId,UnitId=x.UnitId,TheoreticalQuantity=required,ReservedQuantity=0,IssuedQuantity=0,ConsumedQuantity=0,ReturnedQuantity=0,WasteQuantity=0,IsActive=true,IsDelete=false,CreateDate=now,CreateUserID=user};
            });
            _context.PrdMaterialRequirements.AddRange(orderRequirements);plan.BatchNumber=input.BatchNumber.Trim();plan.IsConvertedToOrder=true;plan.Status=PrdProductionPlanStatus.ConvertedToOrder;plan.UpdateDate=now;plan.UpdateUserID=user;
        }
        var header=await _context.PrdProductionPlanHeaders.FirstAsync(x=>x.ID==model.PlanHeaderId,ct);header.Status=PrdProductionPlanHeaderStatus.ConvertedToOrders;header.UpdateDate=now;header.UpdateUserID=user;
        await _context.SaveChangesAsync(ct);await transaction.CommitAsync(ct);
        TempData["success"]=$"{plans.Count} ayrı üretim emri oluşturuldu.";return RedirectToAction(nameof(Emirler));
    }

    [HttpGet]
    public async Task<IActionResult> Emirler(CancellationToken ct)
    {
        ViewBag.Modul="YeniUretim";
        var model=await(from order in _context.PrdProductionOrders.AsNoTracking() join plan in _context.PrdProductionPlans.AsNoTracking() on order.ProductionPlanId equals plan.ID join header in _context.PrdProductionPlanHeaders.AsNoTracking() on plan.ProductionPlanHeaderId equals header.ID join product in _context.PrdMaterials.AsNoTracking() on order.ProductMaterialId equals product.ID join unit in _context.PrdUnits.AsNoTracking() on order.UnitId equals unit.ID where order.IsDelete!=true orderby order.ID descending select new ProductionOrderListVM{Id=order.ID,OrderNumber=order.OrderNumber,PlanNumber=header.PlanNumber,ProductCode=product.Code,ProductName=product.Name,PlannedQuantity=order.PlannedQuantity,Unit=unit.Name,BatchNumber=order.BatchNumber,PlannedProductionDate=order.PlannedProductionDate,Status=order.Status,RequirementCount=_context.PrdMaterialRequirements.Count(x=>x.ProductionOrderId==order.ID&&x.IsDelete!=true)}).ToListAsync(ct);
        return View(model);
    }

    [HttpGet]
    public async Task<IActionResult> EmirDetay(int id,CancellationToken ct)
    {
        ViewBag.Modul="YeniUretim";
        var model=await(from order in _context.PrdProductionOrders.AsNoTracking() join plan in _context.PrdProductionPlans.AsNoTracking() on order.ProductionPlanId equals plan.ID join header in _context.PrdProductionPlanHeaders.AsNoTracking() on plan.ProductionPlanHeaderId equals header.ID join product in _context.PrdMaterials.AsNoTracking() on order.ProductMaterialId equals product.ID join unit in _context.PrdUnits.AsNoTracking() on order.UnitId equals unit.ID join source in _context.PrdWarehouses.AsNoTracking() on order.SourceWarehouseId equals source.ID join target in _context.PrdWarehouses.AsNoTracking() on order.ProductionWarehouseId equals target.ID join version in _context.PrdRecipeVersions.AsNoTracking() on order.RecipeVersionId equals version.ID where order.ID==id&&order.IsDelete!=true select new ProductionOrderDetailVM{Id=order.ID,OrderNumber=order.OrderNumber,PlanNumber=header.PlanNumber,ProductCode=product.Code,ProductName=product.Name,PlannedQuantity=order.PlannedQuantity,Unit=unit.Name,BatchNumber=order.BatchNumber,PlannedProductionDate=order.PlannedProductionDate,Status=order.Status,RequirementCount=_context.PrdMaterialRequirements.Count(x=>x.ProductionOrderId==order.ID&&x.IsDelete!=true),SourceWarehouseId=source.ID,ProductionWarehouseId=target.ID,SourceWarehouse=source.Code+" - "+source.Name,ProductionWarehouse=target.Code+" - "+target.Name,RecipeVersionNumber=version.VersionNumber,Notes=order.Notes}).FirstOrDefaultAsync(ct);
        if(model==null)return NotFound();
        try{model.Requirements=await BuildOrderRequirementsAsync(id,model.SourceWarehouseId,model.ProductionWarehouseId,ct);model.TotalShortageQuantity=model.Requirements.Sum(x=>x.ShortageQuantity);model.StockCalculationDate=DateTime.Now;}
        catch(InvalidOperationException ex){model.StockError=ex.Message;}
        var warehouseTask=await _context.PrdWarehouseTasks.AsNoTracking().Where(x=>x.ProductionOrderId==id&&x.IsDelete!=true&&x.Status!=PrdWarehouseTaskStatus.Cancelled).OrderByDescending(x=>x.ID).Select(x=>new{x.ID,x.TaskNumber,x.Status}).FirstOrDefaultAsync(ct);if(warehouseTask!=null){model.WarehouseTaskId=warehouseTask.ID;model.WarehouseTaskNumber=warehouseTask.TaskNumber;model.WarehouseTaskStatus=warehouseTask.Status;}
        return View(model);
    }

    [HttpPost,ValidateAntiForgeryToken]
    public async Task<IActionResult> EmirStokDurumunuGuncelle(int id,CancellationToken ct)
    {
        try
        {
        var order=await _context.PrdProductionOrders.FirstOrDefaultAsync(x=>x.ID==id&&x.IsDelete!=true,ct);if(order==null)return NotFound();
        if(order.Status!=PrdProductionOrderStatus.Draft&&order.Status!=PrdProductionOrderStatus.MaterialWaiting){TempData["error"]="Yalnızca taslak veya malzeme bekleyen emrin stok durumu güncellenebilir.";return RedirectToAction(nameof(EmirDetay),new{id});}
        var requirements=await BuildOrderRequirementsAsync(id,order.SourceWarehouseId,order.ProductionWarehouseId,ct);var shortage=requirements.Sum(x=>x.ShortageQuantity);order.Status=shortage>0?PrdProductionOrderStatus.MaterialWaiting:PrdProductionOrderStatus.Draft;order.UpdateDate=DateTime.Now;order.UpdateUserID=User.Identity?.Name;await _context.SaveChangesAsync(ct);
        TempData[shortage>0?"error":"success"]=shortage>0?$"Güncel stok kontrolünde toplam {shortage:0.######} eksik miktar bulunuyor.":"Güncel stok yeterli; emir malzeme toplama aşamasına hazır.";return RedirectToAction(nameof(EmirDetay),new{id});
        }
        catch(InvalidOperationException ex){TempData["error"]=ex.Message;return RedirectToAction(nameof(EmirDetay),new{id});}
    }
    [HttpPost,ValidateAntiForgeryToken]
    public async Task<IActionResult> DepoGoreviOlustur(int id,CancellationToken ct)
    {
        try
        {
        await using var transaction=await BeginMaterialFlowAsync(id,false,ct);
        var order=await _context.PrdProductionOrders.FirstOrDefaultAsync(x=>x.ID==id&&x.IsDelete!=true,ct);if(order==null)return NotFound();
        if(order.Status!=PrdProductionOrderStatus.Draft&&order.Status!=PrdProductionOrderStatus.MaterialWaiting&&order.Status!=PrdProductionOrderStatus.WarehousePreparing){TempData["error"]="Bu üretim emri için malzeme ayırma işlemi yapılamaz.";return RedirectToAction(nameof(EmirDetay),new{id});}
        var requirements=await _context.PrdMaterialRequirements.Where(x=>x.ProductionOrderId==id&&x.IsDelete!=true).OrderBy(x=>x.ID).ToListAsync(ct);if(requirements.Count==0){TempData["error"]="Üretim emrinde malzeme ihtiyacı bulunmuyor.";return RedirectToAction(nameof(EmirDetay),new{id});}
        var lots=await GetReservableLotsAsync(order.SourceWarehouseId,order.ProductionWarehouseId,requirements.Select(x=>x.MaterialId).Distinct().ToList(),ct);
        var converter=await ProductionStockUnitConverter.LoadAsync(_context,requirements.Select(x=>x.MaterialId).Distinct().ToList(),ct);
        var now=DateTime.Now;var user=User.Identity?.Name;var newReservations=new List<PrdStockReservation>();var sourceAllocations=new List<(int RequirementId,PrdStockReservation Reservation,decimal RequirementQuantity)>();
        foreach(var requirement in requirements)
        {
            converter.Factor(requirement.MaterialId,requirement.UnitId);
            var remaining=Math.Max(0,requirement.TheoreticalQuantity-requirement.ReservedQuantity);if(remaining<=0)continue;
            foreach(var lot in lots.Where(x=>x.MaterialId==requirement.MaterialId&&x.AvailableQuantity>0).OrderBy(x=>x.WarehouseId==order.ProductionWarehouseId?0:1).ThenBy(x=>x.ExpirationDate??DateTime.MaxValue).ThenBy(x=>x.StockLotId))
            {
                if(remaining<=0)break;
                var availableInRequirementUnit=converter.ConvertQuantity(requirement.MaterialId,lot.UnitId,requirement.UnitId,lot.AvailableQuantity);
                var takeInLotUnit=Math.Min(lot.AvailableQuantity,converter.ConvertQuantity(requirement.MaterialId,requirement.UnitId,lot.UnitId,Math.Min(remaining,availableInRequirementUnit)));
                var takeInRequirementUnit=converter.ConvertQuantity(requirement.MaterialId,lot.UnitId,requirement.UnitId,takeInLotUnit);
                var reservation=new PrdStockReservation{MaterialRequirementId=requirement.ID,MaterialId=requirement.MaterialId,WarehouseId=lot.WarehouseId,StockLotId=lot.StockLotId,ReservedQuantity=takeInLotUnit,UsedQuantity=0,ReleasedQuantity=0,Status=PrdReservationStatus.Active,IsActive=true,IsDelete=false,CreateDate=now,CreateUserID=user};newReservations.Add(reservation);if(lot.WarehouseId==order.SourceWarehouseId)sourceAllocations.Add((requirement.ID,reservation,takeInRequirementUnit));
                ProductionReservationUnits.Stamp(reservation,requirement,lot.UnitId,converter);
                requirement.ReservedQuantity+=takeInRequirementUnit;remaining-=takeInRequirementUnit;lot.AvailableQuantity-=takeInLotUnit;
            }
        }
        if(newReservations.Count>0)_context.PrdStockReservations.AddRange(newReservations);
        var shortages=requirements.ToDictionary(x=>x.ID,x=>Math.Max(0,x.TheoreticalQuantity-x.ReservedQuantity));var hasShortage=shortages.Values.Any(x=>x>0);
        var task=await _context.PrdWarehouseTasks.FirstOrDefaultAsync(x=>x.ProductionOrderId==id&&x.IsDelete!=true&&x.Status!=PrdWarehouseTaskStatus.Cancelled&&x.Status!=PrdWarehouseTaskStatus.Delivered,ct);
        if(task==null&&(sourceAllocations.Count>0||hasShortage))
        {
            task=new PrdWarehouseTask{TaskNumber=$"DH-{now:yyyyMMddHHmmssfff}-{order.ID}",ProductionOrderId=order.ID,SourceWarehouseId=order.SourceWarehouseId,TargetWarehouseId=order.ProductionWarehouseId,Status=hasShortage?PrdWarehouseTaskStatus.Shortage:PrdWarehouseTaskStatus.Waiting,RequestDate=now,Notes="Üretim emri malzeme hazırlama görevi",IsActive=true,IsDelete=false,CreateDate=now,CreateUserID=user};_context.PrdWarehouseTasks.Add(task);
        }
        await _context.SaveChangesAsync(ct);
        if(task!=null)
        {
            var taskItems=await _context.PrdWarehouseTaskItems.Where(x=>x.WarehouseTaskId==task.ID&&x.IsDelete!=true).ToListAsync(ct);var itemByRequirement=taskItems.ToDictionary(x=>x.MaterialRequirementId);
            foreach(var requirement in requirements)
            {
                var addedRequested=sourceAllocations.Where(x=>x.RequirementId==requirement.ID).Sum(x=>x.RequirementQuantity);var shortage=shortages[requirement.ID];if(addedRequested<=0&&shortage<=0&&!itemByRequirement.ContainsKey(requirement.ID))continue;
                if(!itemByRequirement.TryGetValue(requirement.ID,out var item)){item=new PrdWarehouseTaskItem{WarehouseTaskId=task.ID,MaterialRequirementId=requirement.ID,MaterialId=requirement.MaterialId,UnitId=requirement.UnitId,IsActive=true,IsDelete=false,CreateDate=now,CreateUserID=user};_context.PrdWarehouseTaskItems.Add(item);itemByRequirement[requirement.ID]=item;}
                item.RequestedQuantity+=addedRequested;item.ShortageQuantity=shortage;item.UpdateDate=now;item.UpdateUserID=user;
            }
            await _context.SaveChangesAsync(ct);
            foreach(var allocation in sourceAllocations){var item=itemByRequirement[allocation.RequirementId];_context.PrdWarehouseTaskLots.Add(new PrdWarehouseTaskLot{WarehouseTaskItemId=item.ID,StockReservationId=allocation.Reservation.ID,StockLotId=allocation.Reservation.StockLotId,Quantity=allocation.Reservation.ReservedQuantity,PreparedQuantity=0,ShippedQuantity=0,IsActive=true,IsDelete=false,CreateDate=now,CreateUserID=user});}
            task.Status=hasShortage?PrdWarehouseTaskStatus.Shortage:(task.Status==PrdWarehouseTaskStatus.Preparing||task.Status==PrdWarehouseTaskStatus.Ready?task.Status:PrdWarehouseTaskStatus.Waiting);task.UpdateDate=now;task.UpdateUserID=user;
        }
        order.Status=hasShortage?PrdProductionOrderStatus.MaterialWaiting:(task==null?PrdProductionOrderStatus.Ready:PrdProductionOrderStatus.WarehousePreparing);order.UpdateDate=now;order.UpdateUserID=user;await _context.SaveChangesAsync(ct);await transaction.CommitAsync(ct);
        if(task==null){TempData["success"]="Gerekli malzemeler üretim deposunda emre ayrıldı; emir üretime hazır.";return RedirectToAction(nameof(EmirDetay),new{id});}
        TempData[hasShortage?"error":"success"]=hasShortage?"Mevcut stoklar ayrıldı; bulunamayan miktarlar depo görevinde açık bırakıldı.":"Malzemeler ayrıldı ve depo hazırlama görevi oluşturuldu.";return RedirectToAction(nameof(DepoGorevDetay),new{id=task.ID});
        }
        catch(InvalidOperationException ex){_context.ChangeTracker.Clear();TempData["error"]=ex.Message;}
        catch(OverflowException){_context.ChangeTracker.Clear();TempData["error"]="Rezervasyon miktarı desteklenen aralığı aşıyor; işlem geri alındı.";}
        return RedirectToAction(nameof(EmirDetay),new{id});
    }

    [HttpGet]
    public async Task<IActionResult> DepoHazirlama(CancellationToken ct)
    {
        ViewBag.Modul="YeniUretim";var model=await(from task in _context.PrdWarehouseTasks.AsNoTracking() join order in _context.PrdProductionOrders.AsNoTracking() on task.ProductionOrderId equals order.ID join product in _context.PrdMaterials.AsNoTracking() on order.ProductMaterialId equals product.ID join source in _context.PrdWarehouses.AsNoTracking() on task.SourceWarehouseId equals source.ID join target in _context.PrdWarehouses.AsNoTracking() on task.TargetWarehouseId equals target.ID where task.IsDelete!=true orderby task.ID descending select new ProductionWarehouseTaskListVM{Id=task.ID,TaskNumber=task.TaskNumber,ProductionOrderId=order.ID,OrderNumber=order.OrderNumber,ProductCode=product.Code,ProductName=product.Name,SourceWarehouse=source.Code+" - "+source.Name,TargetWarehouse=target.Code+" - "+target.Name,Status=task.Status,RequestDate=task.RequestDate,AssignedUserId=task.AssignedUserId,ItemCount=_context.PrdWarehouseTaskItems.Count(x=>x.WarehouseTaskId==task.ID&&x.IsDelete!=true),RequestedQuantity=_context.PrdWarehouseTaskItems.Where(x=>x.WarehouseTaskId==task.ID&&x.IsDelete!=true).Sum(x=>(decimal?)x.RequestedQuantity)??0,PreparedQuantity=_context.PrdWarehouseTaskItems.Where(x=>x.WarehouseTaskId==task.ID&&x.IsDelete!=true).Sum(x=>(decimal?)x.PreparedQuantity)??0,ShortageQuantity=_context.PrdWarehouseTaskItems.Where(x=>x.WarehouseTaskId==task.ID&&x.IsDelete!=true).Sum(x=>(decimal?)x.ShortageQuantity)??0}).ToListAsync(ct);return View(model);
    }

    [HttpGet]
    public async Task<IActionResult> DepoGorevDetay(int id,CancellationToken ct)
    {
        ViewBag.Modul="YeniUretim";
        var model=await(from task in _context.PrdWarehouseTasks.AsNoTracking()
                        join order in _context.PrdProductionOrders.AsNoTracking() on task.ProductionOrderId equals order.ID
                        join product in _context.PrdMaterials.AsNoTracking() on order.ProductMaterialId equals product.ID
                        join source in _context.PrdWarehouses.AsNoTracking() on task.SourceWarehouseId equals source.ID
                        join target in _context.PrdWarehouses.AsNoTracking() on task.TargetWarehouseId equals target.ID
                        where task.ID==id&&task.IsDelete!=true
                        select new ProductionWarehouseTaskDetailVM{Id=task.ID,TaskNumber=task.TaskNumber,ProductionOrderId=order.ID,OrderNumber=order.OrderNumber,ProductCode=product.Code,ProductName=product.Name,SourceWarehouse=source.Code+" - "+source.Name,TargetWarehouse=target.Code+" - "+target.Name,Status=task.Status,RequestDate=task.RequestDate,AssignedUserId=task.AssignedUserId,PreparedDate=task.PreparedDate,ShippedDate=task.ShippedDate,DeliveredDate=task.DeliveredDate,Notes=task.Notes}).FirstOrDefaultAsync(ct);
        if(model==null)return NotFound();
        model.Items=await(from item in _context.PrdWarehouseTaskItems.AsNoTracking()
                          join material in _context.PrdMaterials.AsNoTracking() on item.MaterialId equals material.ID
                          join unit in _context.PrdUnits.AsNoTracking() on item.UnitId equals unit.ID
                          where item.WarehouseTaskId==id&&item.IsDelete!=true
                          orderby material.Code
                          select new ProductionWarehouseTaskItemVM{Id=item.ID,MaterialCode=material.Code,MaterialName=material.Name,Unit=unit.Name,RequestedQuantity=item.RequestedQuantity,PreparedQuantity=item.PreparedQuantity,ShippedQuantity=item.ShippedQuantity,ShortageQuantity=item.ShortageQuantity}).ToListAsync(ct);
        var itemIds=model.Items.Select(x=>x.Id).ToList();
        var lots=await(from taskLot in _context.PrdWarehouseTaskLots.AsNoTracking()
                       join taskItem in _context.PrdWarehouseTaskItems.AsNoTracking() on taskLot.WarehouseTaskItemId equals taskItem.ID
                       join stockLot in _context.PrdStockLots.AsNoTracking() on taskLot.StockLotId equals stockLot.ID
                       join material in _context.PrdMaterials.AsNoTracking() on stockLot.MaterialId equals material.ID
                       join unit in _context.PrdUnits.AsNoTracking() on material.UnitId equals unit.ID
                       join taskUnit in _context.PrdUnits.AsNoTracking() on taskItem.UnitId equals taskUnit.ID
                       where itemIds.Contains(taskLot.WarehouseTaskItemId)&&taskLot.IsDelete!=true
                       select new{taskLot.ID,taskLot.StockReservationId,taskLot.StockLotId,taskItem.MaterialRequirementId,MaterialId=material.ID,taskLot.WarehouseTaskItemId,stockLot.LotNumber,stockLot.ExpirationDate,taskLot.Quantity,PreparedQuantity=taskLot.PreparedQuantity??(taskItem.PreparedQuantity>0?taskLot.Quantity:0),ShippedQuantity=taskLot.ShippedQuantity??(taskItem.ShippedQuantity>0?taskLot.Quantity:0),TaskUnitId=taskUnit.ID,TaskUnit=taskUnit.Name}).ToListAsync(ct);
        try
        {
            var reservationIds=lots.Select(x=>x.StockReservationId).ToList();
            var reservations=await _context.PrdStockReservations.AsNoTracking().Where(x=>reservationIds.Contains(x.ID)).ToDictionaryAsync(x=>x.ID,ct);
            var requirementIds=lots.Select(x=>x.MaterialRequirementId).ToList();
            var requirements=await _context.PrdMaterialRequirements.AsNoTracking().Where(x=>requirementIds.Contains(x.ID)).ToDictionaryAsync(x=>x.ID,ct);
            var sourceId=await _context.PrdWarehouseTasks.Where(x=>x.ID==id).Select(x=>x.SourceWarehouseId).SingleAsync(ct);
            var balances=(await ProductionStockLotReader.LoadAsync(_context,sourceId,ct,materialIds:lots.Select(x=>x.MaterialId).Distinct().ToList(),includeEmpty:true)).ToDictionary(x=>x.Lot.ID);
            var converter=await ProductionStockUnitConverter.LoadAsync(_context,lots.Select(x=>x.MaterialId).Distinct().ToList(),ct);
            foreach(var item in model.Items)
                item.Lots=lots.Where(x=>x.WarehouseTaskItemId==item.Id).Select(x=>
                {
                    if(!reservations.TryGetValue(x.StockReservationId,out var reservation)||!requirements.TryGetValue(x.MaterialRequirementId,out var requirement)||!balances.TryGetValue(x.StockLotId,out var balance))throw new InvalidOperationException("Görev lotunun rezervasyon/birim bağlantısı bulunamadı.");
                    var sourceUnit=FlowUnit(reservation,requirement,balance,converter);var factor=converter.FactorBetween(reservation.MaterialId,sourceUnit,x.TaskUnitId);
                    return new ProductionWarehouseTaskLotVM{Id=x.ID,LotNumber=x.LotNumber,ExpirationDate=x.ExpirationDate,Quantity=x.Quantity,PreparedQuantity=x.PreparedQuantity,ShippedQuantity=x.ShippedQuantity,Unit=converter.UnitName(reservation.MaterialId,sourceUnit),TaskQuantity=converter.ConvertQuantity(reservation.MaterialId,sourceUnit,x.TaskUnitId,x.Quantity),TaskPreparedQuantity=converter.ConvertQuantity(reservation.MaterialId,sourceUnit,x.TaskUnitId,x.PreparedQuantity),TaskShippedQuantity=converter.ConvertQuantity(reservation.MaterialId,sourceUnit,x.TaskUnitId,x.ShippedQuantity),TaskUnitConversionFactor=factor,TaskUnit=x.TaskUnit};
                }).ToList();
        }
        catch(InvalidOperationException ex){model.UnitError=ex.Message;}
        catch(OverflowException){model.UnitError="Lot birim dönüşümü desteklenen aralığı aşıyor.";}
        model.ItemCount=model.Items.Count;model.RequestedQuantity=model.Items.Sum(x=>x.RequestedQuantity);model.PreparedQuantity=model.Items.Sum(x=>x.PreparedQuantity);model.ShortageQuantity=model.Items.Sum(x=>x.ShortageQuantity);return View(model);
    }

    [HttpPost,ValidateAntiForgeryToken]
    public async Task<IActionResult> DepoGoreviHazirlamayaBasla(int id,CancellationToken ct)
    {
        try{
        await using var transaction=await BeginMaterialFlowAsync(id,true,ct);
        var task=await _context.PrdWarehouseTasks.FirstOrDefaultAsync(x=>x.ID==id&&x.IsDelete!=true,ct);if(task==null)return NotFound();
        if(task.Status!=PrdWarehouseTaskStatus.Waiting&&task.Status!=PrdWarehouseTaskStatus.Shortage&&task.Status!=PrdWarehouseTaskStatus.Preparing)throw new InvalidOperationException("Bu depo görevi yeniden hazırlamaya alınamaz.");
        var hasCollectable=await _context.PrdWarehouseTaskItems.AnyAsync(x=>x.WarehouseTaskId==id&&x.IsDelete!=true&&x.RequestedQuantity>x.PreparedQuantity,ct);if(!hasCollectable){TempData["error"]="Bu görevde şu anda toplanabilecek yeni ayrılmış malzeme bulunmuyor.";return RedirectToAction(nameof(DepoGorevDetay),new{id});}task.Status=PrdWarehouseTaskStatus.Preparing;task.AssignedUserId=User.Identity?.Name;task.UpdateDate=DateTime.Now;task.UpdateUserID=User.Identity?.Name;await _context.SaveChangesAsync(ct);await transaction.CommitAsync(ct);TempData["success"]="Depo görevi hazırlanmaya alındı.";return RedirectToAction(nameof(DepoGorevDetay),new{id});
        }
        catch(InvalidOperationException ex){_context.ChangeTracker.Clear();TempData["error"]=ex.Message;return RedirectToAction(nameof(DepoGorevDetay),new{id});}
    }

    [HttpPost,ValidateAntiForgeryToken]
    public async Task<IActionResult> DepoGoreviHazirliginiKaydet(ProductionWarehousePreparationInputVM input,CancellationToken ct)
    {
        var id=input.Id;
        try
        {
        await using var transaction=await BeginMaterialFlowAsync(id,true,ct);
        var task=await _context.PrdWarehouseTasks.FirstOrDefaultAsync(x=>x.ID==id&&x.IsDelete!=true,ct);if(task==null)return NotFound();
        if(task.Status!=PrdWarehouseTaskStatus.Preparing){TempData["error"]="Miktar girişi için önce depo görevini hazırlamaya başlatınız.";return RedirectToAction(nameof(DepoGorevDetay),new{id});}
        var items=await _context.PrdWarehouseTaskItems.Where(x=>x.WarehouseTaskId==id&&x.IsDelete!=true).ToListAsync(ct);var itemIds=items.Select(x=>x.ID).ToList();var itemById=items.ToDictionary(x=>x.ID);
        var taskLots=await(from taskLot in _context.PrdWarehouseTaskLots
                           join reservation in _context.PrdStockReservations on taskLot.StockReservationId equals reservation.ID
                           join stockLot in _context.PrdStockLots on taskLot.StockLotId equals stockLot.ID
                           where itemIds.Contains(taskLot.WarehouseTaskItemId)&&taskLot.IsDelete!=true&&reservation.IsDelete!=true
                           select new{TaskLot=taskLot,Reservation=reservation,StockLot=stockLot}).ToListAsync(ct);
        if(input.Lots.GroupBy(x=>x.Id).Any(x=>x.Count()>1))throw new InvalidOperationException("Aynı lot miktarı birden fazla kez gönderilemez.");
        var converter=await ProductionStockUnitConverter.LoadAsync(_context,taskLots.Select(x=>x.Reservation.MaterialId).Distinct().ToList(),ct);
        var requirements=await _context.PrdMaterialRequirements.Where(x=>items.Select(i=>i.MaterialRequirementId).Contains(x.ID)&&x.IsDelete!=true).ToDictionaryAsync(x=>x.ID,ct);
        var balances=(await ProductionStockLotReader.LoadAsync(_context,task.SourceWarehouseId,ct,materialIds:taskLots.Select(x=>x.Reservation.MaterialId).Distinct().ToList(),includeEmpty:true)).ToDictionary(x=>x.Lot.ID);
        var reservationUnits=new Dictionary<int,int>();
        var posted=input.Lots.GroupBy(x=>x.Id).ToDictionary(x=>x.Key,x=>x.First());var parsed=new Dictionary<int,decimal>();var existingShipped=new Dictionary<int,decimal>();
        foreach(var row in taskLots)
        {
            if(!balances.TryGetValue(row.StockLot.ID,out var balance)||!requirements.TryGetValue(row.Reservation.MaterialRequirementId,out var requirement))throw new InvalidOperationException("Görev lotu veya malzeme ihtiyacı bulunamadı.");
            var taskItem=itemById[row.TaskLot.WarehouseTaskItemId];
            if(taskItem.MaterialRequirementId!=requirement.ID||taskItem.MaterialId!=requirement.MaterialId||taskItem.UnitId!=requirement.UnitId)throw new InvalidOperationException("Görev satırının ihtiyaç/birim bağlantısı değişmiş.");
            reservationUnits[row.TaskLot.ID]=FlowUnit(row.Reservation,requirement,balance,converter);
            if(!posted.TryGetValue(row.TaskLot.ID,out var entry)||!TryParseProductionDecimal(entry.PreparedQuantityInput,out var quantity)||quantity<0||quantity>999999999999.999999m||decimal.Round(quantity,6)!=quantity){TempData["error"]=$"{row.StockLot.LotNumber} lotu için hazırlanan miktar geçersiz (en fazla 6 ondalık).";return RedirectToAction(nameof(DepoGorevDetay),new{id});}
            var shipped=row.TaskLot.ShippedQuantity??(itemById[row.TaskLot.WarehouseTaskItemId].ShippedQuantity>0?row.TaskLot.Quantity:0);if(quantity+0.000001m<shipped){TempData["error"]=$"{row.StockLot.LotNumber} lotunda hazırlanan miktar daha önce sevk edilen miktardan az olamaz.";return RedirectToAction(nameof(DepoGorevDetay),new{id});}
            existingShipped[row.TaskLot.ID]=shipped;
            parsed[row.TaskLot.ID]=quantity;
        }
        foreach(var group in taskLots.GroupBy(x=>x.StockLot.ID))
        {
            var balance=balances[group.Key];
            var own=group.Sum(x=>balance.ReservationQuantities.GetValueOrDefault(x.Reservation.ID));
            var needed=group.Sum(x=>converter.Quantity(x.Reservation.MaterialId,reservationUnits[x.TaskLot.ID],Math.Max(0,Math.Max(x.TaskLot.Quantity,parsed[x.TaskLot.ID])-x.Reservation.UsedQuantity-x.Reservation.ReleasedQuantity)));
            var available=Math.Max(0,balance.PhysicalQuantity-balance.ReservedQuantity+own);
            if(needed>available)throw new InvalidOperationException($"{balance.Lot.LotNumber}: ayrılabilecek stok {available:0.######} {balance.Unit}; hazırlama ve rezervasyon toplamı bu miktarı aşıyor.");
        }
        var now=DateTime.Now;var user=User.Identity?.Name;
        foreach(var row in taskLots)
        {
            var prepared=parsed[row.TaskLot.ID];row.TaskLot.PreparedQuantity=prepared;row.TaskLot.ShippedQuantity=existingShipped[row.TaskLot.ID];row.TaskLot.UpdateDate=now;row.TaskLot.UpdateUserID=user;
            var oldReserved=row.Reservation.ReservedQuantity;
            row.Reservation.ReservedQuantity=Math.Max(Math.Max(row.TaskLot.Quantity,prepared),row.Reservation.UsedQuantity+row.Reservation.ReleasedQuantity);
            var requirement=requirements[row.Reservation.MaterialRequirementId];
            requirement.ReservedQuantity+=converter.ConvertQuantity(requirement.MaterialId,reservationUnits[row.TaskLot.ID],requirement.UnitId,row.Reservation.ReservedQuantity-oldReserved);
            if(!row.Reservation.UnitId.HasValue)ProductionReservationUnits.Stamp(row.Reservation,requirement,reservationUnits[row.TaskLot.ID],converter);
            row.Reservation.Status=row.Reservation.UsedQuantity+row.Reservation.ReleasedQuantity>=row.Reservation.ReservedQuantity?PrdReservationStatus.Used:(row.Reservation.UsedQuantity>0?PrdReservationStatus.PartiallyUsed:PrdReservationStatus.Active);row.Reservation.UpdateDate=now;row.Reservation.UpdateUserID=user;
        }
        foreach(var item in items)
        {
            item.PreparedQuantity=taskLots.Where(x=>x.TaskLot.WarehouseTaskItemId==item.ID).Sum(x=>converter.ConvertQuantity(item.MaterialId,reservationUnits[x.TaskLot.ID],item.UnitId,x.TaskLot.PreparedQuantity??0));item.UpdateDate=now;item.UpdateUserID=user;
        }
        var order=await _context.PrdProductionOrders.FirstAsync(x=>x.ID==task.ProductionOrderId,ct);var hasStockShortage=items.Any(x=>x.ShortageQuantity>0);var hasPreparationShortage=items.Any(x=>x.PreparedQuantity+0.000001m<x.RequestedQuantity);
        if(input.CompletePreparation)
        {
            if(!taskLots.Any(x=>(x.TaskLot.PreparedQuantity??0)>(x.TaskLot.ShippedQuantity??0))){TempData["error"]="Sevke hazırlanmış en az bir lot miktarı girilmelidir.";return RedirectToAction(nameof(DepoGorevDetay),new{id});}
            task.Status=hasStockShortage||hasPreparationShortage?PrdWarehouseTaskStatus.Shortage:PrdWarehouseTaskStatus.Ready;task.PreparedDate=now;order.Status=hasStockShortage||hasPreparationShortage?PrdProductionOrderStatus.MaterialWaiting:PrdProductionOrderStatus.WarehousePreparing;
        }
        else{task.Status=PrdWarehouseTaskStatus.Preparing;order.Status=PrdProductionOrderStatus.WarehousePreparing;}
        task.UpdateDate=now;task.UpdateUserID=user;order.UpdateDate=now;order.UpdateUserID=user;await _context.SaveChangesAsync(ct);await transaction.CommitAsync(ct);
        if(!input.CompletePreparation)TempData["success"]="Girilen hazırlama miktarları kaydedildi.";
        else if(hasStockShortage||hasPreparationShortage)TempData["error"]="Hazırlanan miktarlar kaydedildi; eksikler görev üzerinde açık bırakıldı ve mevcut malzemeler sevk edilebilir.";
        else TempData["success"]="Hazırlama tamamlandı; girilen gerçek miktarlar sevk edilebilir.";
        return RedirectToAction(nameof(DepoGorevDetay),new{id});
        }
        catch(InvalidOperationException ex){_context.ChangeTracker.Clear();TempData["error"]=ex.Message;}
        catch(OverflowException){_context.ChangeTracker.Clear();TempData["error"]="Hazırlama miktarı desteklenen aralığı aşıyor; işlem geri alındı.";}
        return RedirectToAction(nameof(DepoGorevDetay),new{id});
    }

    [HttpPost,ValidateAntiForgeryToken]
    public async Task<IActionResult> DepoGoreviSevkEt(int id,CancellationToken ct)
    {
        try
        {
        await using var transaction=await BeginMaterialFlowAsync(id,true,ct);
        var task=await _context.PrdWarehouseTasks.FirstOrDefaultAsync(x=>x.ID==id&&x.IsDelete!=true,ct);if(task==null)return NotFound();
        if(task.Status!=PrdWarehouseTaskStatus.Ready&&task.Status!=PrdWarehouseTaskStatus.Shortage){TempData["error"]="Yalnızca hazırlanmış depo görevi sevk edilebilir.";return RedirectToAction(nameof(DepoGorevDetay),new{id});}
        var items=await _context.PrdWarehouseTaskItems.Where(x=>x.WarehouseTaskId==id&&x.IsDelete!=true).ToListAsync(ct);var itemIds=items.Select(x=>x.ID).ToList();
        var taskLots=await(from taskLot in _context.PrdWarehouseTaskLots
                           join reservation in _context.PrdStockReservations on taskLot.StockReservationId equals reservation.ID
                           join sourceLot in _context.PrdStockLots on taskLot.StockLotId equals sourceLot.ID
                           where itemIds.Contains(taskLot.WarehouseTaskItemId)&&taskLot.IsDelete!=true&&(taskLot.PreparedQuantity??taskLot.Quantity)>(taskLot.ShippedQuantity??0)&&reservation.IsDelete!=true&&reservation.WarehouseId==task.SourceWarehouseId&&(reservation.Status==PrdReservationStatus.Active||reservation.Status==PrdReservationStatus.PartiallyUsed)
                           select new{TaskLot=taskLot,Reservation=reservation,SourceLot=sourceLot}).ToListAsync(ct);
        if(!items.Any(x=>x.PreparedQuantity>x.ShippedQuantity)){TempData["error"]="Sevk öncesinde ayrılan malzemelerin hazırlandığı onaylanmalıdır.";return RedirectToAction(nameof(DepoGorevDetay),new{id});}
        if(taskLots.Count==0){TempData["error"]="Sevk edilecek hazırlanmış lot bulunmuyor.";return RedirectToAction(nameof(DepoGorevDetay),new{id});}
        var now=DateTime.Now;var user=User.Identity?.Name;
            var materialIds=taskLots.Select(x=>x.Reservation.MaterialId).Distinct().ToList();
            var converter=await ProductionStockUnitConverter.LoadAsync(_context,materialIds,ct);
            var requirements=await _context.PrdMaterialRequirements.Where(x=>items.Select(i=>i.MaterialRequirementId).Contains(x.ID)&&x.IsDelete!=true).ToDictionaryAsync(x=>x.ID,ct);
            var balanceRows=(await ProductionStockLotReader.LoadAsync(_context,task.SourceWarehouseId,ct,materialIds:materialIds,includeEmpty:true)).ToDictionary(x=>x.Lot.ID);
            var reservationUnits=new Dictionary<int,int>();
            foreach(var row in taskLots)
            {
                if(!balanceRows.TryGetValue(row.SourceLot.ID,out var balance)||!requirements.TryGetValue(row.Reservation.MaterialRequirementId,out var requirement))throw new InvalidOperationException("Sevk lotu veya ihtiyaç kaydı bulunamadı.");
                var taskItem=items.Single(x=>x.ID==row.TaskLot.WarehouseTaskItemId);
                if(taskItem.MaterialRequirementId!=requirement.ID||taskItem.MaterialId!=requirement.MaterialId||taskItem.UnitId!=requirement.UnitId)throw new InvalidOperationException("Görev satırının ihtiyaç/birim bağlantısı değişmiş.");
                reservationUnits[row.TaskLot.ID]=FlowUnit(row.Reservation,requirement,balance,converter);
                var quantity=(row.TaskLot.PreparedQuantity??row.TaskLot.Quantity)-(row.TaskLot.ShippedQuantity??0);
                if(quantity<=0||quantity>row.Reservation.ReservedQuantity-row.Reservation.UsedQuantity-row.Reservation.ReleasedQuantity)throw new InvalidOperationException("Hazırlanan sevk miktarı aktif rezervasyonu aşıyor; hazırlığı yeniden kontrol ediniz.");
            }
            foreach(var group in taskLots.GroupBy(x=>x.SourceLot.ID))
            {
                var balance=balanceRows[group.Key];
                var shipment=group.Sum(x=>converter.Quantity(x.Reservation.MaterialId,reservationUnits[x.TaskLot.ID],(x.TaskLot.PreparedQuantity??x.TaskLot.Quantity)-(x.TaskLot.ShippedQuantity??0)));
                var own=group.Sum(x=>balance.ReservationQuantities.GetValueOrDefault(x.Reservation.ID));var available=Math.Max(0,balance.PhysicalQuantity-balance.ReservedQuantity+own);
                if(shipment>available||balance.PhysicalQuantity<=0)throw new InvalidOperationException($"{balance.Lot.LotNumber}: sevk için yeterli stok kalmadı ({available:0.######} {balance.Unit}).");
            }
            var document=new PrdInventoryDocument{DocumentNumber=$"USEV-{now:yyyyMMddHHmmssfff}-{task.ID}",Type=PrdInventoryDocumentType.WarehouseTransfer,Status=PrdInventoryDocumentStatus.Posted,DocumentDate=now,PostingDate=now,PostedUserId=user,SourceWarehouseId=task.SourceWarehouseId,TargetWarehouseId=task.TargetWarehouseId,CurrencyCode="TRY",ExchangeRate=1,SourceDocumentType="ProductionOrder",SourceDocumentId=task.ProductionOrderId,Notes=$"{task.TaskNumber} üretim malzemesi sevki",IsActive=true,IsDelete=false,CreateDate=now,CreateUserID=user};_context.PrdInventoryDocuments.Add(document);await _context.SaveChangesAsync(ct);
            var sequence=0;var shipmentTotalCost=0m;
            foreach(var allocation in taskLots)
            {
                var sourceLot=allocation.SourceLot;var reservation=allocation.Reservation;
                var reservedQuantity=(allocation.TaskLot.PreparedQuantity??allocation.TaskLot.Quantity)-(allocation.TaskLot.ShippedQuantity??0);
                var quantity=converter.Quantity(reservation.MaterialId,reservationUnits[allocation.TaskLot.ID],reservedQuantity);var balance=balanceRows[sourceLot.ID];
                var unitCost=balance.StockValue/balance.PhysicalQuantity;var totalCost=TakeFlowValue(balance,quantity);shipmentTotalCost+=totalCost;var targetLot=await GetOrCreateProductionTargetLotAsync(sourceLot,task.TargetWarehouseId,now,user,ct);
                var line=new PrdInventoryDocumentLine{InventoryDocumentId=document.ID,Sequence=++sequence,MaterialId=reservation.MaterialId,UnitId=converter.BaseUnitId(reservation.MaterialId),SourceStockLotId=sourceLot.ID,TargetStockLotId=targetLot.ID,LotNumber=sourceLot.LotNumber,ProductionDate=sourceLot.ProductionDate,ExpirationDate=sourceLot.ExpirationDate,Quantity=quantity,OriginalUnitCost=unitCost,CurrencyCode="TRY",ExchangeRate=1,UnitCost=unitCost,TotalCost=totalCost,CostSource=PrdStockCostSource.Transfer,Notes=task.TaskNumber,IsActive=true,IsDelete=false,CreateDate=now,CreateUserID=user};_context.PrdInventoryDocumentLines.Add(line);await _context.SaveChangesAsync(ct);
                _context.PrdStockMovements.Add(CreateWarehouseTaskMovement(document,line,task.SourceWarehouseId,sourceLot.ID,PrdStockDirection.Out,now,user));_context.PrdStockMovements.Add(CreateWarehouseTaskMovement(document,line,task.TargetWarehouseId,targetLot.ID,PrdStockDirection.In,now,user));
                reservation.UsedQuantity+=reservedQuantity;reservation.Status=reservation.UsedQuantity+reservation.ReleasedQuantity>=reservation.ReservedQuantity?PrdReservationStatus.Used:PrdReservationStatus.PartiallyUsed;reservation.UpdateDate=now;reservation.UpdateUserID=user;
                var targetReservation=new PrdStockReservation{MaterialRequirementId=reservation.MaterialRequirementId,MaterialId=reservation.MaterialId,WarehouseId=task.TargetWarehouseId,StockLotId=targetLot.ID,ReservedQuantity=quantity,UsedQuantity=0,ReleasedQuantity=0,Status=PrdReservationStatus.Active,IsActive=true,IsDelete=false,CreateDate=now,CreateUserID=user};
                ProductionReservationUnits.Stamp(targetReservation,requirements[reservation.MaterialRequirementId],line.UnitId,converter);_context.PrdStockReservations.Add(targetReservation);
                allocation.TaskLot.ShippedQuantity=(allocation.TaskLot.ShippedQuantity??0)+reservedQuantity;allocation.TaskLot.UpdateDate=now;allocation.TaskLot.UpdateUserID=user;var item=items.First(x=>x.ID==allocation.TaskLot.WarehouseTaskItemId);
                item.ShippedQuantity+=converter.ConvertQuantity(reservation.MaterialId,reservationUnits[allocation.TaskLot.ID],item.UnitId,reservedQuantity);item.UpdateDate=now;item.UpdateUserID=user;
            }
            document.TotalCost=shipmentTotalCost;var hasShortage=items.Any(x=>x.ShortageQuantity>0||x.PreparedQuantity+0.000001m<x.RequestedQuantity);var hasUnshipped=items.Any(x=>x.PreparedQuantity>x.ShippedQuantity);task.Status=hasShortage?PrdWarehouseTaskStatus.Shortage:(hasUnshipped?PrdWarehouseTaskStatus.Ready:PrdWarehouseTaskStatus.Shipped);task.ShippedDate=now;task.UpdateDate=now;task.UpdateUserID=user;var order=await _context.PrdProductionOrders.FirstAsync(x=>x.ID==task.ProductionOrderId,ct);order.Status=hasShortage?PrdProductionOrderStatus.MaterialWaiting:PrdProductionOrderStatus.WarehousePreparing;order.UpdateDate=now;order.UpdateUserID=user;await _context.SaveChangesAsync(ct);await transaction.CommitAsync(ct);
            TempData[hasShortage?"error":"success"]=hasShortage?"Hazırlanan malzemeler üretim deposuna sevk edildi; eksikler görevde açık kalmaya devam ediyor.":"Hazırlanan malzemeler üretim deposuna sevk edildi. Şimdi teslim onayı verilebilir.";
        }
        catch(InvalidOperationException ex){_context.ChangeTracker.Clear();TempData["error"]=ex.Message;}
        catch(OverflowException){_context.ChangeTracker.Clear();TempData["error"]="Sevk miktarı/maliyeti desteklenen aralığı aşıyor; işlem geri alındı.";}
        return RedirectToAction(nameof(DepoGorevDetay),new{id});
    }

    [HttpPost,ValidateAntiForgeryToken]
    public async Task<IActionResult> DepoGoreviTeslimAl(int id,CancellationToken ct)
    {
        try{
        await using var transaction=await BeginMaterialFlowAsync(id,true,ct);
        var task=await _context.PrdWarehouseTasks.FirstOrDefaultAsync(x=>x.ID==id&&x.IsDelete!=true,ct);if(task==null)return NotFound();if(task.Status!=PrdWarehouseTaskStatus.Shipped){TempData["error"]="Yalnızca tamamen sevk edilmiş görev teslim alınabilir.";return RedirectToAction(nameof(DepoGorevDetay),new{id});}var items=await _context.PrdWarehouseTaskItems.Where(x=>x.WarehouseTaskId==id&&x.IsDelete!=true).ToListAsync(ct);if(items.Any(x=>x.ShortageQuantity>0||x.ShippedQuantity<x.RequestedQuantity)){TempData["error"]="Görevde eksik veya sevk edilmemiş malzeme bulunuyor.";return RedirectToAction(nameof(DepoGorevDetay),new{id});}var now=DateTime.Now;var user=User.Identity?.Name;task.Status=PrdWarehouseTaskStatus.Delivered;task.DeliveredDate=now;task.UpdateDate=now;task.UpdateUserID=user;var order=await _context.PrdProductionOrders.FirstAsync(x=>x.ID==task.ProductionOrderId,ct);order.Status=PrdProductionOrderStatus.Ready;order.UpdateDate=now;order.UpdateUserID=user;await _context.SaveChangesAsync(ct);await transaction.CommitAsync(ct);TempData["success"]="Malzemeler üretim deposunda teslim alındı; üretim emri üretime hazır.";return RedirectToAction(nameof(DepoGorevDetay),new{id});
        }
        catch(InvalidOperationException ex){_context.ChangeTracker.Clear();TempData["error"]=ex.Message;return RedirectToAction(nameof(DepoGorevDetay),new{id});}
    }
    [HttpGet]
    public async Task<IActionResult> Gerceklesen(CancellationToken ct)
    {
        ViewBag.Modul="YeniUretim";
        var model=await(from order in _context.PrdProductionOrders.AsNoTracking()
                        join product in _context.PrdMaterials.AsNoTracking() on order.ProductMaterialId equals product.ID
                        join unit in _context.PrdUnits.AsNoTracking() on order.UnitId equals unit.ID
                        where order.IsDelete!=true&&(order.Status==PrdProductionOrderStatus.Ready||order.Status==PrdProductionOrderStatus.InProduction||order.Status==PrdProductionOrderStatus.Completed)
                        orderby order.Status,order.ID descending
                        select new ProductionExecutionListVM{Id=order.ID,OrderNumber=order.OrderNumber,ProductCode=product.Code,ProductName=product.Name,PlannedQuantity=order.PlannedQuantity,ActualQuantity=order.ActualQuantity,Unit=unit.Name,BatchNumber=order.BatchNumber,Status=order.Status,StartDate=order.StartDate,CompletionDate=order.CompletionDate}).ToListAsync(ct);
        var completedIds=model.Where(x=>x.Status==PrdProductionOrderStatus.Completed).Select(x=>x.Id).ToList();
        if(completedIds.Count>0)
        {
            var results=await _context.PrdProductionResults.AsNoTracking().Where(x=>completedIds.Contains(x.ProductionOrderId)&&x.IsDelete!=true).OrderByDescending(x=>x.ID).ToListAsync(ct);var resultByOrder=results.GroupBy(x=>x.ProductionOrderId).ToDictionary(x=>x.Key,x=>x.First());
            var receiptMovements=await _context.PrdStockMovements.AsNoTracking().Where(x=>x.DocumentId.HasValue&&completedIds.Contains(x.DocumentId.Value)&&x.DocumentType==PrdStockDocumentType.ProductionOrder&&x.MovementType==PrdStockMovementType.ProductionReceipt&&x.Direction==PrdStockDirection.In&&x.IsDelete!=true).Select(x=>new{OrderId=x.DocumentId!.Value,x.TotalCost}).ToListAsync(ct);var receiptCosts=receiptMovements.GroupBy(x=>x.OrderId).ToDictionary(x=>x.Key,x=>x.Sum(y=>y.TotalCost));
            foreach(var item in model.Where(x=>x.Status==PrdProductionOrderStatus.Completed))
            {
                resultByOrder.TryGetValue(item.Id,out var result);var legacyCost=receiptCosts.TryGetValue(item.Id,out var receiptCost)?receiptCost:0;item.MaterialCost=result?.MaterialCost??legacyCost;item.AdditionalCost=(result?.TransportationCost??0)+(result?.LaborCost??0)+(result?.OtherCost??0);item.TotalProductionCost=result?.TotalProductionCost??legacyCost;item.UnitProductionCost=result?.UnitProductionCost??(item.ActualQuantity>0?item.TotalProductionCost/item.ActualQuantity:0);
            }
        }
        return View(model);
    }

    [HttpPost,ValidateAntiForgeryToken]
    public async Task<IActionResult> UretimiBaslat(int id,CancellationToken ct)
    {
        try
        {
        await using var transaction=await BeginMaterialFlowAsync(id,false,ct);
        var order=await _context.PrdProductionOrders.FirstOrDefaultAsync(x=>x.ID==id&&x.IsDelete!=true,ct);if(order==null)return NotFound();
        if(order.Status!=PrdProductionOrderStatus.Ready){TempData["error"]="Yalnızca üretime hazır emir başlatılabilir.";return RedirectToAction(nameof(EmirDetay),new{id});}
        if(await _context.PrdProductionMaterialActuals.AnyAsync(x=>x.ProductionOrderId==id&&x.IsDelete!=true,ct)){TempData["error"]="Bu emrin üretime çıkış kayıtları daha önce oluşturulmuş.";return RedirectToAction(nameof(EmirDetay),new{id});}
        var requirements=await _context.PrdMaterialRequirements.Where(x=>x.ProductionOrderId==id&&x.IsDelete!=true).ToListAsync(ct);var requirementIds=requirements.Select(x=>x.ID).ToList();
        var reservations=await(from reservation in _context.PrdStockReservations
                               join lot in _context.PrdStockLots on reservation.StockLotId equals lot.ID
                               where requirementIds.Contains(reservation.MaterialRequirementId)&&reservation.WarehouseId==order.ProductionWarehouseId&&reservation.IsDelete!=true&&(reservation.Status==PrdReservationStatus.Active||reservation.Status==PrdReservationStatus.PartiallyUsed)
                               select new{Reservation=reservation,Lot=lot}).ToListAsync(ct);
        if(reservations.Count==0){TempData["error"]="Üretim deposunda bu emre ayrılmış lot bulunmuyor.";return RedirectToAction(nameof(EmirDetay),new{id});}
        var materialIds=requirements.Select(x=>x.MaterialId).Distinct().ToList();
        var converter=await ProductionStockUnitConverter.LoadAsync(_context,materialIds,ct);
        var balanceRows=(await ProductionStockLotReader.LoadAsync(_context,order.ProductionWarehouseId,ct,materialIds:materialIds,includeEmpty:true)).ToDictionary(x=>x.Lot.ID);
        var reservationUnits=new Dictionary<int,int>();
        foreach(var row in reservations)
        {
            if(!balanceRows.TryGetValue(row.Lot.ID,out var balance))throw new InvalidOperationException("Üretime çıkış lotunun hareketleri bulunamadı.");
            reservationUnits[row.Reservation.ID]=FlowUnit(row.Reservation,requirements.Single(x=>x.ID==row.Reservation.MaterialRequirementId),balance,converter);
        }
        foreach(var requirement in requirements)
        {
            var reserved=reservations.Where(x=>x.Reservation.MaterialRequirementId==requirement.ID).Sum(x=>converter.ConvertQuantity(requirement.MaterialId,reservationUnits[x.Reservation.ID],requirement.UnitId,x.Reservation.ReservedQuantity-x.Reservation.UsedQuantity-x.Reservation.ReleasedQuantity));if(reserved+0.000001m<requirement.TheoreticalQuantity){TempData["error"]="Üretim deposundaki emir rezervasyonları ihtiyacı karşılamıyor.";return RedirectToAction(nameof(EmirDetay),new{id});}
        }
        foreach(var group in reservations.GroupBy(x=>x.Lot.ID))
        {
            var balance=balanceRows[group.Key];var own=group.Sum(x=>balance.ReservationQuantities.GetValueOrDefault(x.Reservation.ID));
            if(own<=0||own>Math.Max(0,balance.PhysicalQuantity-balance.ReservedQuantity+own))throw new InvalidOperationException($"{balance.Lot.LotNumber}: kullanılabilir stok üretime çıkış için yetersiz.");
        }
        var now=DateTime.Now;var user=User.Identity?.Name;
        var document=new PrdInventoryDocument{DocumentNumber=$"UCIK-{now:yyyyMMddHHmmssfff}-{order.ID}",Type=PrdInventoryDocumentType.ProductionIssue,Status=PrdInventoryDocumentStatus.Posted,DocumentDate=now,PostingDate=now,PostedUserId=user,SourceWarehouseId=order.ProductionWarehouseId,CurrencyCode="TRY",ExchangeRate=1,SourceDocumentType="ProductionOrder",SourceDocumentId=order.ID,Notes=$"{order.OrderNumber} üretime malzeme çıkışı",IsActive=true,IsDelete=false,CreateDate=now,CreateUserID=user};_context.PrdInventoryDocuments.Add(document);await _context.SaveChangesAsync(ct);
        var sequence=0;var totalCost=0m;
        foreach(var group in reservations.GroupBy(x=>new{x.Reservation.MaterialRequirementId,x.Reservation.MaterialId,x.Lot.ID}))
        {
            var first=group.First();var quantity=group.Sum(x=>converter.Quantity(x.Reservation.MaterialId,reservationUnits[x.Reservation.ID],x.Reservation.ReservedQuantity-x.Reservation.UsedQuantity-x.Reservation.ReleasedQuantity));if(quantity<=0)continue;var balance=balanceRows[first.Lot.ID];var unitCost=balance.StockValue/balance.PhysicalQuantity;var lineTotal=TakeFlowValue(balance,quantity);var unitId=converter.BaseUnitId(first.Reservation.MaterialId);
            var line=new PrdInventoryDocumentLine{InventoryDocumentId=document.ID,Sequence=++sequence,MaterialId=first.Reservation.MaterialId,UnitId=unitId,SourceStockLotId=first.Lot.ID,LotNumber=first.Lot.LotNumber,ProductionDate=first.Lot.ProductionDate,ExpirationDate=first.Lot.ExpirationDate,Quantity=quantity,OriginalUnitCost=unitCost,CurrencyCode="TRY",ExchangeRate=1,UnitCost=unitCost,TotalCost=lineTotal,CostSource=PrdStockCostSource.Production,Notes=order.OrderNumber,IsActive=true,IsDelete=false,CreateDate=now,CreateUserID=user};_context.PrdInventoryDocumentLines.Add(line);await _context.SaveChangesAsync(ct);_context.PrdStockMovements.Add(CreateProductionStockMovement(document,line,order.ProductionWarehouseId,first.Lot.ID,PrdStockDirection.Out,PrdStockMovementType.ProductionIssue,order.ID,now,user));
            _context.PrdProductionMaterialActuals.Add(new PrdProductionMaterialActual{ProductionOrderId=order.ID,MaterialRequirementId=first.Reservation.MaterialRequirementId,MaterialId=first.Reservation.MaterialId,StockLotId=first.Lot.ID,UnitId=unitId,IssuedQuantity=quantity,ConsumedQuantity=0,ReturnedQuantity=0,WasteQuantity=0,IsActive=true,IsDelete=false,CreateDate=now,CreateUserID=user});var requirement=requirements.First(x=>x.ID==first.Reservation.MaterialRequirementId);requirement.IssuedQuantity+=converter.ConvertQuantity(requirement.MaterialId,unitId,requirement.UnitId,quantity);totalCost+=lineTotal;
            foreach(var allocation in group){var reservation=allocation.Reservation;var remaining=reservation.ReservedQuantity-reservation.UsedQuantity-reservation.ReleasedQuantity;reservation.UsedQuantity+=remaining;reservation.Status=reservation.UsedQuantity+reservation.ReleasedQuantity>=reservation.ReservedQuantity?PrdReservationStatus.Used:PrdReservationStatus.PartiallyUsed;reservation.UpdateDate=now;reservation.UpdateUserID=user;}
        }
        document.TotalCost=totalCost;order.Status=PrdProductionOrderStatus.InProduction;order.StartDate=now;order.UpdateDate=now;order.UpdateUserID=user;await _context.SaveChangesAsync(ct);await transaction.CommitAsync(ct);TempData["success"]="Malzemeler lotlarıyla üretime çıkarıldı; gerçekleşen tüketim, iade ve fire girişi yapılabilir.";return RedirectToAction(nameof(GerceklesenDetay),new{id});
        }
        catch(InvalidOperationException ex){_context.ChangeTracker.Clear();TempData["error"]=ex.Message;}
        catch(OverflowException){_context.ChangeTracker.Clear();TempData["error"]="Üretime çıkış miktarı/maliyeti desteklenen aralığı aşıyor; işlem geri alındı.";}
        return RedirectToAction(nameof(EmirDetay),new{id});
    }

    [HttpGet]
    public async Task<IActionResult> GerceklesenDetay(int id,CancellationToken ct)
    {
        ViewBag.Modul="YeniUretim";var model=await BuildProductionExecutionDetailAsync(id,null,ct);if(model==null)return NotFound();return View(model);
    }

    [HttpPost,ValidateAntiForgeryToken]
    public async Task<IActionResult> GerceklesenTamamla(ProductionExecutionDetailVM input,CancellationToken ct)
    {
        ViewBag.Modul="YeniUretim";var order=await _context.PrdProductionOrders.FirstOrDefaultAsync(x=>x.ID==input.OrderId&&x.IsDelete!=true,ct);if(order==null)return NotFound();if(order.Status!=PrdProductionOrderStatus.InProduction){TempData["error"]="Yalnızca üretimdeki emir tamamlanabilir.";return RedirectToAction(nameof(GerceklesenDetay),new{id=input.OrderId});}
        var actuals=await _context.PrdProductionMaterialActuals.Where(x=>x.ProductionOrderId==order.ID&&x.IsDelete!=true).ToListAsync(ct);var posted=input.Materials.GroupBy(x=>x.ActualId).ToDictionary(x=>x.Key,x=>x.First());var parsed=new Dictionary<int,(decimal Consumed,decimal Returned,decimal Waste,string? WasteReason,string? Notes)>();
        if(!TryParseProductionDecimal(input.ActualQuantityInput,out var outputQuantity)||outputQuantity<=0)ModelState.AddModelError(nameof(input.ActualQuantityInput),"Gerçekleşen mamul miktarı sıfırdan büyük olmalıdır.");
        var transportationCost=0m;var laborCost=0m;var otherCost=0m;
        if(!string.IsNullOrWhiteSpace(input.TransportationCostInput)&&(!TryParseProductionDecimal(input.TransportationCostInput,out transportationCost)||transportationCost<0))ModelState.AddModelError(nameof(input.TransportationCostInput),"Nakliye maliyeti sıfır veya daha büyük geçerli bir tutar olmalıdır.");
        if(!string.IsNullOrWhiteSpace(input.LaborCostInput)&&(!TryParseProductionDecimal(input.LaborCostInput,out laborCost)||laborCost<0))ModelState.AddModelError(nameof(input.LaborCostInput),"İşçilik maliyeti sıfır veya daha büyük geçerli bir tutar olmalıdır.");
        if(!string.IsNullOrWhiteSpace(input.OtherCostInput)&&(!TryParseProductionDecimal(input.OtherCostInput,out otherCost)||otherCost<0))ModelState.AddModelError(nameof(input.OtherCostInput),"Diğer gider sıfır veya daha büyük geçerli bir tutar olmalıdır.");
        if(otherCost>0&&string.IsNullOrWhiteSpace(input.OtherCostDescription))ModelState.AddModelError(nameof(input.OtherCostDescription),"Diğer gider girildiğinde açıklama zorunludur.");
        if(input.ProductionDate==default)ModelState.AddModelError(nameof(input.ProductionDate),"Üretim tarihi zorunludur.");var product=await _context.PrdMaterials.AsNoTracking().FirstAsync(x=>x.ID==order.ProductMaterialId,ct);if(product.RequiresExpirationDate&&!input.ExpirationDate.HasValue)ModelState.AddModelError(nameof(input.ExpirationDate),"Mamul için son kullanma tarihi zorunludur.");if(input.ExpirationDate.HasValue&&input.ExpirationDate.Value.Date<input.ProductionDate.Date)ModelState.AddModelError(nameof(input.ExpirationDate),"Son kullanma tarihi üretim tarihinden önce olamaz.");
        var existingResultLot=await _context.PrdStockLots.AsNoTracking().FirstOrDefaultAsync(x=>x.MaterialId==order.ProductMaterialId&&x.WarehouseId==order.ProductionWarehouseId&&x.LotNumber==order.BatchNumber&&x.IsDelete!=true,ct);
        if(existingResultLot!=null&&(existingResultLot.ProductionDate?.Date!=input.ProductionDate.Date||existingResultLot.ExpirationDate?.Date!=input.ExpirationDate?.Date))ModelState.AddModelError(string.Empty,$"{order.BatchNumber} parti numarası bu depoda farklı üretim veya son kullanma tarihiyle kayıtlı.");
        foreach(var actual in actuals)
        {
            if(!posted.TryGetValue(actual.ID,out var row)){ModelState.AddModelError(string.Empty,"Gerçekleşen malzeme satırlarından biri eksik.");continue;}if(!TryParseProductionDecimal(row.ConsumedQuantityInput,out var consumed)||consumed<0||!TryParseProductionDecimal(row.ReturnedQuantityInput,out var returned)||returned<0||!TryParseProductionDecimal(row.WasteQuantityInput,out var waste)||waste<0){ModelState.AddModelError(string.Empty,$"{row.MaterialCode} / {row.LotNumber} miktarlarından biri geçersiz.");continue;}if(Math.Abs(consumed+returned+waste-actual.IssuedQuantity)>0.000001m)ModelState.AddModelError(string.Empty,$"{row.MaterialCode} / {row.LotNumber}: tüketilen + iade + fire, üretime verilen {actual.IssuedQuantity:0.######} miktarına eşit olmalıdır.");if(waste>0&&string.IsNullOrWhiteSpace(row.WasteReason))ModelState.AddModelError(string.Empty,$"{row.MaterialCode} / {row.LotNumber} için fire nedeni girilmelidir.");parsed[actual.ID]=(consumed,returned,waste,row.WasteReason?.Trim(),row.Notes?.Trim());
        }
        if(actuals.Count==0)ModelState.AddModelError(string.Empty,"Üretime çıkmış malzeme kaydı bulunmuyor.");
        if(!ModelState.IsValid){var invalidModel=await BuildProductionExecutionDetailAsync(order.ID,input,ct);return View(nameof(GerceklesenDetay),invalidModel!);}
        var lotIds=actuals.Select(x=>x.StockLotId).Distinct().ToList();var issueCosts=await _context.PrdStockMovements.AsNoTracking().Where(x=>x.DocumentType==PrdStockDocumentType.ProductionOrder&&x.DocumentId==order.ID&&x.MovementType==PrdStockMovementType.ProductionIssue&&x.Direction==PrdStockDirection.Out&&x.StockLotId.HasValue&&lotIds.Contains(x.StockLotId.Value)&&x.IsDelete!=true).GroupBy(x=>x.StockLotId!.Value).Select(g=>new{StockLotId=g.Key,Quantity=g.Sum(x=>x.Quantity),Value=g.Sum(x=>x.TotalCost)}).ToDictionaryAsync(x=>x.StockLotId,ct);if(actuals.Any(x=>!issueCosts.ContainsKey(x.StockLotId)||issueCosts[x.StockLotId].Quantity<=0)){ModelState.AddModelError(string.Empty,"Üretime çıkış maliyetlerinden biri bulunamadı.");var invalidModel=await BuildProductionExecutionDetailAsync(order.ID,input,ct);return View(nameof(GerceklesenDetay),invalidModel!);}
        var requirements=await _context.PrdMaterialRequirements.Where(x=>x.ProductionOrderId==order.ID&&x.IsDelete!=true).ToDictionaryAsync(x=>x.ID,ct);var unitIds=actuals.Select(x=>x.UnitId).Concat(requirements.Values.Select(x=>x.UnitId)).Append(order.UnitId).Distinct().ToList();var units=await _context.PrdUnits.AsNoTracking().Where(x=>unitIds.Contains(x.ID)).Select(x=>new{x.ID,x.Code,x.Name}).ToDictionaryAsync(x=>x.ID,ct);var lots=await _context.PrdStockLots.Where(x=>lotIds.Contains(x.ID)).ToDictionaryAsync(x=>x.ID,ct);var now=DateTime.Now;var user=User.Identity?.Name;
        var executionConverter=await ProductionStockUnitConverter.LoadAsync(_context,actuals.Select(x=>x.MaterialId).Distinct().ToList(),ct);
        try
        {
            foreach(var actual in actuals)executionConverter.FactorBetween(actual.MaterialId,actual.UnitId,requirements[actual.MaterialRequirementId].UnitId);
            var usedReservations=await _context.PrdStockReservations.AsNoTracking().Where(x=>requirements.Keys.Contains(x.MaterialRequirementId)&&x.UnitId!=null&&x.IsDelete!=true).ToListAsync(ct);
            foreach(var reservation in usedReservations)ProductionReservationUnits.Validate(reservation,requirements[reservation.MaterialRequirementId],reservation.UnitId!.Value,executionConverter);
        }
        catch(InvalidOperationException ex){ModelState.AddModelError(string.Empty,ex.Message);return View(nameof(GerceklesenDetay),(await BuildProductionExecutionDetailAsync(order.ID,input,ct))!);}
        await using var transaction=await _context.Database.BeginTransactionAsync(ct);PrdInventoryDocument? returnDocument=null;var returnRows=actuals.Where(x=>parsed[x.ID].Returned>0).ToList();if(returnRows.Count>0){returnDocument=new PrdInventoryDocument{DocumentNumber=$"UIAD-{now:yyyyMMddHHmmssfff}-{order.ID}",Type=PrdInventoryDocumentType.ProductionReturn,Status=PrdInventoryDocumentStatus.Posted,DocumentDate=now,PostingDate=now,PostedUserId=user,TargetWarehouseId=order.ProductionWarehouseId,CurrencyCode="TRY",ExchangeRate=1,SourceDocumentType="ProductionOrder",SourceDocumentId=order.ID,Notes=$"{order.OrderNumber} üretimden artan malzeme iadesi",IsActive=true,IsDelete=false,CreateDate=now,CreateUserID=user};_context.PrdInventoryDocuments.Add(returnDocument);await _context.SaveChangesAsync(ct);}
        var returnSequence=0;var returnTotal=0m;var netMaterialCost=0m;
        foreach(var actual in actuals)
        {
            var values=parsed[actual.ID];var issueCost=issueCosts[actual.StockLotId];var unitCost=issueCost.Value/issueCost.Quantity;netMaterialCost+=(values.Consumed+values.Waste)*unitCost;actual.ConsumedQuantity=values.Consumed;actual.ReturnedQuantity=values.Returned;actual.WasteQuantity=values.Waste;actual.WasteReason=values.WasteReason;actual.Notes=values.Notes;actual.UpdateDate=now;actual.UpdateUserID=user;var requirement=requirements[actual.MaterialRequirementId];requirement.ConsumedQuantity+=executionConverter.ConvertQuantity(actual.MaterialId,actual.UnitId,requirement.UnitId,values.Consumed);requirement.ReturnedQuantity+=executionConverter.ConvertQuantity(actual.MaterialId,actual.UnitId,requirement.UnitId,values.Returned);requirement.WasteQuantity+=executionConverter.ConvertQuantity(actual.MaterialId,actual.UnitId,requirement.UnitId,values.Waste);requirement.UpdateDate=now;requirement.UpdateUserID=user;
            if(values.Returned>0&&returnDocument!=null){var lot=lots[actual.StockLotId];var total=values.Returned*unitCost;var line=new PrdInventoryDocumentLine{InventoryDocumentId=returnDocument.ID,Sequence=++returnSequence,MaterialId=actual.MaterialId,UnitId=actual.UnitId,TargetStockLotId=lot.ID,LotNumber=lot.LotNumber,ProductionDate=lot.ProductionDate,ExpirationDate=lot.ExpirationDate,Quantity=values.Returned,OriginalUnitCost=unitCost,CurrencyCode="TRY",ExchangeRate=1,UnitCost=unitCost,TotalCost=total,CostSource=PrdStockCostSource.Production,Notes=order.OrderNumber,IsActive=true,IsDelete=false,CreateDate=now,CreateUserID=user};_context.PrdInventoryDocumentLines.Add(line);await _context.SaveChangesAsync(ct);_context.PrdStockMovements.Add(CreateProductionStockMovement(returnDocument,line,order.ProductionWarehouseId,lot.ID,PrdStockDirection.In,PrdStockMovementType.ProductionReturn,order.ID,now,user));returnTotal+=total;}
        }
        if(returnDocument!=null)returnDocument.TotalCost=returnTotal;
        var totalProductionCost=netMaterialCost+transportationCost+laborCost+otherCost;var outputUnitCost=totalProductionCost/outputQuantity;
        var receiptDocument=new PrdInventoryDocument{DocumentNumber=$"UMAM-{now:yyyyMMddHHmmssfff}-{order.ID}",Type=PrdInventoryDocumentType.ProductionReceipt,Status=PrdInventoryDocumentStatus.Posted,DocumentDate=input.ProductionDate,PostingDate=now,PostedUserId=user,TargetWarehouseId=order.ProductionWarehouseId,CurrencyCode="TRY",ExchangeRate=1,TotalCost=totalProductionCost,SourceDocumentType="ProductionOrder",SourceDocumentId=order.ID,Notes=$"{order.OrderNumber} mamul girişi",IsActive=true,IsDelete=false,CreateDate=now,CreateUserID=user};_context.PrdInventoryDocuments.Add(receiptDocument);await _context.SaveChangesAsync(ct);
        var resultLot=await GetOrCreateProductionLotAsync(order.ProductMaterialId,order.ProductionWarehouseId,order.BatchNumber,input.ProductionDate,input.ExpirationDate,now,user,ct);
        var receiptLine=new PrdInventoryDocumentLine{InventoryDocumentId=receiptDocument.ID,Sequence=1,MaterialId=order.ProductMaterialId,UnitId=order.UnitId,TargetStockLotId=resultLot.ID,LotNumber=resultLot.LotNumber,ProductionDate=input.ProductionDate,ExpirationDate=input.ExpirationDate,Quantity=outputQuantity,OriginalUnitCost=outputUnitCost,CurrencyCode="TRY",ExchangeRate=1,UnitCost=outputUnitCost,TotalCost=totalProductionCost,CostSource=PrdStockCostSource.Production,Notes=input.Notes?.Trim(),IsActive=true,IsDelete=false,CreateDate=now,CreateUserID=user};_context.PrdInventoryDocumentLines.Add(receiptLine);await _context.SaveChangesAsync(ct);
        _context.PrdStockMovements.Add(CreateProductionStockMovement(receiptDocument,receiptLine,order.ProductionWarehouseId,resultLot.ID,PrdStockDirection.In,PrdStockMovementType.ProductionReceipt,order.ID,now,user));
        _context.PrdProductionResults.Add(new PrdProductionResult{ProductionOrderId=order.ID,ProductMaterialId=order.ProductMaterialId,WarehouseId=order.ProductionWarehouseId,UnitId=order.UnitId,ActualQuantity=outputQuantity,BatchNumber=order.BatchNumber,ProductionDate=input.ProductionDate,ExpirationDate=input.ExpirationDate,StockLotId=resultLot.ID,MaterialCost=netMaterialCost,TransportationCost=transportationCost,LaborCost=laborCost,OtherCost=otherCost,TotalProductionCost=totalProductionCost,UnitProductionCost=outputUnitCost,OtherCostDescription=input.OtherCostDescription?.Trim(),Notes=input.Notes?.Trim(),IsActive=true,IsDelete=false,CreateDate=now,CreateUserID=user});
        order.ActualQuantity=outputQuantity;order.Status=PrdProductionOrderStatus.Completed;order.CompletionDate=now;order.UpdateDate=now;order.UpdateUserID=user;await _context.SaveChangesAsync(ct);await transaction.CommitAsync(ct);TempData["success"]=$"Üretim tamamlandı; toplam {totalProductionCost:N2} ₺ maliyetle mamul stoklarına işlendi.";return RedirectToAction(nameof(GerceklesenDetay),new{id=order.ID});
    }
    public IActionResult Izlenebilirlik() => ModulSayfasi("Lot ve Parti İzlenebilirliği", "Hammadde lotundan mamul partisine izleme bu ekranda yapılacak.");
    public IActionResult Raporlar() => ModulSayfasi("Üretim Raporları", "Planlanan ve gerçekleşen üretim karşılaştırmaları burada yer alacak.");

    private IActionResult ModulSayfasi(string baslik, string aciklama)
    {
        ViewBag.Modul = "YeniUretim";
        ViewBag.Baslik = baslik;
        ViewBag.Aciklama = aciklama;
        return View("ModulSayfasi");
    }

    private List<ProductionPlanningSessionItem> ReadPlanningList(){var json=HttpContext.Session.GetString(PlanningSessionKey);return string.IsNullOrWhiteSpace(json)?[]:JsonSerializer.Deserialize<List<ProductionPlanningSessionItem>>(json)??[];}
    private void SavePlanningList(List<ProductionPlanningSessionItem> list)=>HttpContext.Session.SetString(PlanningSessionKey,JsonSerializer.Serialize(list));
    private static bool TryParseProductionDecimal(string? value,out decimal result)
    {
        result=0;if(string.IsNullOrWhiteSpace(value))return false;
        var normalized=value.Trim().Replace(" ",string.Empty);
        if(normalized.Contains(',')&&normalized.Contains('.'))normalized=normalized.LastIndexOf(',')>normalized.LastIndexOf('.')?normalized.Replace(".",string.Empty).Replace(',','.'):normalized.Replace(",",string.Empty);
        else if(normalized.Contains(','))normalized=normalized.Replace(',','.');
        return decimal.TryParse(normalized,NumberStyles.AllowLeadingSign|NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out result);
    }

    private static bool IsLegacyOpeningMovement(string? code,string? name)
    {
        static string Normalize(string? value)=>string.IsNullOrWhiteSpace(value)?string.Empty:value.Trim().ToUpper(new CultureInfo("tr-TR"));
        return Normalize(code).Contains("DEVİR")||Normalize(code).Contains("DEVIR")||Normalize(name).Contains("DEVİR")||Normalize(name).Contains("DEVIR");
    }

    private void FillWarehouseTypes()=>ViewBag.WarehouseTypes=Enum.GetValues<PrdWarehouseType>().Select(x=>new SelectListItem(x.ToTurkish(),((int)x).ToString())).ToList();
    private static void NormalizeWarehouseForm(WarehouseFormVM model){model.Code=(model.Code??string.Empty).Trim().ToUpperInvariant();model.Name=(model.Name??string.Empty).Trim();model.Description=string.IsNullOrWhiteSpace(model.Description)?null:model.Description.Trim();}
    private async Task ValidateWarehouseForm(WarehouseFormVM model,int? currentId,CancellationToken ct)
    {
        if(!Enum.IsDefined(model.Type)||model.Type==0)ModelState.AddModelError(nameof(model.Type),"Geçerli bir depo türü seçiniz.");
        if(!string.IsNullOrWhiteSpace(model.Code)&&await _context.PrdWarehouses.AnyAsync(x=>x.Code==model.Code&&x.ID!=currentId&&x.IsDelete!=true,ct))ModelState.AddModelError(nameof(model.Code),"Bu depo kodu zaten kullanılıyor.");
    }

    private async Task<LegacyStockImportVM> BuildLegacyStockImportModel(int? legacyWarehouseId,int? targetWarehouseId,CancellationToken ct)
    {
        var model=new LegacyStockImportVM{LegacyWarehouseId=legacyWarehouseId,TargetWarehouseId=targetWarehouseId};
        model.LegacyWarehouses=await _context.MalzemeDepo.AsNoTracking().Where(x=>x.IsActive==true&&x.IsDelete==false).OrderBy(x=>x.Kod).Select(x=>new SelectListItem((x.Kod??"")+" - "+x.Ad,x.ID.ToString())).ToListAsync(ct);
        model.TargetWarehouses=await _context.PrdWarehouses.AsNoTracking().Where(x=>x.IsActive!=false&&x.IsDelete!=true).OrderBy(x=>x.Type).ThenBy(x=>x.Code).Select(x=>new SelectListItem(x.Code+" - "+x.Name,x.ID.ToString())).ToListAsync(ct);
        if(!legacyWarehouseId.HasValue||!targetWarehouseId.HasValue)return model;
        var prefix=$"DEVIR-{legacyWarehouseId.Value}-{targetWarehouseId.Value}-";model.AlreadyImported=await _context.PrdStockMovements.AsNoTracking().AnyAsync(x=>x.DocumentNumber.StartsWith(prefix)&&x.IsDelete!=true,ct);
        var oldRows=await(from stock in _context.MalzemeStok.AsNoTracking() join material in _context.Malzeme.AsNoTracking() on stock.MalzemeID equals material.ID join unit in _context.MalzemeBirim.AsNoTracking() on material.BirimID equals unit.ID where stock.DepoID==legacyWarehouseId.Value&&stock.IsActive==true&&stock.IsDelete==false&&material.IsDelete==false select new{stock.MalzemeID,Code=material.Kod,LogoCode=material.LogoKod,Name=material.Ad,Unit=unit.Ad,MaterialCost=material.Maliyet,CriticalQuantity=material.KritikMiktar,stock.LotNumara,stock.SktTarih,stock.GirisCikis,stock.Miktar}).ToListAsync(ct);
        var legacyMaterialIds=oldRows.Select(x=>x.MalzemeID).Distinct().ToList();
        var costCandidates=await(from stock in _context.MalzemeStok.AsNoTracking() join movementType in _context.MalzemeHareketTur.AsNoTracking() on stock.HareketTurID equals movementType.ID where legacyMaterialIds.Contains(stock.MalzemeID)&&stock.IsActive==true&&stock.IsDelete==false&&stock.GirisCikis&&stock.Maliyet>0 select new{stock.ID,stock.MalzemeID,Lot=(stock.LotNumara??string.Empty).Trim(),stock.Maliyet,stock.Tarih,MovementCode=movementType.Kod,MovementName=movementType.Ad}).ToListAsync(ct);
        costCandidates=costCandidates.Where(x=>IsLegacyOpeningMovement(x.MovementCode,x.MovementName)).ToList();
        var balances=oldRows.GroupBy(x=>new{x.MalzemeID,x.Code,x.LogoCode,x.Name,x.Unit,x.MaterialCost,x.CriticalQuantity,Lot=(x.LotNumara??string.Empty).Trim()}).Select(g=>new{g.Key.MalzemeID,g.Key.Code,g.Key.LogoCode,g.Key.Name,g.Key.Unit,g.Key.MaterialCost,g.Key.CriticalQuantity,g.Key.Lot,Expiration=g.Where(x=>x.SktTarih.HasValue&&x.SktTarih.Value.Year>1900).Select(x=>x.SktTarih).Min(),Quantity=g.Sum(x=>Convert.ToDecimal(x.GirisCikis?x.Miktar:-x.Miktar))}).ToList();
        var prdMaterials=await _context.PrdMaterials.AsNoTracking().Where(x=>x.IsDelete!=true).Select(x=>new{x.ID,x.Code,x.LogoCode}).ToListAsync(ct);
        foreach(var materialGroup in balances.GroupBy(x=>x.MalzemeID))
        {
            var totalBalance=materialGroup.Sum(x=>x.Quantity);if(totalBalance<=0)continue;
            var positiveLots=materialGroup.Where(x=>x.Quantity>0).OrderBy(x=>x.Expiration??DateTime.MaxValue).ThenBy(x=>x.Lot).ToList();var amountToDeduct=Math.Max(0,positiveLots.Sum(x=>x.Quantity)-totalBalance);
            foreach(var x in positiveLots)
            {
                var deduction=Math.Min(amountToDeduct,x.Quantity);var quantity=x.Quantity-deduction;amountToDeduct-=deduction;if(quantity<=0)continue;
                var match=prdMaterials.FirstOrDefault(p=>string.Equals(p.Code,x.Code,StringComparison.OrdinalIgnoreCase)||(!string.IsNullOrWhiteSpace(x.LogoCode)&&(string.Equals(p.Code,x.LogoCode,StringComparison.OrdinalIgnoreCase)||string.Equals(p.LogoCode,x.LogoCode,StringComparison.OrdinalIgnoreCase)))||(!string.IsNullOrWhiteSpace(p.LogoCode)&&string.Equals(p.LogoCode,x.Code,StringComparison.OrdinalIgnoreCase)));
                var materialCost=costCandidates.Where(c=>c.MalzemeID==x.MalzemeID).OrderBy(c=>c.Tarih).ThenBy(c=>c.ID).FirstOrDefault();
                decimal? unitCost=null;var costSource=string.Empty;
                if(materialCost!=null){unitCost=Convert.ToDecimal(materialCost.Maliyet);costSource="Malzemenin ilk maliyetli devir kaydı";}
                else if(x.MaterialCost.HasValue&&x.MaterialCost.Value>0){unitCost=Convert.ToDecimal(x.MaterialCost.Value);costSource="Eski malzeme kartı maliyeti";}
                model.Lines.Add(new LegacyStockImportLineVM{LegacyMaterialId=x.MalzemeID,PrdMaterialId=match?.ID,MaterialCode=x.Code??x.LogoCode??string.Empty,MaterialName=x.Name??string.Empty,LotNumber=x.Lot,ExpirationDate=x.Expiration,Quantity=quantity,Unit=x.Unit??string.Empty,UnitCost=unitCost,TotalCost=unitCost*quantity,CostSource=unitCost.HasValue?costSource:"Maliyet bulunamadı",CriticalQuantity=x.CriticalQuantity.HasValue?Convert.ToDecimal(x.CriticalQuantity.Value):null});
            }
        }
        model.Lines=model.Lines.OrderBy(x=>x.MaterialCode).ThenBy(x=>x.ExpirationDate).ToList();
        return model;
    }

    private static decimal ConvertProductionQuantity(decimal quantity,int sourceUnitId,string? sourceCode,string? sourceName,int targetUnitId,string? targetCode,string? targetName)
    {
        if(sourceUnitId==targetUnitId)return quantity;
        var source=ResolveProductionUnit(sourceCode,sourceName);var target=ResolveProductionUnit(targetCode,targetName);
        if(source.HasValue&&target.HasValue&&source.Value.Family==target.Value.Family)return quantity*source.Value.Factor/target.Value.Factor;
        return 0m;
    }

    private static bool TryConvertCapacityQuantity(decimal quantity,int materialId,IReadOnlyList<CapacityUnitConversionRule> rules,int sourceUnitId,string? sourceCode,string? sourceName,int targetUnitId,string? targetCode,string? targetName,out decimal converted)
    {
        converted=0m;
        if(sourceUnitId==targetUnitId){converted=quantity;return true;}
        var source=ResolveProductionUnit(sourceCode,sourceName);var target=ResolveProductionUnit(targetCode,targetName);
        if(source.HasValue&&target.HasValue&&source.Value.Family==target.Value.Family)
        {
            converted=quantity*source.Value.Factor/target.Value.Factor;
            return true;
        }
        var applicable=rules.Where(x=>x.MaterialId==materialId||!x.MaterialId.HasValue).OrderByDescending(x=>x.MaterialId.HasValue).ToList();
        var direct=applicable.FirstOrDefault(x=>CapacityUnitMatches(sourceUnitId,sourceCode,sourceName,x.FromUnitId,x.FromCode,x.FromName)&&CapacityUnitMatches(targetUnitId,targetCode,targetName,x.ToUnitId,x.ToCode,x.ToName));
        if(direct!=null){converted=quantity*direct.Factor;return true;}
        var reverse=applicable.FirstOrDefault(x=>CapacityUnitMatches(sourceUnitId,sourceCode,sourceName,x.ToUnitId,x.ToCode,x.ToName)&&CapacityUnitMatches(targetUnitId,targetCode,targetName,x.FromUnitId,x.FromCode,x.FromName));
        if(reverse!=null){converted=quantity/reverse.Factor;return true;}
        return false;
    }

    private static bool CapacityUnitMatches(int unitId,string? code,string? name,int targetUnitId,string? targetCode,string? targetName)
    {
        return unitId==targetUnitId||string.Equals(ProductionUnitNormalizer.CanonicalCode(code,name),ProductionUnitNormalizer.CanonicalCode(targetCode,targetName),StringComparison.OrdinalIgnoreCase);
    }

    private static (string Family,decimal Factor)? ResolveProductionUnit(string? code,string? name)
    {
        static string Normalize(string? value)
        {
            var text=(value??string.Empty).Trim().ToUpper(new CultureInfo("tr-TR")).Replace('İ','I');
            return new string(text.Where(char.IsLetterOrDigit).ToArray());
        }
        foreach(var value in new[]{Normalize(code),Normalize(name)}.Where(x=>x.Length>0))
        {
            if(value is "KG" or "KILOGRAM" or "KILO")return ("MASS",1000m);
            if(value is "G" or "GR" or "GRAM" or "GRM")return ("MASS",1m);
            if(value is "MG" or "MILIGRAM" or "MILLIGRAM")return ("MASS",0.001m);
            if(value is "MCG" or "UG" or "MIKROGRAM")return ("MASS",0.000001m);
            if(value is "L" or "LT" or "LITRE" or "LITER")return ("VOLUME",1000m);
            if(value is "ML" or "MILILITRE" or "MILILITER")return ("VOLUME",1m);
            if(value is "ADET" or "AD" or "PCS" or "PIECE" or "EA")return ("COUNT",1m);
        }
        var exact=Normalize(code);if(exact.Length==0)exact=Normalize(name);
        return exact.Length==0?null:($"EXACT:{exact}",1m);
    }

    private sealed class CapacityUnitConversionRule
    {
        public int? MaterialId { get; set; }
        public int FromUnitId { get; set; }
        public string FromCode { get; set; }=string.Empty;
        public string FromName { get; set; }=string.Empty;
        public int ToUnitId { get; set; }
        public string ToCode { get; set; }=string.Empty;
        public string ToName { get; set; }=string.Empty;
        public decimal Factor { get; set; }
    }

    private async Task<ProductionPlanningVM> BuildPlanningModel(List<ProductionPlanningSessionItem> selected,CancellationToken ct)
    {
        var model=new ProductionPlanningVM();
        model.Recipes=await(from version in _context.PrdRecipeVersions.AsNoTracking() join recipe in _context.PrdRecipes.AsNoTracking() on version.RecipeId equals recipe.ID join product in _context.PrdMaterials.AsNoTracking() on recipe.ProductMaterialId equals product.ID where version.Status==PrdRecipeStatus.Active&&version.IsDelete!=true&&recipe.IsDelete!=true&&product.IsActive!=false&&product.IsDelete!=true orderby product.Code select new SelectListItem(product.Code+" - "+product.Name+" (v"+version.VersionNumber+")",version.ID.ToString())).ToListAsync(ct);
        if(selected.Count==0)return model;
        var ids=selected.Select(x=>x.RecipeVersionId).ToList();
        var data=await(from version in _context.PrdRecipeVersions.AsNoTracking() join recipe in _context.PrdRecipes.AsNoTracking() on version.RecipeId equals recipe.ID join product in _context.PrdMaterials.AsNoTracking() on recipe.ProductMaterialId equals product.ID join unit in _context.PrdUnits.AsNoTracking() on version.UnitId equals unit.ID where ids.Contains(version.ID)&&version.IsDelete!=true select new{Version=version,Recipe=recipe,Product=product,Unit=unit}).ToListAsync(ct);
        model.Plans=data.Select(x=>{var session=selected.First(s=>s.RecipeVersionId==x.Version.ID);return new ProductionPlanningLineVM{RecipeVersionId=x.Version.ID,ProductMaterialId=x.Product.ID,UnitId=x.Version.UnitId,ProductCode=x.Product.Code,ProductName=x.Product.Name,VersionNumber=x.Version.VersionNumber,Quantity=session.Quantity,Unit=x.Unit.Name,OrderSourceCount=session.OrderSources.Select(s=>s.CustomerOrderLineId).Distinct().Count(),OrderSourceQuantity=session.OrderSources.Sum(s=>s.Quantity)};}).ToList();
        var recipeItems=await(from item in _context.PrdRecipeItems.AsNoTracking() join material in _context.PrdMaterials.AsNoTracking() on item.MaterialId equals material.ID join unit in _context.PrdUnits.AsNoTracking() on item.UnitId equals unit.ID where ids.Contains(item.RecipeVersionId)&&item.IsDelete!=true&&material.IsDelete!=true select new{Item=item,Material=material,Unit=unit}).ToListAsync(ct);
        var requirements=recipeItems.Select(x=>{var theoretical=x.Item.Quantity/data.First(d=>d.Version.ID==x.Item.RecipeVersionId).Version.BaseQuantity*selected.First(s=>s.RecipeVersionId==x.Item.RecipeVersionId).Quantity;return new{x.Material,x.Unit,Theoretical=theoretical,Waste=theoretical*x.Item.PlannedWasteRate/100m};}).GroupBy(x=>new{x.Material.ID,x.Material.Code,MaterialName=x.Material.Name,x.Material.Type,UnitId=x.Unit.ID,UnitCode=x.Unit.Code,UnitName=x.Unit.Name}).Select(g=>new{g.Key,Theoretical=g.Sum(x=>x.Theoretical),Waste=g.Sum(x=>x.Waste),Required=g.Sum(x=>x.Theoretical+x.Waste)}).ToList();
        var materialIds=requirements.Select(x=>x.Key.ID).ToList();
        var warehouseIds=await _context.PrdWarehouses.AsNoTracking().Where(x=>x.IsDelete!=true&&x.IsActive!=false&&(x.Type==PrdWarehouseType.Main||x.Type==PrdWarehouseType.Production)).Select(x=>x.ID).ToListAsync(ct);
        var today=DateTime.Today;
        var stocks=await(from movement in _context.PrdStockMovements.AsNoTracking() join unit in _context.PrdUnits.AsNoTracking() on movement.UnitId equals unit.ID join lot0 in _context.PrdStockLots.AsNoTracking() on movement.StockLotId equals lot0.ID into lotJoin from lot in lotJoin.DefaultIfEmpty() where materialIds.Contains(movement.MaterialId)&&warehouseIds.Contains(movement.WarehouseId)&&movement.IsDelete!=true&&(movement.StockLotId==null||lot.ExpirationDate==null||lot.ExpirationDate.Value.Year<=1900||lot.ExpirationDate>=today) group movement by new{movement.MaterialId,movement.UnitId,unit.Code,unit.Name} into g select new{g.Key.MaterialId,g.Key.UnitId,UnitCode=g.Key.Code,UnitName=g.Key.Name,Quantity=g.Sum(x=>x.Direction==PrdStockDirection.In?x.Quantity:-x.Quantity)}).ToListAsync(ct);
        var reservations=await(from reservation in _context.PrdStockReservations.AsNoTracking() join lot in _context.PrdStockLots.AsNoTracking() on reservation.StockLotId equals lot.ID join material in _context.PrdMaterials.AsNoTracking() on reservation.MaterialId equals material.ID join unit in _context.PrdUnits.AsNoTracking() on material.UnitId equals unit.ID where materialIds.Contains(reservation.MaterialId)&&warehouseIds.Contains(reservation.WarehouseId)&&reservation.IsDelete!=true&&(reservation.Status==PrdReservationStatus.Active||reservation.Status==PrdReservationStatus.PartiallyUsed)&&(lot.ExpirationDate==null||lot.ExpirationDate.Value.Year<=1900||lot.ExpirationDate>=today) group reservation by new{reservation.MaterialId,material.UnitId,unit.Code,unit.Name} into g select new{g.Key.MaterialId,g.Key.UnitId,UnitCode=g.Key.Code,UnitName=g.Key.Name,Quantity=g.Sum(x=>x.ReservedQuantity-x.UsedQuantity-x.ReleasedQuantity)}).ToListAsync(ct);
        model.Requirements=requirements.Select(x=>{var physical=stocks.Where(s=>s.MaterialId==x.Key.ID).Sum(s=>ConvertProductionQuantity(s.Quantity,s.UnitId,s.UnitCode,s.UnitName,x.Key.UnitId,x.Key.UnitCode,x.Key.UnitName));var reserved=reservations.Where(s=>s.MaterialId==x.Key.ID).Sum(s=>ConvertProductionQuantity(s.Quantity,s.UnitId,s.UnitCode,s.UnitName,x.Key.UnitId,x.Key.UnitCode,x.Key.UnitName));return new ProductionRequirementLineVM{MaterialId=x.Key.ID,Code=x.Key.Code,Name=x.Key.MaterialName,Type=x.Key.Type,UnitId=x.Key.UnitId,TheoreticalQuantity=x.Theoretical,PlannedWasteQuantity=x.Waste,RequiredQuantity=x.Required,PhysicalStockQuantity=physical,ReservedQuantity=reserved,AvailableStockQuantity=Math.Max(0,physical-reserved),Unit=x.Key.UnitName};}).OrderBy(x=>x.Type).ThenBy(x=>x.Code).ToList();
        return model;
    }

    private sealed class ReservableLotBalance
    {
        public int StockLotId { get; set; }
        public int MaterialId { get; set; }
        public int WarehouseId { get; set; }
        public int UnitId { get; set; }
        public DateTime? ExpirationDate { get; set; }
        public decimal AvailableQuantity { get; set; }
    }

    private async Task<List<ReservableLotBalance>> GetReservableLotsAsync(int sourceWarehouseId,int productionWarehouseId,List<int> materialIds,CancellationToken ct)
    {
        var result=new List<ReservableLotBalance>();
        foreach(var warehouse in new[]{sourceWarehouseId,productionWarehouseId}.Distinct())
            foreach(var row in await ProductionStockLotReader.LoadAsync(_context,warehouse,ct,materialIds:materialIds))
            {
                if(row.Lot.ExpirationDate is DateTime expiry&&expiry.Year>1900&&expiry.Date<DateTime.Today)continue;
                CheckFlowLot(row);
                var available=Math.Max(0,row.PhysicalQuantity-row.ReservedQuantity);
                if(available>0)result.Add(new ReservableLotBalance{StockLotId=row.Lot.ID,MaterialId=row.Material.ID,WarehouseId=warehouse,UnitId=row.UnitId,ExpirationDate=row.Lot.ExpirationDate,AvailableQuantity=available});
            }
        return result;
    }

    private async Task<PrdStockLot> GetOrCreateProductionTargetLotAsync(PrdStockLot sourceLot,int targetWarehouseId,DateTime now,string? user,CancellationToken ct)
    {
        var targetLot=await _context.PrdStockLots.FirstOrDefaultAsync(x=>x.MaterialId==sourceLot.MaterialId&&x.WarehouseId==targetWarehouseId&&x.LotNumber==sourceLot.LotNumber&&x.IsDelete!=true,ct);
        if(targetLot!=null)
        {
            if(targetLot.ExpirationDate.HasValue&&sourceLot.ExpirationDate.HasValue&&targetLot.ExpirationDate.Value.Date!=sourceLot.ExpirationDate.Value.Date)throw new InvalidOperationException($"{sourceLot.LotNumber} lotunun üretim deposundaki SKT bilgisi kaynak depodan farklı.");
            return targetLot;
        }
        targetLot=new PrdStockLot{MaterialId=sourceLot.MaterialId,WarehouseId=targetWarehouseId,LotNumber=sourceLot.LotNumber,ProductionDate=sourceLot.ProductionDate,ExpirationDate=sourceLot.ExpirationDate,IsActive=true,IsDelete=false,CreateDate=now,CreateUserID=user};_context.PrdStockLots.Add(targetLot);await _context.SaveChangesAsync(ct);return targetLot;
    }

    private async Task<PrdStockLot> GetOrCreateProductionLotAsync(int materialId,int warehouseId,string lotNumber,DateTime? productionDate,DateTime? expirationDate,DateTime now,string? user,CancellationToken ct)
    {
        var lot=await _context.PrdStockLots.FirstOrDefaultAsync(x=>x.MaterialId==materialId&&x.WarehouseId==warehouseId&&x.LotNumber==lotNumber&&x.IsDelete!=true,ct);
        if(lot!=null)
        {
            if(lot.ProductionDate?.Date!=productionDate?.Date||lot.ExpirationDate?.Date!=expirationDate?.Date)throw new InvalidOperationException($"{lotNumber} partisinin kayıtlı üretim veya son kullanma tarihi farklı.");
            return lot;
        }
        lot=new PrdStockLot{MaterialId=materialId,WarehouseId=warehouseId,LotNumber=lotNumber,ProductionDate=productionDate,ExpirationDate=expirationDate,IsActive=true,IsDelete=false,CreateDate=now,CreateUserID=user};_context.PrdStockLots.Add(lot);await _context.SaveChangesAsync(ct);return lot;
    }

    private static PrdStockMovement CreateProductionStockMovement(PrdInventoryDocument document,PrdInventoryDocumentLine line,int warehouseId,int lotId,PrdStockDirection direction,PrdStockMovementType movementType,int productionOrderId,DateTime now,string? user)=>new(){InventoryDocumentId=document.ID,InventoryDocumentLineId=line.ID,MaterialId=line.MaterialId,WarehouseId=warehouseId,StockLotId=lotId,Direction=direction,MovementType=movementType,Quantity=line.Quantity,UnitId=line.UnitId,OriginalUnitCost=line.OriginalUnitCost,CurrencyCode=line.CurrencyCode,ExchangeRate=line.ExchangeRate,UnitCost=line.UnitCost,TotalCost=line.TotalCost,CostSource=PrdStockCostSource.Production,MovementDate=document.DocumentDate,DocumentNumber=document.DocumentNumber,DocumentType=PrdStockDocumentType.ProductionOrder,DocumentId=productionOrderId,Description=document.Notes,IsActive=true,IsDelete=false,CreateDate=now,CreateUserID=user};

    private async Task<ProductionExecutionDetailVM?> BuildProductionExecutionDetailAsync(int orderId,ProductionExecutionDetailVM? posted,CancellationToken ct)
    {
        var model=await(from order in _context.PrdProductionOrders.AsNoTracking()
                        join product in _context.PrdMaterials.AsNoTracking() on order.ProductMaterialId equals product.ID
                        join unit in _context.PrdUnits.AsNoTracking() on order.UnitId equals unit.ID
                        where order.ID==orderId&&order.IsDelete!=true
                        select new ProductionExecutionDetailVM{OrderId=order.ID,OrderNumber=order.OrderNumber,ProductCode=product.Code,ProductName=product.Name,PlannedQuantity=order.PlannedQuantity,ActualQuantity=order.ActualQuantity,UnitId=order.UnitId,Unit=unit.Name,BatchNumber=order.BatchNumber,Status=order.Status,StartDate=order.StartDate,CompletionDate=order.CompletionDate,ProductionDate=order.PlannedProductionDate,ActualQuantityInput=order.ActualQuantity>0?order.ActualQuantity.ToString("0.######",CultureInfo.InvariantCulture):order.PlannedQuantity.ToString("0.######",CultureInfo.InvariantCulture),Notes=order.Notes}).FirstOrDefaultAsync(ct);if(model==null)return null;
        var issuedMaterialCost=await _context.PrdStockMovements.AsNoTracking().Where(x=>x.DocumentType==PrdStockDocumentType.ProductionOrder&&x.DocumentId==orderId&&x.MovementType==PrdStockMovementType.ProductionIssue&&x.Direction==PrdStockDirection.Out&&x.IsDelete!=true).SumAsync(x=>(decimal?)x.TotalCost,ct)??0;model.MaterialCost=issuedMaterialCost;
        var result=await _context.PrdProductionResults.AsNoTracking().Where(x=>x.ProductionOrderId==orderId&&x.IsDelete!=true).OrderByDescending(x=>x.ID).FirstOrDefaultAsync(ct);
        if(result!=null)
        {
            var legacyReceiptCost=await _context.PrdStockMovements.AsNoTracking().Where(x=>x.DocumentType==PrdStockDocumentType.ProductionOrder&&x.DocumentId==orderId&&x.MovementType==PrdStockMovementType.ProductionReceipt&&x.Direction==PrdStockDirection.In&&x.IsDelete!=true).SumAsync(x=>(decimal?)x.TotalCost,ct)??0;
            model.ProductionDate=result.ProductionDate;model.ExpirationDate=result.ExpirationDate;model.ActualQuantityInput=result.ActualQuantity.ToString("0.######",CultureInfo.InvariantCulture);model.Notes=result.Notes;model.MaterialCost=result.MaterialCost??legacyReceiptCost;model.TransportationCost=result.TransportationCost??0;model.LaborCost=result.LaborCost??0;model.OtherCost=result.OtherCost??0;model.TotalProductionCost=result.TotalProductionCost??legacyReceiptCost;model.UnitProductionCost=result.UnitProductionCost??(result.ActualQuantity>0?model.TotalProductionCost/result.ActualQuantity:0);model.TransportationCostInput=model.TransportationCost.ToString("0.######",CultureInfo.InvariantCulture);model.LaborCostInput=model.LaborCost.ToString("0.######",CultureInfo.InvariantCulture);model.OtherCostInput=model.OtherCost.ToString("0.######",CultureInfo.InvariantCulture);model.OtherCostDescription=result.OtherCostDescription;
        }
        else{model.TotalProductionCost=model.MaterialCost;if(TryParseProductionDecimal(model.ActualQuantityInput,out var preliminaryQuantity)&&preliminaryQuantity>0)model.UnitProductionCost=model.TotalProductionCost/preliminaryQuantity;}
        model.Materials=await(from actual in _context.PrdProductionMaterialActuals.AsNoTracking()
                              join material in _context.PrdMaterials.AsNoTracking() on actual.MaterialId equals material.ID
                              join lot in _context.PrdStockLots.AsNoTracking() on actual.StockLotId equals lot.ID
                              join unit in _context.PrdUnits.AsNoTracking() on actual.UnitId equals unit.ID
                              where actual.ProductionOrderId==orderId&&actual.IsDelete!=true
                              orderby material.Code,lot.ExpirationDate,lot.LotNumber
                              select new ProductionExecutionMaterialVM{ActualId=actual.ID,MaterialRequirementId=actual.MaterialRequirementId,MaterialId=actual.MaterialId,StockLotId=actual.StockLotId,MaterialCode=material.Code,MaterialName=material.Name,LotNumber=lot.LotNumber,ExpirationDate=lot.ExpirationDate,IssuedQuantity=actual.IssuedQuantity,Unit=unit.Name,ConsumedQuantityInput=actual.ConsumedQuantity.ToString("0.######",CultureInfo.InvariantCulture),ReturnedQuantityInput=actual.ReturnedQuantity.ToString("0.######",CultureInfo.InvariantCulture),WasteQuantityInput=actual.WasteQuantity.ToString("0.######",CultureInfo.InvariantCulture),WasteReason=actual.WasteReason,Notes=actual.Notes}).ToListAsync(ct);
        if(posted!=null)
        {
            model.ProductionDate=posted.ProductionDate;model.ExpirationDate=posted.ExpirationDate;model.ActualQuantityInput=posted.ActualQuantityInput;model.TransportationCostInput=posted.TransportationCostInput;model.LaborCostInput=posted.LaborCostInput;model.OtherCostInput=posted.OtherCostInput;model.OtherCostDescription=posted.OtherCostDescription;model.Notes=posted.Notes;if(TryParseProductionDecimal(posted.TransportationCostInput,out var transportation)&&transportation>=0)model.TransportationCost=transportation;if(TryParseProductionDecimal(posted.LaborCostInput,out var labor)&&labor>=0)model.LaborCost=labor;if(TryParseProductionDecimal(posted.OtherCostInput,out var other)&&other>=0)model.OtherCost=other;model.TotalProductionCost=model.MaterialCost+model.TransportationCost+model.LaborCost+model.OtherCost;if(TryParseProductionDecimal(posted.ActualQuantityInput,out var actualQuantity)&&actualQuantity>0)model.UnitProductionCost=model.TotalProductionCost/actualQuantity;var postedRows=posted.Materials.GroupBy(x=>x.ActualId).ToDictionary(x=>x.Key,x=>x.First());foreach(var row in model.Materials){if(!postedRows.TryGetValue(row.ActualId,out var input))continue;row.ConsumedQuantityInput=input.ConsumedQuantityInput;row.ReturnedQuantityInput=input.ReturnedQuantityInput;row.WasteQuantityInput=input.WasteQuantityInput;row.WasteReason=input.WasteReason;row.Notes=input.Notes;}
        }
        return model;
    }

    private static PrdStockMovement CreateWarehouseTaskMovement(PrdInventoryDocument document,PrdInventoryDocumentLine line,int warehouseId,int lotId,PrdStockDirection direction,DateTime now,string? user)=>new(){InventoryDocumentId=document.ID,InventoryDocumentLineId=line.ID,MaterialId=line.MaterialId,WarehouseId=warehouseId,StockLotId=lotId,Direction=direction,MovementType=PrdStockMovementType.Transfer,Quantity=line.Quantity,UnitId=line.UnitId,OriginalUnitCost=line.OriginalUnitCost,CurrencyCode=line.CurrencyCode,ExchangeRate=line.ExchangeRate,UnitCost=line.UnitCost,TotalCost=line.TotalCost,CostSource=PrdStockCostSource.Transfer,MovementDate=now,DocumentNumber=document.DocumentNumber,DocumentType=PrdStockDocumentType.InventoryDocument,DocumentId=document.ID,TransferNumber=document.DocumentNumber,Description=document.Notes,IsActive=true,IsDelete=false,CreateDate=now,CreateUserID=user};

    private static ProductionRequirementLineVM CopyRequirementForLiveStock(ProductionRequirementLineVM source)=>new(){MaterialId=source.MaterialId,Code=source.Code,Name=source.Name,Type=source.Type,UnitId=source.UnitId,TheoreticalQuantity=source.TheoreticalQuantity,PlannedWasteQuantity=source.PlannedWasteQuantity,RequiredQuantity=source.RequiredQuantity,Unit=source.Unit};

    private async Task ApplyCurrentStockAsync(List<ProductionRequirementLineVM> requirements,IEnumerable<int> selectedWarehouseIds,CancellationToken ct,bool displayWarnings=false)
    {
        if(requirements.Count==0)return;
        var warehouseIds=selectedWarehouseIds.Where(x=>x>0).Distinct().ToList();var materialIds=requirements.Select(x=>x.MaterialId).Distinct().ToList();var unitIds=requirements.Select(x=>x.UnitId).Distinct().ToList();
        if(warehouseIds.Count==0){foreach(var item in requirements){item.PhysicalStockQuantity=0;item.ReservedQuantity=0;item.AvailableStockQuantity=0;}return;}
        var converter=await ProductionStockUnitConverter.LoadAsync(_context,materialIds,ct);
        var balances=new List<ProductionStockLotBalance>();
        var warnings=new Dictionary<int,List<string>>();
        foreach(var warehouseId in warehouseIds)
            foreach(var balance in await ProductionStockLotReader.LoadAsync(_context,warehouseId,ct,materialIds:materialIds))
            {
                if(balance.Lot.ExpirationDate is DateTime expiry&&expiry.Year>1900&&expiry.Date<DateTime.Today)continue;
                try{CheckFlowLot(balance);balances.Add(balance);}
                catch(InvalidOperationException ex) when(displayWarnings)
                {
                    if(!warnings.TryGetValue(balance.Material.ID,out var messages))warnings[balance.Material.ID]=messages=[];
                    messages.Add(ex.Message);
                }
            }
        foreach(var item in requirements)
        {
            item.StockWarning=null;
            item.PhysicalStockQuantity=0;item.ReservedQuantity=0;item.AvailableStockQuantity=0;
            if(warnings.TryGetValue(item.MaterialId,out var messages))
            {
                // Never show a partial material balance as if all its lots had been validated.
                item.StockWarning=string.Join(" ",messages.Distinct());continue;
            }
            try
            {
                item.PhysicalStockQuantity=converter.ConvertQuantity(item.MaterialId,converter.BaseUnitId(item.MaterialId),item.UnitId,balances.Where(x=>x.Material.ID==item.MaterialId).Sum(x=>x.PhysicalQuantity));
                item.ReservedQuantity=converter.ConvertQuantity(item.MaterialId,converter.BaseUnitId(item.MaterialId),item.UnitId,balances.Where(x=>x.Material.ID==item.MaterialId).Sum(x=>x.ReservedQuantity));
                item.AvailableStockQuantity=Math.Max(0,item.PhysicalStockQuantity-item.ReservedQuantity);
            }
            catch(Exception ex) when(displayWarnings&&(ex is InvalidOperationException||ex is OverflowException))
            {
                item.PhysicalStockQuantity=0;item.ReservedQuantity=0;item.AvailableStockQuantity=0;
                item.StockWarning=ex is OverflowException?"Dönüştürülmüş stok miktarı desteklenen aralığı aşıyor.":ex.Message;
            }
        }
    }

    private async Task<List<ProductionOrderRequirementVM>> BuildOrderRequirementsAsync(int orderId,int sourceWarehouseId,int productionWarehouseId,CancellationToken ct)
    {
        var rows=await(from requirement in _context.PrdMaterialRequirements.AsNoTracking() join material in _context.PrdMaterials.AsNoTracking() on requirement.MaterialId equals material.ID join unit in _context.PrdUnits.AsNoTracking() on requirement.UnitId equals unit.ID where requirement.ProductionOrderId==orderId&&requirement.IsDelete!=true orderby material.Type,material.Code select new ProductionOrderRequirementVM{MaterialId=material.ID,UnitId=unit.ID,MaterialCode=material.Code,MaterialName=material.Name,MaterialType=material.Type,RequiredQuantity=requirement.TheoreticalQuantity,ReservedQuantity=requirement.ReservedQuantity,IssuedQuantity=requirement.IssuedQuantity,ConsumedQuantity=requirement.ConsumedQuantity,ReturnedQuantity=requirement.ReturnedQuantity,WasteQuantity=requirement.WasteQuantity,Unit=unit.Name}).ToListAsync(ct);
        var model=rows.GroupBy(x=>new{x.MaterialId,x.UnitId,x.MaterialCode,x.MaterialName,x.MaterialType,x.Unit}).Select(g=>new ProductionOrderRequirementVM{MaterialId=g.Key.MaterialId,UnitId=g.Key.UnitId,MaterialCode=g.Key.MaterialCode,MaterialName=g.Key.MaterialName,MaterialType=g.Key.MaterialType,Unit=g.Key.Unit,RequiredQuantity=g.Sum(x=>x.RequiredQuantity),ReservedQuantity=g.Sum(x=>x.ReservedQuantity),IssuedQuantity=g.Sum(x=>x.IssuedQuantity),ConsumedQuantity=g.Sum(x=>x.ConsumedQuantity),ReturnedQuantity=g.Sum(x=>x.ReturnedQuantity),WasteQuantity=g.Sum(x=>x.WasteQuantity)}).OrderBy(x=>x.MaterialType).ThenBy(x=>x.MaterialCode).ToList();
        var current=model.Select(x=>new ProductionRequirementLineVM{MaterialId=x.MaterialId,Code=x.MaterialCode,Name=x.MaterialName,Type=x.MaterialType,UnitId=x.UnitId,RequiredQuantity=x.RequiredQuantity,Unit=x.Unit}).ToList();await ApplyCurrentStockAsync(current,new[]{sourceWarehouseId,productionWarehouseId},ct);
        foreach(var item in model)
        {
            var stock=current.First(x=>x.MaterialId==item.MaterialId&&x.UnitId==item.UnitId);item.PhysicalStockQuantity=stock.PhysicalStockQuantity;item.ActiveReservationQuantity=stock.ReservedQuantity;item.FreeStockQuantity=stock.AvailableStockQuantity;item.AvailableForOrderQuantity=Math.Max(0,item.ReservedQuantity)+item.FreeStockQuantity;item.ShortageQuantity=Math.Max(0,item.RequiredQuantity-item.AvailableForOrderQuantity);
        }
        return model;
    }

    private async Task<ProductionOrderCreateVM?> BuildOrderCreateModel(int planHeaderId,List<ProductionOrderCreateLineVM>? postedLines,int? sourceWarehouseId,int? productionWarehouseId,CancellationToken ct)
    {
        var model=await _context.PrdProductionPlanHeaders.AsNoTracking().Where(x=>x.ID==planHeaderId&&x.Status==PrdProductionPlanHeaderStatus.Locked&&x.IsDelete!=true).Select(x=>new ProductionOrderCreateVM{PlanHeaderId=x.ID,PlanNumber=x.PlanNumber,PlannedProductionDate=x.TargetProductionDate}).FirstOrDefaultAsync(ct);
        if(model==null)return null;
        model.SourceWarehouses=await _context.PrdWarehouses.AsNoTracking().Where(x=>x.Type==PrdWarehouseType.Main&&x.IsActive!=false&&x.IsDelete!=true).OrderBy(x=>x.Code).Select(x=>new SelectListItem(x.Code+" - "+x.Name,x.ID.ToString())).ToListAsync(ct);
        model.ProductionWarehouses=await _context.PrdWarehouses.AsNoTracking().Where(x=>x.Type==PrdWarehouseType.Production&&x.IsActive!=false&&x.IsDelete!=true).OrderBy(x=>x.Code).Select(x=>new SelectListItem(x.Code+" - "+x.Name,x.ID.ToString())).ToListAsync(ct);
        model.SourceWarehouseId=sourceWarehouseId??(int.TryParse(model.SourceWarehouses.FirstOrDefault()?.Value,out var firstSource)?firstSource:0);model.ProductionWarehouseId=productionWarehouseId??(int.TryParse(model.ProductionWarehouses.FirstOrDefault()?.Value,out var firstProduction)?firstProduction:0);
        model.Lines=await(from plan in _context.PrdProductionPlans.AsNoTracking() join product in _context.PrdMaterials.AsNoTracking() on plan.ProductMaterialId equals product.ID join unit in _context.PrdUnits.AsNoTracking() on plan.UnitId equals unit.ID join version in _context.PrdRecipeVersions.AsNoTracking() on plan.RecipeVersionId equals version.ID where plan.ProductionPlanHeaderId==planHeaderId&&!plan.IsConvertedToOrder&&plan.IsDelete!=true orderby plan.ID select new ProductionOrderCreateLineVM{ProductionPlanId=plan.ID,ProductCode=product.Code,ProductName=product.Name,PlannedQuantity=plan.PlannedQuantity,Unit=unit.Name,RecipeVersionNumber=version.VersionNumber}).ToListAsync(ct);
        if(model.Lines.Count==0)return null;
        model.CurrentRequirements=await(from requirement in _context.PrdProductionPlanRequirements.AsNoTracking() join material in _context.PrdMaterials.AsNoTracking() on requirement.MaterialId equals material.ID join unit in _context.PrdUnits.AsNoTracking() on requirement.UnitId equals unit.ID where requirement.ProductionPlanHeaderId==planHeaderId&&requirement.IsDelete!=true orderby material.Type,material.Code select new ProductionRequirementLineVM{MaterialId=material.ID,Code=material.Code,Name=material.Name,Type=material.Type,UnitId=unit.ID,Unit=unit.Name,TheoreticalQuantity=requirement.TheoreticalQuantity,PlannedWasteQuantity=requirement.PlannedWasteQuantity,RequiredQuantity=requirement.TotalRequiredQuantity}).ToListAsync(ct);
        await ApplyCurrentStockAsync(model.CurrentRequirements,new[]{model.SourceWarehouseId,model.ProductionWarehouseId},ct);model.TotalShortageQuantity=model.CurrentRequirements.Sum(x=>x.ShortageQuantity);model.StockCalculationDate=DateTime.Now;
        if(postedLines!=null)foreach(var line in model.Lines){var posted=postedLines.FirstOrDefault(x=>x.ProductionPlanId==line.ProductionPlanId);if(posted!=null){line.BatchNumber=posted.BatchNumber;line.Notes=posted.Notes;}}
        return model;
    }

    private async Task<string?> ValidatePlanningOrderSourcesAsync(List<ProductionPlanningSessionItem> list,CancellationToken ct)
    {
        var sources=list.SelectMany(x=>x.OrderSources.Select(s=>new{x.RecipeVersionId,s.CustomerOrderLineId,s.Quantity})).Where(x=>x.Quantity>0).ToList();if(sources.Count==0)return null;
        if(sources.Any(x=>x.Quantity<=0))return "Sipariş kaynak miktarı geçersiz.";
        var lineIds=sources.Select(x=>x.CustomerOrderLineId).Distinct().ToList();var recipeIds=sources.Select(x=>x.RecipeVersionId).Distinct().ToList();
        var productByRecipe=await(from version in _context.PrdRecipeVersions.AsNoTracking() join recipe in _context.PrdRecipes.AsNoTracking() on version.RecipeId equals recipe.ID where recipeIds.Contains(version.ID) select new{version.ID,recipe.ProductMaterialId}).ToDictionaryAsync(x=>x.ID,x=>x.ProductMaterialId,ct);
        var orderLines=await(from line in _context.PrdCustomerOrderLines.AsNoTracking() join order in _context.PrdCustomerOrders.AsNoTracking() on line.CustomerOrderId equals order.ID where lineIds.Contains(line.ID)&&line.IsDelete!=true&&order.IsDelete!=true&&order.Status!=PrdCustomerOrderStatus.Cancelled&&order.Status!=PrdCustomerOrderStatus.Draft select new{Line=line,order.OrderNumber}).ToDictionaryAsync(x=>x.Line.ID,ct);
        if(orderLines.Count!=lineIds.Count)return "Planlama kaynağındaki sipariş satırlarından biri artık kullanılabilir değil.";
        int? editingHeaderId=int.TryParse(HttpContext.Session.GetString(EditingPlanHeaderSessionKey),out var parsedHeaderId)?parsedHeaderId:null;var allocationQuery=from allocation in _context.PrdProductionPlanOrderAllocations.AsNoTracking() join plan in _context.PrdProductionPlans.AsNoTracking() on allocation.ProductionPlanId equals plan.ID where lineIds.Contains(allocation.CustomerOrderLineId)&&allocation.IsDelete!=true&&plan.IsDelete!=true&&(!editingHeaderId.HasValue||plan.ProductionPlanHeaderId!=editingHeaderId.Value) select allocation;
        var allocated=await allocationQuery.GroupBy(x=>x.CustomerOrderLineId).Select(x=>new{Id=x.Key,Quantity=x.Sum(a=>a.PlannedQuantity)}).ToDictionaryAsync(x=>x.Id,x=>x.Quantity,ct);
        foreach(var sourceGroup in sources.GroupBy(x=>x.CustomerOrderLineId))
        {
            var row=orderLines[sourceGroup.Key];if(sourceGroup.Any(x=>!productByRecipe.TryGetValue(x.RecipeVersionId,out var productId)||productId!=row.Line.ProductMaterialId))return $"{row.OrderNumber} siparişindeki ürün ile seçilen reçete eşleşmiyor.";
            var remaining=row.Line.OrderedQuantity-row.Line.CancelledQuantity-allocated.GetValueOrDefault(row.Line.ID);if(sourceGroup.Sum(x=>x.Quantity)>remaining)return $"{row.OrderNumber} siparişinde planlanmak istenen miktar kalan {Math.Max(0,remaining):0.######} miktarını aşıyor. Planlama havuzunu yenileyiniz.";
        }
        return null;
    }

    private async Task RefreshCustomerOrderStatusesAsync(IEnumerable<int> ids,DateTime now,string? actor,CancellationToken ct)
    {
        var orderIds=ids.Distinct().ToList();if(orderIds.Count==0)return;var orders=await _context.PrdCustomerOrders.Where(x=>orderIds.Contains(x.ID)&&x.IsDelete!=true&&x.Status!=PrdCustomerOrderStatus.Cancelled).ToListAsync(ct);
        foreach(var order in orders)
        {
            var lineIds=await _context.PrdCustomerOrderLines.Where(x=>x.CustomerOrderId==order.ID&&x.IsDelete!=true).Select(x=>x.ID).ToListAsync(ct);var total=await _context.PrdCustomerOrderLines.Where(x=>lineIds.Contains(x.ID)).SumAsync(x=>(decimal?)(x.OrderedQuantity-x.CancelledQuantity),ct)??0;var planned=await _context.PrdProductionPlanOrderAllocations.Where(x=>lineIds.Contains(x.CustomerOrderLineId)&&x.IsDelete!=true).SumAsync(x=>(decimal?)x.PlannedQuantity,ct)??0;
            order.Status=planned<=0?PrdCustomerOrderStatus.ReadyForPlanning:planned<total?PrdCustomerOrderStatus.PartiallyPlanned:PrdCustomerOrderStatus.Planned;order.UpdateDate=now;order.UpdateUserID=actor;
        }
    }
}
