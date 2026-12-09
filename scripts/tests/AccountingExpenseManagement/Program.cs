using System.Net;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.RegularExpressions;
using Dapper;
using Ekomers.Data;
using Ekomers.Data.Services.Profitability;
using Ekomers.Models.Ekomers;
using Ekomers.Models.Entity.Profitability;
using Ekomers.Models.ViewModels.Profitability;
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
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Options;

static void Check(bool value, string message) { if (!value) throw new Exception("FAIL " + message); Console.WriteLine("PASS " + message); }
var database = "CodexExpenseManagement_" + Guid.NewGuid().ToString("N");
var connection = new SqlConnectionStringBuilder { DataSource = "(localdb)\\MSSQLLocalDB", InitialCatalog = database, IntegratedSecurity = true, TrustServerCertificate = true };
var options = new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlServer(connection.ConnectionString).Options;
await using var db = new EditContext(options);
try
{
    await db.Database.EnsureCreatedAsync();
    await db.Database.ExecuteSqlRawAsync("CREATE TABLE dbo.LG_100_EMUHACC (CODE varchar(100) NOT NULL PRIMARY KEY, DEFINITION_ nvarchar(300) NULL)");
    var fixedGroup = new RptAccountingExpenseGroup { Name = "Fabrika / Direkt işçilik / Sabit", Behavior = RptExpenseBehavior.Fixed, Stage = RptExpenseStage.Operating, IsActive = true, IsDelete = false };
    var variableGroup = new RptAccountingExpenseGroup { Name = "Fabrika / Dolaylı personel / Değişken", Behavior = RptExpenseBehavior.Variable, Stage = RptExpenseStage.Operating, IsActive = true, IsDelete = false };
    db.AddRange(fixedGroup, variableGroup); await db.SaveChangesAsync();
    for (var i = 0; i < 60; i++)
    {
        var code = "730.10." + (10000 + i * 100);
        await db.Database.GetDbConnection().ExecuteAsync("INSERT INTO dbo.LG_100_EMUHACC (CODE,DEFINITION_) VALUES (@Code,@Name)", new { Code = code, Name = "FABRİKA PERSONEL ÜCRETİ " + i.ToString("D2") });
        db.Add(new RptAccountingExpenseRule { AccountCode = code, ExpenseGroupId = i % 2 == 0 ? fixedGroup.ID : variableGroup.ID, ValidFrom = new DateTime(2026, 1, 1), IsActive = true, IsDelete = false });
    }
    await db.SaveChangesAsync(); db.ChangeTracker.Clear();
    var firstRule = await db.RptAccountingExpenseRules.OrderBy(x => x.ID).FirstAsync();
    var root = new DirectoryInfo(Directory.GetCurrentDirectory()); while (root != null && !Directory.Exists(Path.Combine(root.FullName, "Ekomers.Web", "wwwroot"))) root = root.Parent;
    var webroot = Path.Combine(root!.FullName, "Ekomers.Web", "wwwroot");
    var builder = WebApplication.CreateBuilder(); builder.Logging.ClearProviders(); builder.WebHost.UseUrls("http://127.0.0.1:0");
    builder.Services.AddScoped<ApplicationDbContext>(_ => new EditContext(options));
    builder.Services.AddScoped(_ => new LogoContext(new DbContextOptionsBuilder<LogoContext>().UseSqlServer(connection.ConnectionString).Options));
    builder.Services.AddScoped<IAccountingExpenseService, FakeExpenses>();
    builder.Services.AddControllersWithViews().AddApplicationPart(typeof(SatisKarlilikGiderleriController).Assembly);
    builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
    builder.Services.AddAuthentication("Fixture").AddScheme<AuthenticationSchemeOptions, FixtureAuth>("Fixture", _ => { });
    builder.Services.AddAuthorization(ReportPermissions.AddPolicies);
    await using var app = builder.Build();
    app.UseStaticFiles(new StaticFileOptions { FileProvider = new PhysicalFileProvider(webroot) }); app.UseAuthentication(); app.UseAuthorization();
    app.MapGet("/fixture", (Delegate)new Func<HttpContext, Task<IResult>>(async http =>
    {
        var context = http.RequestServices.GetRequiredService<ApplicationDbContext>();
        var controller = ActivatorUtilities.CreateInstance<SatisKarlilikGiderleriController>(http.RequestServices);
        controller.ControllerContext = new() { HttpContext = http };
        var result = (ViewResult)await controller.Index(new DateTime(2026, 1, 1), new DateTime(2026, 12, 31), http.RequestAborted);
        var html = await Render(http, result.Model!);
        return Results.Content("<!doctype html><html lang='tr'><head><meta charset='utf-8'><meta name='viewport' content='width=device-width,initial-scale=1'><title>TEST · Gider Yönetimi</title><link rel='stylesheet' href='/assets1/plugins/global/plugins.bundle.css'><link rel='stylesheet' href='/assets1/css/style.bundle.css'><link rel='stylesheet' href='/css/accounting-expense-management.css'></head><body style='padding:24px;background:#f4f8f6'><div class='alert alert-warning'>İZOLE TEST · Portal ve Logo canlı verilerinden bağımsızdır.</div>" + html + "<script src='/assets1/plugins/global/plugins.bundle.js'></script><script src='/js/accounting-expense-management.js'></script></body></html>", "text/html; charset=utf-8");
    }));
    app.MapGet("/fixture-stop", (IHostApplicationLifetime lifetime) => { lifetime.StopApplication(); return "Isolated preview stopped."; });
    app.MapDefaultControllerRoute(); await app.StartAsync();
    var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
    using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, CookieContainer = new CookieContainer() }) { BaseAddress = new Uri(address) };
    var initial = await client.GetStringAsync("/fixture");
    var token = WebUtility.HtmlDecode(Regex.Match(initial, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value);
    Check(token.Length > 0 && initial.Contains("data-expense-panel=\"rules\""), "Real Razor renders tabs and antiforgery tokens");
    Check(WebUtility.HtmlDecode(initial).Contains("FABRİKA PERSONEL ÜCRETİ 59"), "Rules without period movements resolve their names from the Logo chart");
    async Task<HttpResponseMessage> Post(string action, Dictionary<string,string> fields, bool ajax = true, bool csrf = true, bool reader = false)
    {
        if (csrf) fields["__RequestVerificationToken"] = token;
        fields["startDate"] = "2026-01-01"; fields["endDate"] = "2026-12-31";
        var request = new HttpRequestMessage(HttpMethod.Post, "/SatisKarlilikGiderleri/" + action) { Content = new FormUrlEncodedContent(fields) };
        if (ajax) request.Headers.Add("X-Requested-With", "XMLHttpRequest");
        if (reader) request.Headers.Add("X-Fixture-Reader", "true");
        return await client.SendAsync(request);
    }
    async Task Expect(HttpResponseMessage response, HttpStatusCode status, string message)
    {
        Check(response.StatusCode == status && response.Headers.Location == null && response.Content.Headers.ContentType?.MediaType == "application/json", message);
        var body = await response.Content.ReadAsStringAsync();
        Check(body.Contains(status == HttpStatusCode.OK ? "\"success\":true" : "\"success\":false"), "JSON reports the correct outcome");
    }
    await Expect(await Post("GrupKaydet", new() { ["Name"] = "Test <script> gideri", ["Behavior"] = "1", ["Stage"] = "1" }), HttpStatusCode.OK, "AJAX group creation returns JSON without redirect");
    var created = await db.RptAccountingExpenseGroups.AsNoTracking().SingleAsync(x => x.Name == "Test <script> gideri");
    await Expect(await Post("GrupKaydet", new() { ["id"] = created.ID.ToString(), ["Name"] = "Güncel test grubu", ["Behavior"] = "2", ["Stage"] = "1" }), HttpStatusCode.OK, "AJAX updates group fields");
    await Expect(await Post("GrupKaydet", new() { ["Name"] = "Güncel test grubu", ["Behavior"] = "1", ["Stage"] = "1" }), HttpStatusCode.BadRequest, "Duplicate group validation returns JSON failure");
    await Expect(await Post("GrupSil", new() { ["id"] = fixedGroup.ID.ToString() }), HttpStatusCode.BadRequest, "A used group still cannot be deleted");
    await Expect(await Post("GrupSil", new() { ["id"] = created.ID.ToString() }), HttpStatusCode.OK, "Unused group deletion is archived through AJAX");
    await Expect(await Post("HesaplariBagla", new() { ["AccountCodes"] = firstRule.AccountCode, ["ExpenseGroupId"] = variableGroup.ID.ToString(), ["ValidFrom"] = "2026-07-01" }), HttpStatusCode.OK, "AJAX mapping maintains date versioning");
    db.ChangeTracker.Clear();
    Check((await db.RptAccountingExpenseRules.FindAsync(firstRule.ID))!.ValidTo == new DateTime(2026, 6, 30), "Mapping closes the previous open interval");
    var next = await db.RptAccountingExpenseRules.AsNoTracking().SingleAsync(x => x.AccountCode == firstRule.AccountCode && x.ValidFrom == new DateTime(2026, 7, 1));
    await Expect(await Post("KuralDuzenle", new() { ["id"] = next.ID.ToString(), ["expenseGroupId"] = fixedGroup.ID.ToString(), ["validFrom"] = "2026-06-01" }), HttpStatusCode.BadRequest, "Overlapping rule dates are rejected without redirect");
    await Expect(await Post("KuralDuzenle", new() { ["id"] = next.ID.ToString(), ["expenseGroupId"] = fixedGroup.ID.ToString(), ["validFrom"] = "2026-07-01", ["validTo"] = "2026-12-31" }), HttpStatusCode.OK, "Rule updates return JSON and preserve the accounting code");
    await Expect(await Post("KuralDuzenle", new() { ["id"] = next.ID.ToString(), ["expenseGroupId"] = fixedGroup.ID.ToString(), ["validFrom"] = "not-a-date" }), HttpStatusCode.BadRequest, "Malformed dates are rejected by model validation");
    await Expect(await Post("KuralSil", new() { ["id"] = next.ID.ToString() }), HttpStatusCode.OK, "Rule deletion is archived through AJAX");
    await Expect(await Post("KuralSil", new() { ["id"] = "2147483647" }), HttpStatusCode.NotFound, "Missing records return a useful JSON error");
    await Expect(await Post("HazirGruplariOlustur", new()), HttpStatusCode.OK, "Preset creation stays on the management page in AJAX mode");
    var unauthorized = await Post("GrupKaydet", new() { ["Name"] = "Forbidden", ["Behavior"] = "1", ["Stage"] = "1" }, reader:true);
    Check(unauthorized.StatusCode == HttpStatusCode.Forbidden && !await db.RptAccountingExpenseGroups.AnyAsync(x => x.Name == "Forbidden"), "Read-only report permission cannot mutate configuration");
    var noToken = await Post("GrupKaydet", new() { ["Name"] = "No CSRF", ["Behavior"] = "1", ["Stage"] = "1" }, csrf:false);
    Check(noToken.StatusCode == HttpStatusCode.BadRequest && !await db.RptAccountingExpenseGroups.AnyAsync(x => x.Name == "No CSRF"), "Antiforgery is enforced for AJAX writes");
    var normal = await Post("GrupKaydet", new() { ["Name"] = "Normal form", ["Behavior"] = "1", ["Stage"] = "1" }, ajax:false);
    Check(normal.StatusCode == HttpStatusCode.Redirect && normal.Headers.Location != null, "Non-AJAX forms retain their redirect fallback");
    using var refreshRequest = new HttpRequestMessage(HttpMethod.Get, "/SatisKarlilikGiderleri/Index?startDate=2026-01-01&endDate=2026-12-31");
    refreshRequest.Headers.Add("X-Requested-With", "XMLHttpRequest");
    var refreshed = await client.SendAsync(refreshRequest); var fragment = await refreshed.Content.ReadAsStringAsync();
    Check(refreshed.IsSuccessStatusCode && fragment.Contains("data-expense-period") && !fragment.Contains("<html"), "AJAX refresh returns only the updated management fragment");
    Check(await db.UserActivityLog.AnyAsync(x => x.ActionName == "GiderKuraliDuzenle") && await db.UserActivityLog.AnyAsync(x => x.ActionName == "GiderKuraliSil") && await db.UserActivityLog.AnyAsync(x => x.ActionName == "GiderGrubuSil"), "Updates and deletes retain audit records");
    if (args.Contains("--preview"))
    {
        Console.WriteLine("PREVIEW " + address + "/fixture");
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(20));
        try { await app.WaitForShutdownAsync(timeout.Token); } catch (OperationCanceledException) { }
    }
    await app.StopAsync();
}
finally { SqlConnection.ClearAllPools(); await db.Database.EnsureDeletedAsync(); Console.WriteLine("Removed isolated test database " + database); }

