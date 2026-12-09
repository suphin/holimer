using System.Net;
using System.Security.Claims;
using System.Text.RegularExpressions;
using Ekomers.Data;
using Ekomers.Models.ViewModels.Purchasing;
using Ekomers.Web.Controllers;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.Razor;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
static class Preview {
public static async Task Run(ApplicationDbContext db,Func<decimal,Task<Fixture>> create,Func<ITempDataDictionary?,bool,SatinalmaYonetimiController> make,Fixture blocked,SatinalmaYonetimiController comparisonController,ViewResult comparison,SatinalmaYonetimiController approvalController,ViewResult approval,bool serve){
var repository=new DirectoryInfo(Directory.GetCurrentDirectory());while(repository!=null&&!Directory.Exists(Path.Combine(repository.FullName,"Ekomers.Web","wwwroot")))repository=repository.Parent;
var webRoot=Path.Combine(repository?.FullName??throw new Exception("Repository root not found"),"Ekomers.Web");
var builder=WebApplication.CreateBuilder();builder.Logging.ClearProviders();builder.Logging.AddConsole().SetMinimumLevel(LogLevel.Warning);builder.WebHost.UseUrls("http://127.0.0.1:0");
builder.Services.AddControllersWithViews().AddApplicationPart(typeof(SatinalmaYonetimiController).Assembly);builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
await using var app=builder.Build();app.UseStaticFiles(new StaticFileOptions{FileProvider=new PhysicalFileProvider(Path.Combine(webRoot,"wwwroot"))});
app.Use(async(http,next)=>{http.User=new ClaimsPrincipal(new ClaimsIdentity(new[]{new Claim(ClaimTypes.Name,"test.approver"),new Claim("Authorize","TeklifKabul")},"fixture"));await next();});
async Task<string> Render(HttpContext http,SatinalmaYonetimiController c,ViewResult result,string viewName){
var route=new RouteData();route.Values["controller"]="SatinalmaYonetimi";route.Values["action"]=viewName;
var action=new ActionContext(http,route,new ActionDescriptor(),c.ModelState);
var found=http.RequestServices.GetRequiredService<IRazorViewEngine>().GetView(null,"/Views/SatinalmaYonetimi/"+viewName+".cshtml",false);if(!found.Success)throw new Exception("Compiled view not found");
var data=new ViewDataDictionary(new EmptyModelMetadataProvider(),c.ModelState){Model=result.Model};foreach(var pair in c.ViewData)data[pair.Key]=pair.Value;
using var writer=new StringWriter();await found.View.RenderAsync(new ViewContext(action,found.View,data,c.TempData,writer,new HtmlHelperOptions()));return writer.ToString();
}
using(var scope=app.Services.CreateScope()){
var http=new DefaultHttpContext{RequestServices=scope.ServiceProvider};http.SetEndpoint(new Endpoint(_=>Task.CompletedTask,new EndpointMetadataCollection(),"Fixture"));http.Request.Scheme="http";http.Request.Host=new HostString("localhost");http.User=comparisonController.User;
var html=await Render(http,comparisonController,comparison,"TeklifKarsilastir");
if(!html.Contains("role=\"alert\"")||!WebUtility.HtmlDecode(html).Contains("işaretleyiniz")||!html.Contains("value=\"0,5\""))throw new Exception("Comparison feedback or restored quantity missing");
var checkbox=Regex.Match(html,"<input[^>]*name=\"AcceptExcessQuantity\"[^>]*>").Value;
if(checkbox.Length==0||checkbox.Contains("checked"))throw new Exception("Excess consent must default unchecked");
Console.WriteLine("PASS Compiled comparison view displays error, preserves 0,5 and defaults excess consent unchecked");
var approvalHtml=await Render(http,approvalController,approval,"TeklifOnay");
if(!approvalHtml.Contains("role=\"alert\"")||!approvalHtml.Contains("value=\"0,51\"")||!Regex.Match(approvalHtml,"<input[^>]*name=\"AcceptExcessQuantity\"[^>]*>").Value.Contains("checked"))throw new Exception("Approval page feedback/consent restoration missing");
Console.WriteLine("PASS Compiled approval view displays errors and preserves previously submitted excess consent");
}

var fixture=await create(0);
var css=Regex.Match(File.ReadAllText(Path.Combine(webRoot,"Views","SatinalmaYonetimi","TeklifKarsilastir.cshtml")),"<style>(.*?)</style>",RegexOptions.Singleline).Groups[1].Value.Replace("@@media","@media");
async Task<IResult> Page(HttpContext http,bool approvalPage){
var temp=http.RequestServices.GetRequiredService<ITempDataDictionaryFactory>().GetTempData(http);var c=make(temp,true);c.ControllerContext=new ControllerContext{HttpContext=http,RouteData=new RouteData(),ActionDescriptor=new Microsoft.AspNetCore.Mvc.Controllers.ControllerActionDescriptor()};
var result=(ViewResult)(approvalPage?await c.TeklifOnay(fixture.Quote.ID,default):await c.TeklifKarsilastir(fixture.Request.ID,default));
var html=await Render(http,c,result,approvalPage?"TeklifOnay":"TeklifKarsilastir");temp.Save();
return Results.Content("<!doctype html><html lang='tr'><head><meta charset='utf-8'><title>TEST · Fazla miktar onayı</title><link rel='stylesheet' href='/assets1/plugins/global/plugins.bundle.css'><link rel='stylesheet' href='/assets1/css/style.bundle.css'><style>"+css+"</style></head><body style='padding:20px;background:#f4f8f6'><div class='alert alert-warning'>İZOLE TEST · Canlı kayıtlarla bağlantısı yok. E-posta gönderilmez.</div>"+html+"<p><a href='/fixture-state'>Test kayıtlarını göster</a> · <a href='/fixture-stop'>İzole testi durdur</a></p></body></html>","text/html; charset=utf-8");
}
app.MapGet("/SatinalmaYonetimi/TeklifKarsilastir",(Delegate)new Func<HttpContext,Task<IResult>>(h=>Page(h,false)));app.MapGet("/SatinalmaYonetimi/TeklifOnay/{id:int}",(Delegate)new Func<HttpContext,Task<IResult>>(h=>Page(h,true)));
app.MapPost("/SatinalmaYonetimi/TeklifSatirKarari",(Delegate)new Func<HttpContext,Task<IResult>>(async http=>{
var f=await http.Request.ReadFormAsync();var temp=http.RequestServices.GetRequiredService<ITempDataDictionaryFactory>().GetTempData(http);var c=make(temp,true);c.ControllerContext=new ControllerContext{HttpContext=http,RouteData=new RouteData(),ActionDescriptor=new Microsoft.AspNetCore.Mvc.Controllers.ControllerActionDescriptor()};
var input=new QuotationLineDecisionVM{QuotationId=int.Parse(f["QuotationId"]!),LineId=int.Parse(f["LineId"]!),RequestId=int.TryParse(f["RequestId"],out var rid)?rid:0,ReturnToComparison=f["ReturnToComparison"]=="true",Decision=Enum.Parse<Ekomers.Models.Enums.PurQuotationApprovalAction>(f["Decision"]!),ApprovedQuantityInput=f["ApprovedQuantityInput"]!,AcceptExcessQuantity=f["AcceptExcessQuantity"]=="true",Note=f["Note"]};
var result=await c.TeklifSatirKarari(input,http.RequestAborted);temp.Save();
return result is RedirectToActionResult r?Results.Redirect(r.ActionName=="TeklifKarsilastir"?"/SatinalmaYonetimi/TeklifKarsilastir?requestId="+fixture.Request.ID:"/SatinalmaYonetimi/TeklifOnay/"+fixture.Quote.ID):Results.StatusCode(403);
}));
app.MapGet("/fixture-state",async()=>Results.Json(new{Orders=await db.PurPurchaseOrderLines.Where(x=>x.PurchaseRequestLineId==fixture.RequestLine.ID).Select(x=>new{x.OrderedQuantity,x.NetTotal,x.TaxTotal,x.GrandTotal}).ToListAsync(),RequestApproved=await db.PurPurchaseRequestLines.Where(x=>x.ID==fixture.RequestLine.ID).Select(x=>x.ApprovedQuantity).SingleAsync(),History=await db.PurQuotationApprovalHistories.Where(x=>x.SupplierQuotationLineId==fixture.Line.ID).Select(x=>new{x.Note,x.ActionUserId,x.ApprovedQuantity}).ToListAsync()}));
app.MapGet("/fixture-stop",(IHostApplicationLifetime life)=>{life.StopApplication();return "Isolated preview stopped.";});app.MapDefaultControllerRoute();await app.StartAsync();
Console.WriteLine("PREVIEW "+app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single()+"/SatinalmaYonetimi/TeklifKarsilastir?requestId="+fixture.Request.ID);
using var client=new HttpClient(new HttpClientHandler{CookieContainer=new CookieContainer()}){BaseAddress=new Uri(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single())};
var getResponse=await client.GetAsync("/SatinalmaYonetimi/TeklifKarsilastir");getResponse.EnsureSuccessStatusCode();
var fields=new Dictionary<string,string>{{"QuotationId",fixture.Quote.ID.ToString()},{"LineId",fixture.Line.ID.ToString()},{"RequestId",fixture.Request.ID.ToString()},{"ReturnToComparison","true"},{"Decision","Approved"},{"ApprovedQuantityInput","0,5"}};
var response=await client.PostAsync("/SatinalmaYonetimi/TeklifSatirKarari",new FormUrlEncodedContent(fields));
if(!response.IsSuccessStatusCode)throw new Exception("Preview POST failed: "+response.StatusCode+" "+await response.Content.ReadAsStringAsync());
var feedback=WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());if(!feedback.Contains("işaretleyiniz")||!feedback.Contains("value=\"0,5\""))throw new Exception("HTTP redirect did not preserve feedback/input");
fields["AcceptExcessQuantity"]="true";response=await client.PostAsync("/SatinalmaYonetimi/TeklifSatirKarari",new FormUrlEncodedContent(fields));response.EnsureSuccessStatusCode();
var state=await client.GetStringAsync("/fixture-state");if(!state.Contains("0.49")&&!state.Contains("0,49"))throw new Exception("HTTP approval audit missing: "+state);
Console.WriteLine("PASS HTTP post/redirect preserves feedback and explicit consent creates the audited order");
if(!serve){await app.StopAsync();return;}
using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(15));try{await app.WaitForShutdownAsync(timeout.Token);}catch(OperationCanceledException){}await app.StopAsync();
}
}
