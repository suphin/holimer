using System.Reflection;
using System.Security.Claims;
using Ekomers.Web.Controllers;
using Ekomers.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.Routing;

static class StockCountClosureTests
{
    static void Check(bool ok,string label){if(!ok)throw new Exception("FAIL "+label);Console.WriteLine("PASS "+label);}
    public static async Task Run()
    {
        Check(!ProductionStockCountAvailability.IsEnabled,"Warehouse counting remains suspended");
        var actions=typeof(ProductionStockCountController).GetMethods(BindingFlags.Public|BindingFlags.Instance|BindingFlags.DeclaredOnly)
            .Where(x=>x.GetCustomAttributes<HttpMethodAttribute>().Any()).ToList();
        Check(actions.Any(x=>x.Name=="Save")&&actions.Any(x=>x.Name=="AddItem")&&actions.Any(x=>x.Name=="RefreshSnapshots"),"Closure covers stock posting and draft mutation endpoints");
        foreach(var role in new[]{"Admin","Uretim"})
        foreach(var method in actions)
        foreach(var verb in method.GetCustomAttributes<HttpMethodAttribute>().SelectMany(x=>x.HttpMethods))
        {
            var http=new DefaultHttpContext{User=new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name,"closure-fixture"),new Claim(ClaimTypes.Role,role)],"Fixture"))};
            http.Request.Method=verb;
            var descriptor=new ControllerActionDescriptor { ControllerTypeInfo=typeof(ProductionStockCountController).GetTypeInfo(), MethodInfo=method };descriptor.RouteValues["controller"]="ProductionStockCount";descriptor.RouteValues["action"]=method.Name;
            var action=new ActionContext(http,new RouteData(),descriptor,new ModelStateDictionary());
            // No DbContext: even Index must stop before creating a draft or querying stock.
            var controller=new ProductionStockCountController(null!){ControllerContext=new ControllerContext(action)};
            var context=new ActionExecutingContext(action,new List<IFilterMetadata>(),new Dictionary<string,object?>(),controller);
            var reached=false;
            await controller.OnActionExecutionAsync(context,()=>{reached=true;throw new Exception("Disabled action was invoked");});
            var isIndex=verb=="GET"&&method.Name=="Index";
            Check(!reached&&(isIndex?context.Result is ViewResult{ViewName:"Closed",StatusCode:503}:context.Result is JsonResult{StatusCode:409}),$"{role}: {verb} {method.Name} blocked before any database access");
        }
    }
}