static async Task<string> Render(HttpContext http, object model)
{
    http.SetEndpoint(new Endpoint(_ => Task.CompletedTask, new EndpointMetadataCollection(), "Fixture"));
    var route = new RouteData(); route.Values["controller"] = "SatisKarlilikGiderleri"; route.Values["action"] = "Index";
    var action = new ActionContext(http, route, new ActionDescriptor(), new ModelStateDictionary());
    var view = http.RequestServices.GetRequiredService<IRazorViewEngine>().GetView(null, "/Views/SatisKarlilikGiderleri/Index.cshtml", false);
    using var writer = new StringWriter();
    await view.View.RenderAsync(new ViewContext(action, view.View, new ViewDataDictionary(new EmptyModelMetadataProvider(), action.ModelState) { Model = model }, new TempDataDictionary(http, new MemoryTempData()), writer, new HtmlHelperOptions()));
    return writer.ToString();
}
sealed class EditContext(DbContextOptions<ApplicationDbContext> options) : ApplicationDbContext(options)
{
    protected override void OnModelCreating(ModelBuilder b)
    {
        var keep = new[] { typeof(RptAccountingExpenseGroup), typeof(RptAccountingExpenseRule), typeof(UserActivityLog) };
        foreach (var t in b.Model.GetEntityTypes().Select(x => x.ClrType).Where(x => !keep.Contains(x)).ToList()) b.Ignore(t);
        foreach (var t in keep) { b.Entity(t).HasBaseType((Type?)null); b.Entity(t).ToTable(t.Name); b.Entity(t).HasKey(t == typeof(UserActivityLog) ? "Id" : "ID"); }
    }
}
sealed class FakeExpenses(ApplicationDbContext db) : IAccountingExpenseService
{
    public async Task<AccountingExpenseSummaryVM> GetSummaryAsync(DateTime start, DateTime end, CancellationToken ct)
    {
        var result = new AccountingExpenseSummaryVM { StartDate = start, EndDate = end, MovementCount = 2 };
        var rules = await db.RptAccountingExpenseRules.AsNoTracking().Where(x => x.IsDelete != true).ToListAsync(ct);
        var groups = await db.RptAccountingExpenseGroups.AsNoTracking().Where(x => x.IsDelete != true).ToDictionaryAsync(x => x.ID, ct);
        for (var i = 0; i < 2; i++)
        {
            var code = "730.10." + (10000 + i * 100);
            var rule = rules.FirstOrDefault(x => x.AccountCode == code && x.ValidFrom <= end && (x.ValidTo == null || x.ValidTo >= start));
            result.Accounts.Add(new() { AccountCode = code, AccountName = "FABRİKA PERSONEL ÜCRETİ " + i.ToString("D2"), CanMap = true, Debit = 100, IncludedAmount = 100, Classification = rule != null && groups.TryGetValue(rule.ExpenseGroupId, out var group) ? group.Name : "Sınıflandırılmadı" });
        }
        return result;
    }
    public Task<AccountingExpenseMovementsVM> GetMovementsAsync(string code, DateTime start, DateTime end, int page, CancellationToken ct) => throw new NotSupportedException();
}
sealed class FixtureAuth(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var claims = new List<Claim> { new(ClaimTypes.Name, "fixture-user") };
        if (Request.Headers.ContainsKey("X-Fixture-Reader")) claims.Add(new("Rapor", "MuhasebeGiderleri")); else claims.Add(new(ClaimTypes.Role, "Admin"));
        return Task.FromResult(AuthenticateResult.Success(new(new ClaimsPrincipal(new ClaimsIdentity(claims, Scheme.Name)), Scheme.Name)));
    }
}
sealed class MemoryTempData : ITempDataProvider
{
    public IDictionary<string,object> LoadTempData(HttpContext context) => new Dictionary<string,object>();
    public void SaveTempData(HttpContext context, IDictionary<string,object> values) { }
}
