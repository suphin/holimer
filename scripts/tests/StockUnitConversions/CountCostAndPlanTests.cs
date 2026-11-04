using System.Security.Claims;
using System.Text.Json;
using Ekomers.Data.Services;
using Ekomers.Models.Entity.Production;
using Ekomers.Models.Enums;
using Ekomers.Models.ViewModels.Production;
using Ekomers.Web.Controllers;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.EntityFrameworkCore;

static class CountCostAndPlanTests
{
    static void Check(bool ok,string label){if(!ok)throw new Exception("FAIL "+label);Console.WriteLine("PASS "+label);}
    static T Attach<T>(T controller) where T:Controller
    {
        var http=new DefaultHttpContext{User=new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier,"cost-fixture"),new Claim(ClaimTypes.Name,"Cost fixture"),new Claim(ClaimTypes.Role,"Admin")],"Fixture"))};
        controller.ControllerContext=new(){HttpContext=http};controller.TempData=new TempDataDictionary(http,new MemoryTempData());return controller;
    }
    public static async Task Run(StockContext db,int kg,int each,IServiceProvider services,Func<HttpContext,string,string,object,Task<string>> render)
    {
        var warehouse=new PrdWarehouse{Code="COST-TEST",Name="Cost fixture",Type=PrdWarehouseType.Main,IsActive=true};db.Add(warehouse);await db.SaveChangesAsync();
        async Task<PrdMaterial> Material(string code){var material=new PrdMaterial{Code=code,Name=code,UnitId=kg,Type=PrdMaterialType.RawMaterial,IsActive=true};db.Add(material);await db.SaveChangesAsync();return material;}
        async Task<PrdStockLot> Lot(PrdMaterial material,string number,decimal quantity,decimal value,int expiryYears=1)
        {
            var lot=new PrdStockLot{MaterialId=material.ID,WarehouseId=warehouse.ID,LotNumber=number,ExpirationDate=DateTime.Today.AddYears(expiryYears),IsActive=true};db.Add(lot);await db.SaveChangesAsync();
            db.Add(new PrdStockMovement{MaterialId=material.ID,WarehouseId=warehouse.ID,StockLotId=lot.ID,UnitId=kg,Quantity=quantity,Direction=PrdStockDirection.In,UnitCost=quantity==0?0:value/quantity,TotalCost=value,MovementDate=DateTime.Today});await db.SaveChangesAsync();return lot;
        }
        async Task<ProductionStockCountController> Count(PrdMaterial material,string quantity)
        {
            db.ChangeTracker.Clear();var controller=Attach(new ProductionStockCountController(db));var draft=(WarehouseCountVM)((ViewResult)await controller.Index(warehouse.ID,null,null,default)).Model!;
            await controller.AddItem(draft.DraftId,draft.Revision,Guid.NewGuid(),warehouse.ID,material.ID,quantity,null,null,null,default);db.ChangeTracker.Clear();
            controller=Attach(new ProductionStockCountController(db));draft=(WarehouseCountVM)((ViewResult)await controller.Index(warehouse.ID,null,null,default)).Model!;
            await controller.Save(draft,default);db.ChangeTracker.Clear();return controller;
        }
        var mixed=await Material("COST-MIXED");var zero=await Lot(mixed,"ZERO-COST",7,0);var priced=await Lot(mixed,"PRICED",.4m,2299.2m,2);
        var originalIds=await db.PrdStockMovements.AsNoTracking().Where(x=>x.MaterialId==mixed.ID).Select(x=>x.ID).ToListAsync();var original=JsonSerializer.Serialize(await db.PrdStockMovements.AsNoTracking().Where(x=>originalIds.Contains(x.ID)).OrderBy(x=>x.ID).ToListAsync());
        var count=await Count(mixed,"0");Check(!count.TempData.ContainsKey("error"),"Mixed zero-cost/priced lot count posts successfully");
        var exits=await db.PrdStockMovements.AsNoTracking().Where(x=>x.MaterialId==mixed.ID&&x.Direction==PrdStockDirection.Out).ToListAsync();
        Check(exits.Count==2&&exits.Single(x=>x.StockLotId==zero.ID).TotalCost==0&&exits.Single(x=>x.StockLotId==zero.ID).UnitCost==0&&exits.Single(x=>x.StockLotId==priced.ID).TotalCost==2299.2m,"Zero-cost lot does not borrow another lot's material-average cost");
        var balances=await ProductionStockLotReader.LoadAsync(db,warehouse.ID,default,materialIds:[mixed.ID],includeEmpty:true);
        Check(balances.All(x=>x.PhysicalQuantity==0&&x.StockValue==0&&x.BlockReason==null),"Counting mixed lots to zero leaves neither negative value nor cost residue");
        Check(JsonSerializer.Serialize(await db.PrdStockMovements.AsNoTracking().Where(x=>originalIds.Contains(x.ID)).OrderBy(x=>x.ID).ToListAsync())==original,"Count correction leaves historical incoming movement fields unchanged");

        var fractional=await Material("COST-FRACTIONAL");await Lot(fractional,"FRACTIONAL",3,1);
        await Count(fractional,"2");await Count(fractional,"0");
        exits=await db.PrdStockMovements.AsNoTracking().Where(x=>x.MaterialId==fractional.ID&&x.Direction==PrdStockDirection.Out).OrderBy(x=>x.ID).ToListAsync();
        Check(exits.Count==2&&exits[0].Quantity==1&&exits[0].TotalCost==.333333m&&exits[1].Quantity==2&&exits[1].TotalCost==.666667m&&exits.Sum(x=>x.TotalCost)==1,"Partial shortage is proportional; final lot depletion consumes the exact remaining cost");
        Check((await ProductionStockLotReader.LoadAsync(db,warehouse.ID,default,materialIds:[fractional.ID],includeEmpty:true)).Single().StockValue==0,"Repeated fractional counts do not leave a rounding residual");

        var bad=await Material("PLAN-NEGATIVE-COST");var old=await Lot(bad,"444444444",7,0);await Lot(bad,"HEALTHY-SAME-MATERIAL",2,20);
        db.Add(new PrdStockMovement{MaterialId=bad.ID,WarehouseId=warehouse.ID,StockLotId=old.ID,UnitId=kg,Quantity=7,Direction=PrdStockDirection.Out,UnitCost=310.702703m,TotalCost=2174.92m,MovementDate=DateTime.Today});await db.SaveChangesAsync();
        var badHistory=JsonSerializer.Serialize(await db.PrdStockMovements.AsNoTracking().Where(x=>x.MaterialId==bad.ID).OrderBy(x=>x.ID).ToListAsync());
        var documentsBefore=await db.PrdInventoryDocuments.CountAsync();count=await Count(bad,"1");
        Check(count.TempData.ContainsKey("error")&&await db.PrdInventoryDocuments.CountAsync()==documentsBefore,"Existing negative-value lots block a new count without leaving partial documents");
        var good=await Material("PLAN-HEALTHY");await Lot(good,"GOOD",5,50);
        var unmapped=await Material("PLAN-UNMAPPED");await Lot(unmapped,"UNIT-LOT",2,20);
        var product=await Material("PLAN-FINISHED");var version=new PrdRecipeVersion{RecipeId=1,VersionNumber=1,BaseQuantity=1,UnitId=each};db.Add(version);await db.SaveChangesAsync();
        var header=new PrdProductionPlanHeader{PlanNumber="WARNING-PLAN",PlanDate=DateTime.Today,TargetProductionDate=DateTime.Today,Status=PrdProductionPlanHeaderStatus.Locked};db.Add(header);await db.SaveChangesAsync();
        var plan=new PrdProductionPlan{ProductionPlanHeaderId=header.ID,PlanNumber="WARNING-LINE",ProductMaterialId=product.ID,RecipeVersionId=version.ID,PlannedQuantity=10,UnitId=each};db.Add(plan);
        foreach(var material in new[]{bad,good,unmapped})db.Add(new PrdProductionPlanRequirement{ProductionPlanHeaderId=header.ID,MaterialId=material.ID,UnitId=material.ID==unmapped.ID?each:kg,TheoreticalQuantity=1,TotalRequiredQuantity=1,PhysicalStockQuantity=17,ReservedQuantity=1,AvailableStockQuantity=16,CalculationDate=DateTime.Today});await db.SaveChangesAsync();db.ChangeTracker.Clear();
        var snapshot=JsonSerializer.Serialize(await db.PrdProductionPlanRequirements.AsNoTracking().Where(x=>x.ProductionPlanHeaderId==header.ID).OrderBy(x=>x.ID).ToListAsync());var movementCount=await db.PrdStockMovements.CountAsync();
        var controller=Attach(new UretimYonetimiController(db,null!));var result=await controller.PlanDetay(header.ID,default);var model=(ProductionPlanDetailVM)((ViewResult)result).Model!;
        Check(model.Lines.Count==1&&model.HasCurrentStockWarnings&&model.CurrentRequirements.Single(x=>x.MaterialId==bad.ID).StockWarning!.Contains("444444444"),"Plan detail remains readable and identifies the historical negative-cost lot");
        Check(model.CurrentRequirements.Single(x=>x.MaterialId==bad.ID).AvailableStockQuantity==0&&model.CurrentRequirements.Single(x=>x.MaterialId==good.ID) is {StockWarning:null,AvailableStockQuantity:5},"An invalid lot cannot produce a partial usable material balance; healthy materials still calculate");
        Check(model.CurrentRequirements.Single(x=>x.MaterialId==unmapped.ID).StockWarning!=null,"Plan detail also warns on an undefined unit conversion instead of crashing");
        using(var scope=services.CreateScope())
        {
            var http=new DefaultHttpContext{RequestServices=scope.ServiceProvider,User=controller.User};http.Request.Scheme="http";http.Request.Host=new HostString("localhost");
            var html=await render(http,"UretimYonetimi","PlanDetay",model);
            Check(html.Contains("Hesaplanamadı")&&html.Contains("444444444")&&html.Contains("Stokları İncele")&&html.Contains("disabled")&&!html.Contains("/EmirOlustur"),"Plan Razor displays warnings, inspect links and unknown stock fields while disabling order creation");
        }
        Check(await db.PrdStockMovements.CountAsync()==movementCount&&JsonSerializer.Serialize(await db.PrdStockMovements.AsNoTracking().Where(x=>x.MaterialId==bad.ID).OrderBy(x=>x.ID).ToListAsync())==badHistory&&JsonSerializer.Serialize(await db.PrdProductionPlanRequirements.AsNoTracking().Where(x=>x.ProductionPlanHeaderId==header.ID).OrderBy(x=>x.ID).ToListAsync())==snapshot,"Warning-only plan view does not repair old movements or alter the locked MRP snapshot");
        var order=new PrdProductionOrder{OrderNumber="BLOCKED-COST",ProductionPlanId=plan.ID,RecipeVersionId=version.ID,ProductMaterialId=product.ID,UnitId=each,SourceWarehouseId=warehouse.ID,ProductionWarehouseId=warehouse.ID,Status=PrdProductionOrderStatus.Draft};db.Add(order);await db.SaveChangesAsync();
        db.Add(new PrdMaterialRequirement{ProductionOrderId=order.ID,RecipeItemId=1,MaterialId=bad.ID,UnitId=kg,TheoreticalQuantity=1});await db.SaveChangesAsync();db.ChangeTracker.Clear();
        var orderDetail=(ProductionOrderDetailVM)((ViewResult)await Attach(new UretimYonetimiController(db,null!)).EmirDetay(order.ID,default)).Model!;
        Check(orderDetail.StockError?.Contains("Lot maliyet bakiyesi negatif")==true,"Operational stock checks remain strict outside the read-only plan warning view");
        var update=Attach(new UretimYonetimiController(db,null!));await update.EmirStokDurumunuGuncelle(order.ID,default);
        Check(update.TempData.ContainsKey("error")&&await db.PrdProductionOrders.AsNoTracking().AnyAsync(x=>x.ID==order.ID&&x.Status==PrdProductionOrderStatus.Draft),"Direct stock-state update cannot bypass the invalid lot safeguard");
    }
}
