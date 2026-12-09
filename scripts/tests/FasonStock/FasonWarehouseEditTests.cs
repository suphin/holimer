using System.Reflection;
using System.Security.Claims;
using System.Text.Json;
using Ekomers.Data;
using Ekomers.Models.Entity.Production;
using Ekomers.Models.Enums;
using Ekomers.Models.ViewModels.Production;
using Ekomers.Web.Controllers;
using Ekomers.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

static class FasonWarehouseEditTests
{
    private static void Check(bool value, string message) { if (!value) throw new Exception("FAIL " + message); Console.WriteLine("PASS " + message); }
    public static async Task Run(bool preview)
    {
        var name = "CodexFasonWarehouseEdit_" + Guid.NewGuid().ToString("N");
        var cs = new SqlConnectionStringBuilder { DataSource = "(localdb)\\MSSQLLocalDB", InitialCatalog = name, IntegratedSecurity = true, TrustServerCertificate = true };
        await using var db = new FasonContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlServer(cs.ConnectionString).Options);
        try
        {
            await db.Database.EnsureCreatedAsync();
            var a = new FsnWarehouse { Code = "FAS-TEST-A", Name = "Yanlış Firma Fason Deposu", CustomerCode = "MUSTERI-A", CustomerName = "Yanlış Firma", Notes = "Eski not", IsActive = true, IsDelete = false, CreateDate = DateTime.Today, CreateUserID = "seed" };
            var b = new FsnWarehouse { Code = "FAS-TEST-B", Name = "B Fason Deposu", CustomerCode = "MUSTERI-B", CustomerName = "Diğer Firma", IsActive = true, IsDelete = false };
            var deleted = new FsnWarehouse { Code = "FAS-TEST-OLD", Name = "Arşiv", CustomerCode = "ARSIV", CustomerName = "Arşiv", IsDelete = true };
            var unit = new PrdUnit { Code = "KG", Name = "Kilogram", IsActive = true };
            db.AddRange(a, b, deleted, unit); await db.SaveChangesAsync();
            var material = new PrdMaterial { Code = "FSN.TEST.001", Name = "Test Hammaddesi", Type = PrdMaterialType.RawMaterial, UnitId = unit.ID, IsActive = true };
            var factory = new PrdWarehouse { Code = "FAB-TEST", Name = "Fabrika Deposu", Type = PrdWarehouseType.Main, IsActive = true };
            db.AddRange(material, factory); await db.SaveChangesAsync();
            var receipt = new FsnReceipt { Number = "FHG-TEST-1", RequestId = Guid.NewGuid(), WarehouseId = a.ID, ReceiptDate = DateTime.Today, DispatchNumber = "IRS-TEST", Status = FsnReceiptStatus.Posted, IsActive = true };
            db.Add(receipt); await db.SaveChangesAsync();
            var line = new FsnReceiptLine { ReceiptId = receipt.ID, Sequence = 1, MaterialId = material.ID, LotNumber = "LOT-TEST", OriginalUnitId = unit.ID, UnitId = unit.ID, OriginalQuantity = 12.5m, Quantity = 12.5m, IsActive = true };
            db.Add(line); await db.SaveChangesAsync();
            db.Add(new FsnStockMovement { ReceiptLineId = line.ID, Quantity = 12.5m, MovementDate = DateTime.Today, IsActive = true });
            db.Add(new PrdStockMovement { WarehouseId = factory.ID, MaterialId = material.ID, UnitId = unit.ID, Quantity = 50, Direction = PrdStockDirection.In, MovementDate = DateTime.Today, IsActive = true });
            await db.SaveChangesAsync(); db.ChangeTracker.Clear();
            var stock = new FasonStockService(db);
            FasonHammaddeController Controller()
            {
                var http = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "fixture-editor"), new Claim(ClaimTypes.Role, "Admin")], "Test")) };
                return new(db, stock) { ControllerContext = new() { HttpContext = http }, TempData = new TempDataDictionary(http, new MemoryTempData()) };
            }
            async Task<string> InventorySnapshot() => JsonSerializer.Serialize(new
            {
                Receipts = await db.FsnReceipts.AsNoTracking().OrderBy(x => x.ID).ToListAsync(),
                Lines = await db.FsnReceiptLines.AsNoTracking().OrderBy(x => x.ID).ToListAsync(),
                Movements = await db.FsnStockMovements.AsNoTracking().OrderBy(x => x.ID).ToListAsync(),
                Factory = await db.PrdStockMovements.AsNoTracking().OrderBy(x => x.ID).ToListAsync(),
                Reservations = await db.PrdStockReservations.AsNoTracking().OrderBy(x => x.ID).ToListAsync()
            });
            var originalInventory = await InventorySnapshot();
            var get = (ViewResult)await Controller().DepoDuzenle(a.ID, default);
            var model = (FasonWarehouseEditVM)get.Model!;
            Check(model.CustomerName == "Yanlış Firma" && model.WarehouseCode == a.Code, "Edit form loads the selected company and warehouse");
            model.CustomerCode = "  musteri-duzeltildi  "; model.CustomerName = "  Doğru Firma  "; model.WarehouseCode = "FORGED-CODE"; model.Notes = "Düzeltilmiş not";
            var saved = await Controller().DepoDuzenle(model, default);
            Check(saved is RedirectToActionResult { ActionName: "Depolar" }, "Successful correction returns to the company/depot list");
            db.ChangeTracker.Clear(); var updated = await db.FsnWarehouses.SingleAsync(x => x.ID == a.ID);
            Check(updated.Code == "FAS-TEST-A" && updated.CustomerCode == "MUSTERI-DUZELTILDI" && updated.CustomerName == "Doğru Firma" && updated.Name == "Doğru Firma Fason Deposu", "Corrects company fields, follows the automatic depot name and ignores forged depot codes");
            Check(updated.CreateUserID == "seed" && updated.UpdateUserID == "fixture-editor" && updated.UpdateDate.HasValue && updated.IsActive == true, "Preserves creation/activation metadata and records the editor");
            Check((await stock.Stock(a.ID).SingleAsync()).Balance == 12.5m && (await stock.History(a.ID).SingleAsync()).Customer.Contains("Doğru Firma"), "Existing stock and history display the corrected company without moving stock");
            Check(originalInventory == await InventorySnapshot(), "Receipts, lines, quantities, units, lots, factory movements and reservations remain byte-for-byte identical");
            var audit = await db.UserActivityLog.SingleAsync(x => x.ActionName == "DepoDuzenle");
            Check(audit.UserName == "fixture-editor" && audit.Parameters.Contains("Before") && audit.Parameters.Contains("After"), "Correction writes an audit record with before/after metadata");
            var conflict = Controller();
            await conflict.DepoDuzenle(new FasonWarehouseEditVM { Id = a.ID, CustomerCode = " musteri-b ", CustomerName = "Should not save", WarehouseName = "Should not save" }, default);
            Check(!conflict.ModelState.IsValid && (await db.FsnWarehouses.AsNoTracking().SingleAsync(x => x.ID == a.ID)).CustomerName == "Doğru Firma", "Duplicate normalized company codes are rejected without updating the record");
            var blank = Controller();
            await blank.DepoDuzenle(new FasonWarehouseEditVM { Id = a.ID, CustomerCode = " ", CustomerName = " ", WarehouseName = " " }, default);
            Check(!blank.ModelState.IsValid && await db.UserActivityLog.CountAsync() == 1, "Blank required fields do not save or produce a success audit");
            Check(await Controller().DepoDuzenle(deleted.ID, default) is NotFoundResult && await Controller().DepoDuzenle(new FasonWarehouseEditVM { Id = deleted.ID }, default) is NotFoundResult, "Archived warehouse cannot be edited through GET or POST");
            var custom = new FasonWarehouseEditVM { Id = a.ID, CustomerCode = updated.CustomerCode, CustomerName = updated.CustomerName, WarehouseName = "Özel Firma Hammadde Deposu" };
            await Controller().DepoDuzenle(custom, default);
            custom.CustomerName = "Doğru Firma Güncel"; await Controller().DepoDuzenle(custom, default); db.ChangeTracker.Clear();
            Check((await db.FsnWarehouses.FindAsync(a.ID))!.Name == "Özel Firma Hammadde Deposu", "A custom warehouse name is preserved across company-title corrections");
            foreach (var method in typeof(FasonHammaddeController).GetMethods().Where(x => x.Name == "DepoDuzenle"))
                Check(method.GetCustomAttributes<AuthorizeAttribute>().Any(x => x.Policy == "FasonHammaddeYonet") && (method.GetCustomAttribute<HttpPostAttribute>() == null || method.GetCustomAttribute<ValidateAntiForgeryTokenAttribute>() != null), "Edit routes require the existing management permission; POST also checks CSRF");
            await FasonPreview.Run(db, stock, preview);
        }
        finally { await db.Database.EnsureDeletedAsync(); Console.WriteLine("Removed isolated database " + name); }
    }
}
sealed class MemoryTempData : ITempDataProvider
{
    public IDictionary<string, object> LoadTempData(Microsoft.AspNetCore.Http.HttpContext context) => new Dictionary<string, object>();
    public void SaveTempData(Microsoft.AspNetCore.Http.HttpContext context, IDictionary<string, object> values) { }
}
