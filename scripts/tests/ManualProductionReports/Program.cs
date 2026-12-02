using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Net;
using System.Security.Claims;
using System.Text.Encodings.Web;
using ClosedXML.Excel;
using Dapper;
using Ekomers.Data;
using Ekomers.Data.Migrations;
using Ekomers.Models.Entity;
using Ekomers.Models.ViewModels.Raporlar;
using Ekomers.Web.Controllers;
using Ekomers.Web.Infrastructure.Auth;
using Microsoft.AspNetCore.Authentication;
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
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Options;

static void Check(bool value, string message) { if (!value) throw new Exception("FAIL " + message); Console.WriteLine("PASS " + message); }
static ClaimsPrincipal Actor(string? claim = null, bool admin = false) => new(new ClaimsIdentity(new[] { new Claim(ClaimTypes.Name, "Test User") }.Concat(claim == null ? [] : new[] { new Claim("Rapor", claim) }).Concat(admin ? new[] { new Claim(ClaimTypes.Role, "Admin") } : []), "Fixture"));
static List<ValidationResult> Validate(ManualProductionEditVM model) { var results = new List<ValidationResult>(); Validator.TryValidateObject(model, new ValidationContext(model), results, true); return results; }
static ManualProductionEditVM Form() => new() { PlannedDate = ManualProductionEditVM.Today.AddDays(-2), ProductionName = "Test Üretim <script>", RecipeId = 1, PlannedQuantity = 1000 };
var valid = Form(); Check(Validate(valid).Count == 0, "Plan with no actual/cost is valid");
var invalid = Form(); invalid.Status = ManualProductionStatus.Completed;
Check(Validate(invalid).Count >= 2, "Completion requires actual quantity, date and cost");
invalid = Form(); invalid.ActualQuantity = 10; Check(Validate(invalid).Count > 0, "Actual/date must be entered together");
invalid = Form(); invalid.Status = (ManualProductionStatus)999; Check(Validate(invalid).Count > 0, "Invalid status rejected");
invalid = Form(); invalid.PlannedQuantity = 0; Check(Validate(invalid).Count > 0, "Positive planned quantity required");
invalid = Form(); invalid.ProducedDate = ManualProductionEditVM.Today.AddDays(1); invalid.ActualQuantity = 1; invalid.Status = ManualProductionStatus.InProgress;
Check(Validate(invalid).Count > 0, "Future actual date rejected");
var complete = Form(); complete.Status = ManualProductionStatus.Completed; complete.ProducedDate = ManualProductionEditVM.Today; complete.ActualQuantity = 1100; complete.TotalCostExcludingVat = 0;
Check(Validate(complete).Count == 0, "Actual may exceed plan; explicit zero cost accepted");
var reader = Actor("UretimTakip"); var manager = Actor("UretimTakipYonet");
Check(ReportPermissions.CanAccess(reader, ReportPermissions.UretimTakip) && !ReportPermissions.CanAccess(reader, ReportPermissions.UretimTakipYonet), "Reader cannot manage");
Check(ReportPermissions.CanAccess(manager, ReportPermissions.UretimTakip) && ReportPermissions.CanAccess(manager, ReportPermissions.UretimTakipYonet), "Manager has read access");
Check(!ReportPermissions.CanAccess(Actor("PivotRaporlarYonet"), ReportPermissions.UretimTakip), "Other report permissions isolated");

