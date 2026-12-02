using System.Text.Encodings.Web;
using Ekomers.Data;
using Ekomers.Models.Entity.Production;
using Ekomers.Models.Entity.Purchasing;
using Ekomers.Models.Enums;
using Ekomers.Models.ViewModels.Purchasing;
using Ekomers.Web.Controllers;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.Razor;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;

static void Check(bool condition, string message)
{
    if (!condition) throw new Exception("FAIL " + message);
    Console.WriteLine("PASS " + message);
}
var database = "CodexPurchaseOrderItems_" + Guid.NewGuid().ToString("N");
var connection = new SqlConnectionStringBuilder { DataSource = "(localdb)\\MSSQLLocalDB", InitialCatalog = database, IntegratedSecurity = true, TrustServerCertificate = true };
await using var db = new ItemsContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlServer(connection.ConnectionString).Options);
try
{
    await db.Database.EnsureCreatedAsync();
    var unit = new PrdUnit { Code = "ADET", Name = "Adet" };
    var kg = new PrdUnit { Code = "KG", Name = "Kilogram" };
    db.AddRange(unit, kg); await db.SaveChangesAsync();
    var vitamin = new PrdMaterial { Code = "150HM.TEST.001", Name = "Vitamin C <script>alert(1)</script>", UnitId = unit.ID };
    var powder = new PrdMaterial { Code = "150HM.TEST.002", Name = "Toz hammadde", UnitId = kg.ID };
    var alpha = new PurSupplier { Code = "320.A", Name = "Alpha Tedarik" };
    var beta = new PurSupplier { Code = "320.B", Name = "Beta Tedarik" };
    db.AddRange(vitamin, powder, alpha, beta); await db.SaveChangesAsync();
    var date = new DateTime(2026, 12, 1, 23, 59, 0);
    var order = new PurPurchaseOrder { OrderNumber = "SS-ALPHA", SupplierId = alpha.ID, OrderDate = date, CurrencyCode = "TRY", NetTotal = 250, TaxTotal = 50, GrandTotal = 300 };
    var other = new PurPurchaseOrder { OrderNumber = "SS-BETA", SupplierId = beta.ID, OrderDate = date.AddDays(-1), CurrencyCode = "USD", ExchangeRate = 35, NetTotal = 20, TaxTotal = 4, GrandTotal = 24 };
    var cancelled = new PurPurchaseOrder { OrderNumber = "SS-CANCELLED", SupplierId = alpha.ID, OrderDate = date, Status = PurPurchaseOrderStatus.Cancelled };
    var deleted = new PurPurchaseOrder { OrderNumber = "SS-DELETED", SupplierId = alpha.ID, OrderDate = date, IsDelete = true };
    db.AddRange(order, other, cancelled, deleted); await db.SaveChangesAsync();
    PurPurchaseOrderLine Line(PurPurchaseOrder o, PrdMaterial m, int unitId, int sequence, decimal qty, decimal price, decimal received = 0) => new()
    {
        PurchaseOrderId = o.ID, MaterialId = m.ID, UnitId = unitId, Sequence = sequence,
        OrderedQuantity = qty, ReceivedQuantity = received, NetUnitPrice = price, UnitPrice = price,
        NetTotal = qty * price, TaxTotal = qty * price * .2m, GrandTotal = qty * price * 1.2m, VatRate = 20,
        Status = received >= qty ? PurPurchaseOrderLineStatus.Received : received > 0 ? PurPurchaseOrderLineStatus.PartiallyReceived : PurPurchaseOrderLineStatus.Open
    };
    var first = Line(order, vitamin, unit.ID, 1, 100, 1.5m, 25);
    var second = Line(order, powder, kg.ID, 2, 5, 20, 5);
    var cancelledLine = Line(order, vitamin, unit.ID, 3, 999, 1); cancelledLine.Status = PurPurchaseOrderLineStatus.Cancelled;
    var deletedLine = Line(order, vitamin, unit.ID, 4, 888, 1); deletedLine.IsDelete = true;
    db.AddRange(first, second, Line(other, vitamin, unit.ID, 1, 10, 2), Line(cancelled, vitamin, unit.ID, 1, 777, 1), Line(deleted, vitamin, unit.ID, 1, 666, 1), cancelledLine, deletedLine);
    await db.SaveChangesAsync(); db.ChangeTracker.Clear();
    SatinalmaYonetimiController Controller() => new(db, null!, null!, null!, null!) { ControllerContext = new() { HttpContext = new DefaultHttpContext() } };
    async Task<PurchaseOrderItemsVM> Load(PurchaseOrderItemsVM? model = null)
    {
        var controller = Controller();
        var result = (ViewResult)await controller.SiparisKalemleri(model ?? new(), default);
        Check(controller.ModelState.IsValid, "Valid report filters accepted");
        return (PurchaseOrderItemsVM)result.Model!;
    }
    var all = await Load();
    Check(all.TotalCount == 3 && all.OrderCount == 2 && all.Items.Count == 3, "Each order line is shown once; cancelled and deleted rows/parents are excluded");
    Check(all.Items.Take(2).All(x => x.OrderId == order.ID) && all.Items[0].Sequence == 1, "Newest orders first with stable line sequence");
    Check(all.Items[0].RemainingQuantity == 75 && all.Items[1].Unit == "Kilogram" && all.Items[1].RemainingQuantity == 0, "Quantities, units and partial/full receipts are retained");
    Check(all.Totals.Single(x => x.CurrencyCode == "TRY").NetTotal == 250 && all.Totals.Single(x => x.CurrencyCode == "TRY").GrandTotal == 300 && all.Totals.Single(x => x.CurrencyCode == "USD").GrandTotal == 24, "Totals use line amounts, never repeat order totals, and separate currencies");
    Check((await Load(new() { Product = "  150HM.TEST.001  ", Supplier = "Alpha" })).TotalCount == 1, "Product and supplier filters combine and trim whitespace");
    Check((await Load(new() { Product = "Toz", OrderNumber = "ALPHA" })).Items.Single().LineId == second.ID, "Product names and order number filters work together");
    Check((await Load(new() { Supplier = "320.B" })).Items.Single().CurrencyCode == "USD", "Supplier code filter works");
    Check((await Load(new() { StartDate = date.Date, EndDate = date.Date })).TotalCount == 2, "Date filter includes the full end day");
    Check((await Load(new() { Status = PurPurchaseOrderLineStatus.PartiallyReceived })).Items.Single().LineId == first.ID, "Status filter returns partially received rows");
    Check((await Load(new() { Status = PurPurchaseOrderLineStatus.Cancelled })).TotalCount == 2, "Explicit cancelled filter includes cancelled lines and cancelled parent orders");
    Check((await Load(new() { Product = "missing" })).TotalCount == 0, "Empty results have no unrelated rows");
    foreach (var invalid in new[] {
        new PurchaseOrderItemsVM { StartDate = date, EndDate = date.AddDays(-1) },
        new PurchaseOrderItemsVM { EndDate = DateTime.MaxValue },
        new PurchaseOrderItemsVM { Status = (PurPurchaseOrderLineStatus)999 }
    })
    {
        var controller = Controller(); await controller.SiparisKalemleri(invalid, default);
        Check(!controller.ModelState.IsValid, "Invalid dates/status rejected before executing report");
    }
    Check(typeof(SatinalmaYonetimiController).GetCustomAttributes(typeof(AuthorizeAttribute), true).Cast<AuthorizeAttribute>().Any(x => x.Policy == "SatinalmaGoruntule"), "Report inherits existing purchasing authorization");
    for (var i = 0; i < 55; i++) db.Add(Line(order, vitamin, unit.ID, 10 + i, 1, 1));
    await db.SaveChangesAsync(); db.ChangeTracker.Clear();
    var page1 = await Load(); var page2 = await Load(new() { Page = 2 });
    Check(page1.TotalCount == 58 && page1.Items.Count == 50 && page2.Items.Count == 8 && !page1.Items.Select(x => x.LineId).Intersect(page2.Items.Select(x => x.LineId)).Any(), "Pagination has no missing or duplicated lines");
    Check(page1.Totals.Single(x => x.CurrencyCode == "TRY").NetTotal == 305 && page2.Totals.Single(x => x.CurrencyCode == "TRY").NetTotal == 305, "Totals cover all filtered rows rather than the current page");
    Check((await Load(new() { Page = int.MaxValue })).Page == 2 && (await Load(new() { Page = -1 })).Page == 1, "Page bounds are clamped safely");
    await using (var actual = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlServer(connection.ConnectionString).Options))
    {
        var controller = new SatinalmaYonetimiController(actual, null!, null!, null!, null!) { ControllerContext = new() { HttpContext = new DefaultHttpContext() } };
        var result = (ViewResult)await controller.SiparisKalemleri(new() { Supplier = "Beta" }, default);
        Check(((PurchaseOrderItemsVM)result.Model!).Items.Single().GrandTotal == 24, "Queries also execute with production EF mappings");
    }
    await Preview.Run(Controller, args.Contains("--preview"));
}
finally
{
    await db.Database.EnsureDeletedAsync();
    Console.WriteLine("Removed isolated database " + database);
}

