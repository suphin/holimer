using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using Ekomers.Data;
using Ekomers.Models.Entity.Production;
using Ekomers.Models.Entity.Purchasing;
using Ekomers.Models.Enums;
using Ekomers.Models.ViewModels.Purchasing;
using Ekomers.Web.Controllers;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

static void Check(bool condition,string message){if(!condition)throw new Exception("FAIL "+message);Console.WriteLine("PASS "+message);}
CultureInfo.CurrentCulture=CultureInfo.GetCultureInfo("tr-TR");CultureInfo.CurrentUICulture=CultureInfo.CurrentCulture;
var database="CodexQuotationExcess_"+Guid.NewGuid().ToString("N");
var connection=new SqlConnectionStringBuilder{DataSource=@"(localdb)\MSSQLLocalDB",InitialCatalog=database,IntegratedSecurity=true,TrustServerCertificate=true};
await using var db=new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlServer(connection.ConnectionString).Options);
try{
await db.Database.EnsureCreatedAsync();
var unit=new PrdUnit{Code="KG",Name="Kilogram",IsActive=true,IsDelete=false};
var supplier=new PurSupplier{Code="320.03",Name="SELEN BİOKİMYA SAN VE TİC LTD ŞTİ",IsActive=true,IsDelete=false};
db.AddRange(unit,supplier);await db.SaveChangesAsync();
var material=new PrdMaterial{Code="150HM.01.01.004",Name="VİTAMİN B12 (METHYLCOBALAMİNE) PURE",UnitId=unit.ID,IsActive=true,IsDelete=false};
db.Add(material);var emailSettings=await db.PurQuotationApprovalEmailSettings.SingleAsync(x=>x.ID==1);emailSettings.IsEnabled=true;emailSettings.Recipients="approval@example.invalid";await db.SaveChangesAsync();
var counter=0;
async Task<Fixture> Create(decimal prior=0){
var n=++counter;
var request=new PurPurchaseRequest{RequestNumber="ST-TEST-"+n,RequestDate=DateTime.Today,Status=PurPurchaseRequestStatus.InQuotation,RequestedUserId="requester",IsActive=true,IsDelete=false};db.Add(request);await db.SaveChangesAsync();
var requestLine=new PurPurchaseRequestLine{PurchaseRequestId=request.ID,Sequence=1,MaterialId=material.ID,UnitId=unit.ID,RequestedQuantity=.01m,ApprovedQuantity=.01m,Status=PurPurchaseRequestLineStatus.InQuotation,IsActive=true,IsDelete=false};db.Add(requestLine);await db.SaveChangesAsync();
PurSupplierQuotation Quote(string suffix)=>new(){QuotationNumber="TF-TEST-"+n+suffix,PurchaseRequestId=request.ID,SupplierId=supplier.ID,QuotationDate=DateTime.Today,Status=PurSupplierQuotationStatus.PendingApproval,CurrencyCode="USD",ExchangeRate=50.8592m,ExchangeRateDate=DateTime.Today,ExchangeRateSource="TCMB",IsActive=true,IsDelete=false};
var quote=Quote("-SELEN");var alternateQuote=Quote("-ALTERNATIVE");db.AddRange(quote,alternateQuote);await db.SaveChangesAsync();
PurSupplierQuotationLine Line(PurSupplierQuotation q)=>new(){SupplierQuotationId=q.ID,PurchaseRequestLineId=requestLine.ID,Sequence=1,MaterialId=material.ID,UnitId=unit.ID,OfferedQuantity=.5m,UnitPrice=2350,NetUnitPrice=2350,VatRate=20,NetTotal=1175,TaxTotal=235,GrandTotal=1410,Status=PurSupplierQuotationLineStatus.PendingApproval,IsActive=true,IsDelete=false};
var line=Line(quote);var alternate=Line(alternateQuote);db.AddRange(line,alternate);await db.SaveChangesAsync();
if(prior>0){alternate.Status=PurSupplierQuotationLineStatus.Ordered;alternate.ApprovedQuantity=prior;
var order=new PurPurchaseOrder{OrderNumber="SS-PRIOR-"+n,SourceQuotationId=alternateQuote.ID,SupplierId=supplier.ID,OrderDate=DateTime.Today,IsActive=true,IsDelete=false};db.Add(order);await db.SaveChangesAsync();
db.Add(new PurPurchaseOrderLine{PurchaseOrderId=order.ID,PurchaseRequestLineId=requestLine.ID,SupplierQuotationLineId=alternate.ID,Sequence=1,MaterialId=material.ID,UnitId=unit.ID,OrderedQuantity=prior,Status=PurPurchaseOrderLineStatus.Open,IsActive=true,IsDelete=false});await db.SaveChangesAsync();}
db.ChangeTracker.Clear();return new(request,requestLine,quote,line,alternate);
}
SatinalmaYonetimiController Controller(ITempDataDictionary? data=null,bool authorized=true){var http=new DefaultHttpContext{User=new ClaimsPrincipal(new ClaimsIdentity(authorized?new[]{new Claim(ClaimTypes.Name,"test.approver"),new Claim("Authorize","TeklifKabul")}:new[]{new Claim(ClaimTypes.Name,"test.viewer")},"test"))};return new(db,null!,null!,null!,null!){ControllerContext=new(){HttpContext=http},TempData=data??new TempDataDictionary(http,new MemoryTempData())};}
QuotationLineDecisionVM Input(Fixture f,string quantity="0,5",bool accept=false)=>new(){QuotationId=f.Quote.ID,LineId=f.Line.ID,RequestId=f.Request.ID,ReturnToComparison=true,Decision=PurQuotationApprovalAction.Approved,ApprovedQuantityInput=quantity,AcceptExcessQuantity=accept,Note="Minimum sipariş miktarı"};
async Task Reject(Fixture f,QuotationLineDecisionVM input,string expected){var before=await db.PurPurchaseOrders.CountAsync();var history=await db.PurQuotationApprovalHistories.CountAsync();var mail=await db.PurQuotationApprovalEmails.CountAsync();var c=Controller();var result=await c.TeklifSatirKarari(input,default);Check(result is RedirectToActionResult r&&r.ActionName=="TeklifKarsilastir"&&c.TempData.Peek("error") is string error&&error.Contains(expected),"Rejected: "+expected);Check(await db.PurPurchaseOrders.CountAsync()==before&&await db.PurQuotationApprovalHistories.CountAsync()==history&&await db.PurQuotationApprovalEmails.CountAsync()==mail,"Rejected approval writes no order/history/email");db.ChangeTracker.Clear();}
var blocked=await Create();var c=Controller();await c.TeklifSatirKarari(Input(blocked),default);
Check(c.TempData.Peek("error") is string error&&error.Contains("işaretleyiniz"),"0.5 over 0.01 requires explicit excess consent");
Check(!await db.PurPurchaseOrders.AnyAsync(),"Unconfirmed excess approval writes no order");
var get=Controller(c.TempData);var comparison=(ViewResult)await get.TeklifKarsilastir(blocked.Request.ID,default);
var restored=(QuotationLineDecisionVM)get.ViewData["FailedQuotationDecision"]!;
Check(restored.ApprovedQuantityInput=="0,5"&&!restored.AcceptExcessQuantity&&restored.Note=="Minimum sipariş miktarı","Failed comparison input is restored after redirect");
await Reject(blocked,Input(blocked,"0,51",true),"teklif edilen");
foreach(var quantity in new[]{"0","-0,5","abc"})await Reject(blocked,Input(blocked,quantity,true),"teklif edilen");
var tooLong=Input(blocked,accept:true);tooLong.Note=new string('x',1000);await Reject(blocked,tooLong,"1000 karakter");
var forbidden=await Controller(authorized:false).TeklifSatirKarari(Input(blocked,accept:true),default);Check(forbidden is ForbidResult&&!await db.PurPurchaseOrders.AnyAsync(),"Explicit consent cannot bypass approval permission");
var approved=await Create();var approve=Controller();await approve.TeklifSatirKarari(Input(approved,accept:true),default);db.ChangeTracker.Clear();
var orderLine=await db.PurPurchaseOrderLines.SingleAsync(x=>x.SupplierQuotationLineId==approved.Line.ID);var orderHeader=await db.PurPurchaseOrders.SingleAsync(x=>x.ID==orderLine.PurchaseOrderId);
Check(orderLine.OrderedQuantity==.5m&&orderLine.NetTotal==1175&&orderLine.TaxTotal==235&&orderLine.GrandTotal==1410&&orderHeader.GrandTotal==1410&&orderHeader.ExchangeRate==50.8592m,"Explicit 0.5 kg approval creates correct USD order totals and historical exchange rate");
Check(await db.PurPurchaseRequestLines.Where(x=>x.ID==approved.RequestLine.ID).Select(x=>x.ApprovedQuantity).SingleAsync()==.01m,"Request approved quantity remains 0.01 kg");
var audit=await db.PurQuotationApprovalHistories.SingleAsync(x=>x.SupplierQuotationLineId==approved.Line.ID);var approvedLine=await db.PurSupplierQuotationLines.SingleAsync(x=>x.ID==approved.Line.ID);
Check(audit.ApprovedQuantity==.5m&&audit.ActionUserId=="test.approver"&&audit.Note!.Contains("fazla: 0,49 Kilogram")&&audit.Note.Contains("Minimum sipariş miktarı")&&approvedLine.ApprovalNote==audit.Note,"Audit preserves approver, original/remaining/extra quantities and user note");
Check(await db.PurSupplierQuotationLines.Where(x=>x.ID==approved.Alternative.ID).Select(x=>x.Status).SingleAsync()==PurSupplierQuotationLineStatus.NotSelected&&await db.PurPurchaseRequests.Where(x=>x.ID==approved.Request.ID).Select(x=>x.Status).SingleAsync()==PurPurchaseRequestStatus.Completed,"Other offers close and fulfilled request completes after intentional over-order");
var mailBody=await db.PurQuotationApprovalEmails.Where(x=>x.QuotationId==approved.Quote.ID).Select(x=>x.Body).SingleAsync();Check(mailBody.Contains("0,49")&&mailBody.Contains("test.approver"),"Existing notification outbox includes excess consent; no email sender is run");
await Reject(approved,Input(approved,accept:true),"Yalnızca onay bekleyen");
var normal=await Create();await Controller().TeklifSatirKarari(Input(normal,"0.01"),default);db.ChangeTracker.Clear();var normalLine=await db.PurPurchaseOrderLines.SingleAsync(x=>x.SupplierQuotationLineId==normal.Line.ID);Check(normalLine.OrderedQuantity==.01m&&normalLine.GrandTotal==28.2m,"Normal decimal-dot approval still succeeds without excess consent");
var partial=await Create(.004m);await Reject(partial,Input(partial,"0,01"),"işaretleyiniz");await Controller().TeklifSatirKarari(Input(partial,"0,01",true),default);db.ChangeTracker.Clear();Check((await db.PurQuotationApprovalHistories.SingleAsync(x=>x.SupplierQuotationLineId==partial.Line.ID)).Note!.Contains("fazla: 0,004 Kilogram"),"Prior active orders are deducted when excess quantity is audited");
var satisfied=await Create(.01m);await Reject(satisfied,Input(satisfied,accept:true),"kalan sipariş ihtiyacı yok");
var expired=await Create();await db.PurSupplierQuotations.Where(x=>x.ID==expired.Quote.ID).ExecuteUpdateAsync(x=>x.SetProperty(q=>q.ValidUntil,DateTime.Today.AddDays(-1)));await Reject(expired,Input(expired,accept:true),"Geçerlilik tarihi dolmuş");
var decision=await Create();var d=Input(decision,"0,51",true);d.ReturnToComparison=false;var decisionPost=Controller();await decisionPost.TeklifSatirKarari(d,default);var decisionGet=Controller(decisionPost.TempData);var approval=(ViewResult)await decisionGet.TeklifOnay(decision.Quote.ID,default);Check(((QuotationLineDecisionVM)decisionGet.ViewData["FailedQuotationDecision"]!).AcceptExcessQuantity,"Approval page restores explicit consent after a failed submit");
await Preview.Run(db,Create,Controller,blocked,get,comparison,decisionGet,approval,args.Contains("--preview"));
}finally{await db.Database.EnsureDeletedAsync();Console.WriteLine("Removed isolated database "+database);}
sealed record Fixture(PurPurchaseRequest Request,PurPurchaseRequestLine RequestLine,PurSupplierQuotation Quote,PurSupplierQuotationLine Line,PurSupplierQuotationLine Alternative);
sealed class MemoryTempData:ITempDataProvider{public IDictionary<string,object> LoadTempData(HttpContext c)=>new Dictionary<string,object>();public void SaveTempData(HttpContext c,IDictionary<string,object> data){}}
