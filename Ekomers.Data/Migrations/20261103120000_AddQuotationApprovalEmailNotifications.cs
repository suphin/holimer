using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Ekomers.Data.Migrations;

[DbContext(typeof(ApplicationDbContext))]
[Migration("20261103120000_AddQuotationApprovalEmailNotifications")]
public sealed class AddQuotationApprovalEmailNotifications : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "PurQuotationApprovalEmailSettings",
            columns: table => new
            {
                ID = table.Column<int>(nullable: false),
                IsEnabled = table.Column<bool>(nullable: false),
                Recipients = table.Column<string>(maxLength: 4000, nullable: false)
            },
            constraints: table => table.PrimaryKey("PK_PurQuotationApprovalEmailSettings", x => x.ID));

        migrationBuilder.CreateTable(
            name: "PurQuotationApprovalEmail",
            columns: table => new
            {
                ID = table.Column<int>(nullable: false).Annotation("SqlServer:Identity", "1, 1"),
                QuotationId = table.Column<int>(nullable: false),
                Recipient = table.Column<string>(maxLength: 254, nullable: false),
                Subject = table.Column<string>(maxLength: 250, nullable: false),
                Body = table.Column<string>(nullable: false),
                CreatedAtUtc = table.Column<DateTime>(nullable: false),
                NextAttemptAtUtc = table.Column<DateTime>(nullable: true),
                SentAtUtc = table.Column<DateTime>(nullable: true),
                FailedAttempts = table.Column<int>(nullable: false),
                ClaimToken = table.Column<Guid>(nullable: true)
            },
            constraints: table => table.PrimaryKey("PK_PurQuotationApprovalEmail", x => x.ID));

        migrationBuilder.CreateIndex(
            name: "IX_PurQuotationApprovalEmail_NextAttemptAtUtc_ID",
            table: "PurQuotationApprovalEmail",
            columns: new[] { "NextAttemptAtUtc", "ID" });

        migrationBuilder.InsertData(
            table: "PurQuotationApprovalEmailSettings",
            columns: new[] { "ID", "IsEnabled", "Recipients" },
            columnTypes: new[] { "int", "bit", "nvarchar(4000)" },
            values: new object[] { 1, false, string.Empty });
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable("PurQuotationApprovalEmail");
        migrationBuilder.DropTable("PurQuotationApprovalEmailSettings");
    }
}