sealed class ItemsContext(DbContextOptions<ApplicationDbContext> options) : ApplicationDbContext(options)
{
    protected override void OnModelCreating(ModelBuilder b)
    {
        var keep = new[] { typeof(PrdMaterial), typeof(PrdUnit), typeof(PurSupplier), typeof(PurPurchaseOrder), typeof(PurPurchaseOrderLine) };
        foreach (var t in b.Model.GetEntityTypes().Select(x => x.ClrType).Where(x => !keep.Contains(x)).ToList()) b.Ignore(t);
        foreach (var t in keep) { b.Entity(t).HasBaseType((Type?)null); b.Entity(t).ToTable(t.Name); b.Entity(t).HasKey("ID"); }
        foreach (var property in b.Model.GetEntityTypes().SelectMany(x => x.GetProperties()).Where(x => x.ClrType == typeof(decimal) || x.ClrType == typeof(decimal?))) { property.SetPrecision(18); property.SetScale(6); }
    }
}

static class Preview
{
    public static async Task Run(Func<SatinalmaYonetimiController> create, bool serve)
    {
        var root = new DirectoryInfo(Directory.GetCurrentDirectory());
        while (root != null && !Directory.Exists(Path.Combine(root.FullName, "Ekomers.Web", "wwwroot"))) root = root.Parent;
        var builder = WebApplication.CreateBuilder(); builder.Logging.ClearProviders(); builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddControllersWithViews().AddApplicationPart(typeof(SatinalmaYonetimiController).Assembly);
        builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
        await using var app = builder.Build();
        app.UseStaticFiles(new StaticFileOptions { FileProvider = new PhysicalFileProvider(Path.Combine(root!.FullName, "Ekomers.Web", "wwwroot")) });
        async Task<string> Render(HttpContext http, PurchaseOrderItemsVM model, ModelStateDictionary state)
        {
            http.SetEndpoint(new Endpoint(_ => Task.CompletedTask, new EndpointMetadataCollection(), "Fixture"));
            var route = new RouteData(); route.Values["controller"] = "SatinalmaYonetimi"; route.Values["action"] = "SiparisKalemleri";
            var action = new ActionContext(http, route, new ActionDescriptor(), state);
            var view = http.RequestServices.GetRequiredService<IRazorViewEngine>().GetView(null, "/Views/SatinalmaYonetimi/SiparisKalemleri.cshtml", false);
            if (!view.Success) throw new Exception("Compiled view not found");
            using var writer = new StringWriter();
            await view.View.RenderAsync(new ViewContext(action, view.View, new ViewDataDictionary(new EmptyModelMetadataProvider(), state) { Model = model }, new TempDataDictionary(http, new MemoryTempData()), writer, new HtmlHelperOptions()));
            return writer.ToString();
        }
        app.MapGet("/SatinalmaYonetimi/SiparisKalemleri", (Delegate)new Func<HttpContext, Task<IResult>>(async http =>
        {
            var q = http.Request.Query;
            var model = new PurchaseOrderItemsVM { Product = q["Product"], Supplier = q["Supplier"], OrderNumber = q["OrderNumber"], Status = Enum.TryParse<PurPurchaseOrderLineStatus>(q["Status"], out var status) ? status : null, Page = int.TryParse(q["page"], out var page) ? page : 1, StartDate = DateTime.TryParse(q["startDate"], out var start) ? start : null, EndDate = DateTime.TryParse(q["endDate"], out var end) ? end : null };
            var c = create(); c.ControllerContext.HttpContext = http;
            await c.SiparisKalemleri(model, http.RequestAborted);
            var html = await Render(http, model, c.ModelState);
            return Results.Content("<!doctype html><html lang='tr'><head><meta charset='utf-8'><title>TEST · Sipariş Kalemleri</title><link rel='stylesheet' href='/assets1/plugins/global/plugins.bundle.css'><link rel='stylesheet' href='/assets1/css/style.bundle.css'></head><body style='padding:24px;background:#f4f8f6'><div class='alert alert-warning'>İZOLE TEST · Canlı satınalma verilerine bağlı değildir.</div>" + html + "</body></html>", "text/html; charset=utf-8");
        }));
        app.MapGet("/fixture-stop", (IHostApplicationLifetime lifetime) => { lifetime.StopApplication(); return "Isolated preview stopped."; });
        app.MapDefaultControllerRoute(); await app.StartAsync();
        using (var scope = app.Services.CreateScope())
        {
            var http = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
            var c = create(); await c.SiparisKalemleri(new() { Product = "Vitamin" }, default);
            var model = (PurchaseOrderItemsVM)((ViewResult)await c.SiparisKalemleri(new() { Product = "Vitamin" }, default)).Model!;
            var html = await Render(http, model, c.ModelState);
            if (!html.Contains(HtmlEncoder.Default.Encode("<script>alert(1)</script>")) || html.Contains("<script>alert(1)</script>")) throw new Exception("FAIL Razor escaping");
            if (!html.Contains("page=2") || !html.Contains("Product=Vitamin")) throw new Exception("FAIL Pagination links preserve filters");
            Console.WriteLine("PASS Compiled Razor renders the table, escapes product names and preserves filters in pagination");
        }
        if (serve)
        {
            Console.WriteLine("PREVIEW " + app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single() + "/SatinalmaYonetimi/SiparisKalemleri");
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(15));
            try { await app.WaitForShutdownAsync(timeout.Token); } catch (OperationCanceledException) { }
        }
        await app.StopAsync();
    }
}
sealed class MemoryTempData : ITempDataProvider
{
    public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>();
    public void SaveTempData(HttpContext context, IDictionary<string, object> values) { }
}
