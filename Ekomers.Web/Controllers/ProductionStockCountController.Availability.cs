using Ekomers.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Ekomers.Web.Controllers;

public sealed partial class ProductionStockCountController
{
    public override Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        // Apply to every action, including old tabs, correction links and Admin requests,
        // before an action can create a draft or change stock.
        if (!ProductionStockCountAvailability.IsEnabled)
        {
            ViewBag.Modul = "YeniUretim";
            context.Result = HttpMethods.IsGet(context.HttpContext.Request.Method) &&
                string.Equals(context.ActionDescriptor.RouteValues["action"], nameof(Index), StringComparison.OrdinalIgnoreCase)
                ? new ViewResult { ViewName = "Closed", ViewData = ViewData, StatusCode = StatusCodes.Status503ServiceUnavailable }
                : new JsonResult(new { success = false, message = ProductionStockCountAvailability.Message })
                    { StatusCode = StatusCodes.Status409Conflict };
            return Task.CompletedTask;
        }
        return base.OnActionExecutionAsync(context, next);
    }
}
