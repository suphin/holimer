using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Ekomers.Data.Migrations;

[DbContext(typeof(ApplicationDbContext))]
[Migration("20261103121000_AddPurchaseRequestSubmissionNotifications")]
public sealed class AddPurchaseRequestSubmissionNotifications : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AlterColumn<int>(
            name: "QuotationId", table: "PurQuotationApprovalEmail", nullable: true,
            oldClrType: typeof(int), oldType: "int");
        migrationBuilder.AddColumn<int>(
            name: "PurchaseRequestId", table: "PurQuotationApprovalEmail", nullable: true);
        migrationBuilder.InsertData(
            table: "PurQuotationApprovalEmailSettings",
            columns: new[] { "ID", "IsEnabled", "Recipients" },
            columnTypes: new[] { "int", "bit", "nvarchar(4000)" },
            values: new object[] { 2, false, string.Empty });
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("DELETE FROM [PurQuotationApprovalEmail] WHERE [PurchaseRequestId] IS NOT NULL");
        migrationBuilder.DropColumn("PurchaseRequestId", "PurQuotationApprovalEmail");
        migrationBuilder.AlterColumn<int>(
            name: "QuotationId", table: "PurQuotationApprovalEmail", nullable: false,
            oldClrType: typeof(int), oldType: "int", oldNullable: true);
        migrationBuilder.DeleteData(
            table: "PurQuotationApprovalEmailSettings", keyColumn: "ID", keyColumnType: "int", keyValue: 2);
    }
}