// No portal/Logo configuration is read. All writes use this randomly named LocalDB fixture.
var database = "CodexManualProductionTest_" + Guid.NewGuid().ToString("N");
var masterBuilder = new SqlConnectionStringBuilder { DataSource = @"(localdb)\MSSQLLocalDB", InitialCatalog = "master", IntegratedSecurity = true, TrustServerCertificate = true };
await using var master = new SqlConnection(masterBuilder.ConnectionString); await master.OpenAsync();
await master.ExecuteAsync($"CREATE DATABASE [{database}]");
try
{
    var connectionBuilder = new SqlConnectionStringBuilder(masterBuilder.ConnectionString) { InitialCatalog = database };
    var options = new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlServer(connectionBuilder.ConnectionString).Options;
    await using var db = new ApplicationDbContext(options);
    Check(!db.Database.HasPendingModelChanges(), "Migration snapshot matches complete application model");
    var sqlGenerator = db.GetService<IMigrationsSqlGenerator>();
    var designModel = db.GetService<Microsoft.EntityFrameworkCore.Metadata.IDesignTimeModel>().Model;
    var migration = new AddManualProductionReports();
    await db.Database.ExecuteSqlRawAsync("""
        CREATE TABLE PrdRecipe(ID int PRIMARY KEY,Code nvarchar(60),Name nvarchar(200),IsActive bit,IsDelete bit);
        INSERT PrdRecipe VALUES(1,N'RCP-1',N'Örnek Reçete',1,0),(2,N'RCP-PASIF',N'Pasif reçete',0,0),(3,N'RCP-SILINMIS',N'Silinmiş reçete',1,1);
        CREATE TABLE AuthorizationCategory(ID int IDENTITY PRIMARY KEY,Ad nvarchar(250),Aciklama nvarchar(1000),IsActive bit,IsDelete bit,CreateDate datetime);
        CREATE TABLE Yetkilendirme(ID int IDENTITY PRIMARY KEY,Ad nvarchar(250),Aciklama nvarchar(1000),KategoriID int,PolicyName nvarchar(250),ClaimType nvarchar(100),ClaimName nvarchar(250),IsActive bit,IsDelete bit,CreateDate datetime,UpdateDate datetime);
        """);
    foreach (var command in sqlGenerator.Generate(migration.UpOperations, designModel)) await db.Database.ExecuteSqlRawAsync(command.CommandText);
    var recipeMigration = new AddManualProductionRecipe();
    foreach (var command in sqlGenerator.Generate(recipeMigration.UpOperations, designModel)) await db.Database.ExecuteSqlRawAsync(command.CommandText);
    Check(await db.Database.SqlQueryRaw<int>("SELECT COUNT(*) AS Value FROM Yetkilendirme WHERE ClaimType=N'Rapor' AND IsActive=1").SingleAsync() == 2, "Migration creates two permission definitions");
    UretimTakipRaporuController Controller(ApplicationDbContext context) => new(context) {
        ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = manager } },
        TempData = new TempDataDictionary(new DefaultHttpContext(), new MemoryTempData())
    };
    var controller = Controller(db);
    Check(await controller.Duzenle(Form(), default) is RedirectToActionResult, "Manual plan saved");
    var row = await db.RptManualProductions.SingleAsync();
    Check(row.RecipeId == 1 && row.RecipeLabel == "RCP-1 - Örnek Reçete", "Selected recipe saved with display label");
    var recipeOptions = (ManualProductionEditVM)((ViewResult)await controller.Duzenle(0, default)).Model!;
    Check(recipeOptions.RecipeOptions.Count == 1 && recipeOptions.RecipeOptions[0].Value == "1", "Only active recipes offered for new selection");
    var badRecipe = Form(); badRecipe.RecipeId = 2;
    var badController = Controller(db);
    Check(await badController.Duzenle(badRecipe, default) is ViewResult && !badController.ModelState.IsValid && await db.RptManualProductions.CountAsync() == 1, "Inactive recipe rejected without creating a record");
    await db.Database.ExecuteSqlRawAsync("UPDATE PrdRecipe SET IsActive=0 WHERE ID=1");
    var retained = (ManualProductionEditVM)((ViewResult)await controller.Duzenle(row.ID, default)).Model!;
    Check(retained.RecipeId == 1 && retained.RecipeOptions.Single().Text.EndsWith("(Pasif)"), "Existing inactive recipe remains selected when editing");
    await db.Database.ExecuteSqlRawAsync("UPDATE PrdRecipe SET IsActive=1 WHERE ID=1");
    Check(row.ActualQuantity == null && row.TotalCostExcludingVat == null && await db.RptManualProductionHistories.CountAsync() == 1, "Unknown actual/cost remain null and creation audited");
    var edit = (ManualProductionEditVM)((ViewResult)await controller.Duzenle(row.ID, default)).Model!;
    var stale = (ManualProductionEditVM)((ViewResult)await controller.Duzenle(row.ID, default)).Model!;
    edit.Status = ManualProductionStatus.InProgress; edit.ActualQuantity = 400; edit.ProducedDate = ManualProductionEditVM.Today; edit.TotalCostExcludingVat = 12500.50m;
    await controller.Duzenle(edit, default);
    var report = (ManualProductionReportVM)((ViewResult)await controller.Index(new(), default)).Model!;
    Check(report.Count == 1 && report.PlannedTotal == 1000 && report.ActualTotal == 400 && report.CostTotal == 12500.50m && report.OverdueCount == 1 && report.InProgressCount == 1, "SQL Server report aggregates and overdue logic");
    Check(report.Rows[0].RecipeId == 1 && ((ManualProductionReportVM)((ViewResult)await controller.Index(new() { Search = "RCP-1" }, default)).Model!).Count == 1, "Recipe survives editing and can be searched in report");
    var history = await db.RptManualProductionHistories.OrderBy(x => x.ID).LastAsync();
    Check(history.BeforeJson!.Contains("\"ActualQuantity\":null") && history.AfterJson.Contains("12500.50"), "Audit contains before/after snapshots");
    await using (var other = new ApplicationDbContext(options)) {
        var staleController = Controller(other); stale.Notes = "Stale edit";
        Check(await staleController.Duzenle(stale, default) is ViewResult && !staleController.ModelState.IsValid, "Stale update rejected");
    }
    Check(await db.RptManualProductionHistories.CountAsync() == 2, "Stale edit does not leave an audit record");
    var file = (FileContentResult)await controller.Excel(new(), default);
    using (var workbook = new XLWorkbook(new MemoryStream(file.FileContents))) {
        var sheet = workbook.Worksheet(1);
        Check(sheet.Cell(2, 6).GetValue<decimal>() == 12500.50m && sheet.Cell(2, 2).GetString() == Form().ProductionName && !sheet.Cell(2, 2).HasFormula && sheet.Cell(2, 11).GetString() == "RCP-1 - Örnek Reçete", "Excel has numeric cost and literal user text");
    }
    Check(((ManualProductionReportVM)((ViewResult)await controller.Index(new() { Search = "absent" }, default)).Model!).Count == 0, "Search filters rows and totals");
    var cancelled = Form(); cancelled.Status = ManualProductionStatus.Cancelled; cancelled.PlannedQuantity = 500; cancelled.TotalCostExcludingVat = 500;
    await controller.Duzenle(cancelled, default);
    report = (ManualProductionReportVM)((ViewResult)await controller.Index(new(), default)).Model!;
    Check(report.Count == 2 && report.PlannedTotal == 1000 && report.CostTotal == 12500.50m, "Cancelled rows visible but excluded from summaries");
    var overdue = (ManualProductionReportVM)((ViewResult)await controller.Index(new() { OverdueOnly = true }, default)).Model!;
    Check(overdue.Count == 1, "Cancelled rows excluded from overdue filter");

    // Render the real compiled Razor templates, without layout/external app services.
    var builder = WebApplication.CreateBuilder(new WebApplicationOptions { ApplicationName = typeof(UretimTakipRaporuController).Assembly.GetName().Name, EnvironmentName = "Development", Args = [] });
    builder.Logging.ClearProviders(); builder.Services.AddControllersWithViews().AddApplicationPart(typeof(UretimTakipRaporuController).Assembly);
    builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
    builder.Services.AddAuthentication("Fixture").AddScheme<AuthenticationSchemeOptions, FixtureAuthentication>("Fixture", _ => {});
    builder.Services.AddAuthorization(ReportPermissions.AddPolicies);
    await using var host = builder.Build(); host.UseRouting(); host.UseAuthentication(); host.UseAuthorization();
    host.Use(async (http, next) => { if (http.GetEndpoint() != null) http.Response.StatusCode = 204; else await next(); });
    host.MapDefaultControllerRoute(); host.Urls.Add("http://127.0.0.1:0"); await host.StartAsync();
    using var client = new HttpClient { BaseAddress = new Uri(host.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single()) };
    foreach (var actor in new[] { "reader", "manager", "other", "anonymous", "admin" }) foreach (var route in new[] { ("Index", "GET", false), ("Excel", "GET", false), ("Gecmis", "GET", false), ("Duzenle", "GET", true), ("Duzenle", "POST", true), ("Arsivle", "POST", true) }) {
        using var request = new HttpRequestMessage(new HttpMethod(route.Item2), "/UretimTakipRaporu/" + route.Item1); request.Headers.Add("X-Actor", actor);
        using var response = await client.SendAsync(request);
        var allowed = actor is "admin" or "manager" || actor == "reader" && !route.Item3;
        Check((int)response.StatusCode == (allowed ? 204 : actor == "anonymous" ? 401 : 403), $"MVC policy {actor} {route.Item2} {route.Item1}");
    }
    foreach (var method in typeof(UretimTakipRaporuController).GetMethods().Where(x => x.GetCustomAttributes(typeof(HttpPostAttribute), true).Length > 0))
        Check(method.GetCustomAttributes(typeof(ValidateAntiForgeryTokenAttribute), true).Length == 1, "Antiforgery on " + method.Name);
    var readHtml = WebUtility.HtmlDecode(await Render(host, "Index", report, reader));
    var manageHtml = WebUtility.HtmlDecode(await Render(host, "Index", report, manager));
    Check(readHtml.Contains("Üretilecek Tarih") && !readHtml.Contains("Yeni Üretim Kaydı") && manageHtml.Contains("Yeni Üretim Kaydı") && manageHtml.Contains("Arşivle"), "Report columns and write actions follow permission");
    Check(!(await Render(host, "Index", report, reader)).Contains("<script>"), "Production text HTML-encoded");
    var editHtml = await Render(host, "Duzenle", edit, manager);
    Check(editHtml.Contains("TotalCostExcludingVat") && editHtml.Contains("mpr-recipe") && editHtml.Contains("RecipeId") && editHtml.IndexOf("id=\"ProductionName\"") < editHtml.IndexOf("id=\"RecipeId\""), "Select2 recipe field renders below production name");
    Check(WebUtility.HtmlDecode(await Render(host, "Gecmis", await db.RptManualProductionHistories.ToListAsync(), reader)).Contains("Önceki"), "Real before/after history renders");
    await host.StopAsync();
    db.ChangeTracker.Clear();
    row = await db.RptManualProductions.SingleAsync(x => x.ID == row.ID);
    await controller.Arsivle(row.ID, Convert.ToBase64String(row.Version), default);
    report = (ManualProductionReportVM)((ViewResult)await controller.Index(new(), default)).Model!;
    Check(report.Count == 1 && report.PlannedTotal == 0 && await db.RptManualProductionHistories.CountAsync() == 4, "Archive retains history and removes row from report");
    foreach (var command in sqlGenerator.Generate(recipeMigration.DownOperations, designModel)) await db.Database.ExecuteSqlRawAsync(command.CommandText);
    foreach (var command in sqlGenerator.Generate(migration.DownOperations, designModel)) await db.Database.ExecuteSqlRawAsync(command.CommandText);
    Check(await db.Database.SqlQueryRaw<int>("SELECT COUNT(*) AS Value FROM Yetkilendirme WHERE IsActive=1").SingleAsync() == 0, "Migration rollback removes tables and deactivates permissions");
}
finally
{
    SqlConnection.ClearAllPools();
    // The target is the exact random fixture created above, never an application database.
    if (!System.Text.RegularExpressions.Regex.IsMatch(database, "^CodexManualProductionTest_[a-f0-9]{32}$")) throw new InvalidOperationException("Unexpected fixture name");
    await master.ExecuteAsync($"ALTER DATABASE [{database}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE");
    await master.ExecuteAsync($"DROP DATABASE [{database}]");
}
Console.WriteLine("All manual production checks passed.");

