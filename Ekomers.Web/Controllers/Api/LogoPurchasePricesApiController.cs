using Ekomers.Models.ViewModels.Api;
using Ekomers.Web.Filters;
using Ekomers.Web.Infrastructure.Auth;
using Ekomers.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;

namespace Ekomers.Web.Controllers.Api;

[ApiController]
[Route("api/v1/logo-purchase-prices")]
[Authorize(AuthenticationSchemes = ApiTokenDefaults.AuthenticationScheme, Policy = ApiTokenDefaults.LogoPurchasePricesReadPolicy)]
[ServiceFilter(typeof(ApiRequestAuditFilter))]
public sealed class LogoPurchasePricesApiController(
    LogoPurchasePriceReadService service,
    ILogger<LogoPurchasePricesApiController> logger) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(ApiPagedResponse<LogoPurchasePriceApiVM>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<ApiPagedResponse<LogoPurchasePriceApiVM>>> GetPrices(
        string? materialCode = null,
        DateOnly? startDate = null,
        DateOnly? endDate = null,
        int page = 1,
        int pageSize = 100,
        CancellationToken ct = default)
    {
        materialCode = string.IsNullOrWhiteSpace(materialCode) ? null : materialCode.Trim();
        if (materialCode is { Length: > 100 } || (materialCode != null && !materialCode.StartsWith('1')))
            return BadRequest(new { error = "Malzeme kodu 1 ile başlamalı ve en fazla 100 karakter olmalıdır." });
        if (startDate?.Year < 1753 || endDate?.Year < 1753 || startDate > endDate)
            return BadRequest(new { error = "Tarih aralığını 1753 veya sonrası için başlangıç ve bitiş sırasına göre giriniz." });
        if (page < 1 || pageSize is < 1 or > 200)
            return BadRequest(new { error = "Sayfa en az 1, sayfa büyüklüğü 1 ile 200 arasında olmalıdır." });

        try
        {
            return Ok(await service.GetPricesAsync(materialCode, startDate, endDate, page, pageSize, ct));
        }
        catch (SqlException ex)
        {
            logger.LogError(ex, "Logo firma 104 satınalma fiyatları okunamadı.");
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = "Logo satınalma fiyatları şu anda okunamıyor." });
        }
    }
}
