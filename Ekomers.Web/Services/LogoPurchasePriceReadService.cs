using System.Globalization;
using Dapper;
using Ekomers.Common.Services;
using Ekomers.Models.ViewModels.Api;
using Microsoft.Data.SqlClient;

namespace Ekomers.Web.Services;

public sealed class LogoPurchasePriceReadService(IConfiguration configuration)
{
    private const int FirmNumber = 104;

    public async Task<ApiPagedResponse<LogoPurchasePriceApiVM>> GetPricesAsync(
        string? materialCode,
        DateOnly? startDate,
        DateOnly? endDate,
        int page,
        int pageSize,
        CancellationToken ct)
    {
        var encrypted = configuration.GetConnectionString("LogoConnection");
        if (string.IsNullOrWhiteSpace(encrypted))
            throw new InvalidOperationException("LogoConnection bağlantı bilgisi bulunamadı.");

        var settings = new SqlConnectionStringBuilder(CryptoHelper.Decrypt(encrypted))
        {
            ApplicationIntent = ApplicationIntent.ReadOnly
        };
        await using var connection = new SqlConnection(settings.ConnectionString);
        await connection.OpenAsync(ct);

        var start = startDate?.ToDateTime(TimeOnly.MinValue);
        var endExclusive = endDate < DateOnly.MaxValue
            ? endDate?.AddDays(1).ToDateTime(TimeOnly.MinValue)
            : null;
        var periods = (await connection.QueryAsync<int>(new CommandDefinition("""
            SELECT DISTINCT CONVERT(int, NR)
            FROM dbo.L_CAPIPERIOD
            WHERE FIRMNR = @FirmNumber AND NR BETWEEN 1 AND 99
              AND (@StartDate IS NULL OR ENDDATE >= @StartDate)
              AND (@EndExclusive IS NULL OR BEGDATE < @EndExclusive)
            """, new { FirmNumber, StartDate = start, EndExclusive = endExclusive },
            commandTimeout: 20, cancellationToken: ct))).ToArray();

        var response = new ApiPagedResponse<LogoPurchasePriceApiVM> { Page = page, PageSize = pageSize };
        if (periods.Length == 0)
            return response;

        // Only period numbers from Logo metadata can become part of a table name.
        var sources = string.Join("\nUNION ALL\n", periods.Select(PeriodQuery));
        var sql = $"""
            WITH PurchaseLines AS ({sources})
            SELECT COUNT(*) FROM PurchaseLines;

            WITH PurchaseLines AS ({sources})
            SELECT @FirmNumber AS FirmNumber, p.PeriodNumber, p.InvoiceRef, p.InvoiceLineRef,
                p.InvoiceNumber, p.DocumentNumber, p.InvoiceDate, p.MaterialCode, p.MaterialName,
                u.CODE AS UnitCode, p.Quantity, c.CODE AS SupplierCode, c.DEFINITION_ AS SupplierName,
                p.NetLineAmountTry,
                CONVERT(decimal(24, 8), p.NetLineAmountTry / NULLIF(p.Quantity, 0)) AS NetUnitPriceTry
            FROM PurchaseLines p
            LEFT JOIN dbo.LG_104_UNITSETL u ON u.LOGICALREF = p.UnitRef
            LEFT JOIN dbo.LG_104_CLCARD c ON c.LOGICALREF = p.SupplierRef
            ORDER BY p.InvoiceDate DESC, p.PeriodNumber DESC, p.InvoiceRef DESC, p.InvoiceLineRef DESC
            OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY;
            """;

        using var results = await connection.QueryMultipleAsync(new CommandDefinition(sql, new
        {
            FirmNumber,
            MaterialCode = new DbString { Value = materialCode, IsAnsi = true, Length = 100 },
            StartDate = start,
            EndExclusive = endExclusive,
            Offset = (page - 1L) * pageSize,
            PageSize = pageSize
        }, commandTimeout: 30, cancellationToken: ct));

        response.TotalCount = await results.ReadSingleAsync<int>();
        response.TotalPages = (int)Math.Ceiling(response.TotalCount / (double)pageSize);
        response.Data = (await results.ReadAsync<LogoPurchasePriceApiVM>()).AsList();
        return response;
    }

    private static string PeriodQuery(int period)
    {
        var periodCode = period.ToString("00", CultureInfo.InvariantCulture);
        return $"""
            SELECT {periodCode} AS PeriodNumber, i.LOGICALREF AS InvoiceRef, s.LOGICALREF AS InvoiceLineRef,
                i.FICHENO AS InvoiceNumber, i.DOCODE AS DocumentNumber, CONVERT(date, i.DATE_) AS InvoiceDate,
                m.CODE AS MaterialCode, m.NAME AS MaterialName, s.UOMREF AS UnitRef, i.CLIENTREF AS SupplierRef,
                CONVERT(decimal(24, 8), s.AMOUNT) AS Quantity,
                CONVERT(decimal(24, 8), s.VATMATRAH) AS NetLineAmountTry
            FROM dbo.LG_104_{periodCode}_INVOICE i
            JOIN dbo.LG_104_{periodCode}_STLINE s ON s.INVOICEREF = i.LOGICALREF
            JOIN dbo.LG_104_ITEMS m ON m.LOGICALREF = s.STOCKREF
            WHERE i.TRCODE = 1 AND i.CANCELLED = 0 AND s.TRCODE = 1 AND s.CANCELLED = 0
              AND s.LINETYPE = 0 AND s.GLOBTRANS = 0 AND s.AMOUNT > 0
              AND m.CODE LIKE '1%' AND (@MaterialCode IS NULL OR m.CODE = @MaterialCode)
              AND (@StartDate IS NULL OR i.DATE_ >= @StartDate)
              AND (@EndExclusive IS NULL OR i.DATE_ < @EndExclusive)
            """;
    }
}