static async Task<string> Render(WebApplication host, string name, object model, ClaimsPrincipal user)
{
    using var scope = host.Services.CreateScope();
    var http = new DefaultHttpContext { RequestServices = scope.ServiceProvider, User = user };
    http.SetEndpoint(new Endpoint(null, new EndpointMetadataCollection(), "RenderFixture"));
    http.Request.RouteValues["controller"] = "UretimTakipRaporu"; http.Request.RouteValues["action"] = name;
    var action = new ActionContext(http, new RouteData(http.Request.RouteValues), new ActionDescriptor(), new ModelStateDictionary());
    var view = scope.ServiceProvider.GetRequiredService<IRazorViewEngine>().GetView(null, "/Views/UretimTakipRaporu/" + name + ".cshtml", false);
    if (!view.Success) throw new Exception("Missing compiled view " + name);
    using var writer = new StringWriter();
    await view.View.RenderAsync(new ViewContext(action, view.View, new ViewDataDictionary(new EmptyModelMetadataProvider(), action.ModelState) { Model = model }, new TempDataDictionary(http, new MemoryTempData()), writer, new HtmlHelperOptions()));
    return writer.ToString();
}
sealed class MemoryTempData : ITempDataProvider { public IDictionary<string, object> LoadTempData(HttpContext c) => new Dictionary<string, object>(); public void SaveTempData(HttpContext c, IDictionary<string, object> values) {} }
sealed class FixtureAuthentication(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var actor = Request.Headers["X-Actor"].ToString();
        if (actor == "anonymous") return Task.FromResult(AuthenticateResult.NoResult());
        var claims = new List<Claim> { new(ClaimTypes.Name, "Fixture") };
        if (actor == "reader") claims.Add(new("Rapor", "UretimTakip"));
        if (actor == "manager") claims.Add(new("Rapor", "UretimTakipYonet"));
        if (actor == "other") claims.Add(new("Rapor", "PivotRaporlarYonet"));
        if (actor == "admin") claims.Add(new(ClaimTypes.Role, "Admin"));
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(claims, Scheme.Name)), Scheme.Name)));
    }
}
