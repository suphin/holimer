using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Ekomers.Data.Migrations;

[DbContext(typeof(ApplicationDbContext))]
[Migration("20261106121000_AddManualProductionRecipe")]
public sealed class AddManualProductionRecipe : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>("RecipeId", "RptManualProduction", nullable: true);
        migrationBuilder.AddColumn<string>("RecipeLabel", "RptManualProduction", maxLength: 450, nullable: true);
        migrationBuilder.CreateIndex("IX_RptManualProduction_RecipeId", "RptManualProduction", "RecipeId");
        migrationBuilder.AddForeignKey("FK_RptManualProduction_PrdRecipe_RecipeId", "RptManualProduction", "RecipeId", "PrdRecipe", principalColumn: "ID", onDelete: ReferentialAction.Restrict);
    }
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey("FK_RptManualProduction_PrdRecipe_RecipeId", "RptManualProduction");
        migrationBuilder.DropIndex("IX_RptManualProduction_RecipeId", "RptManualProduction");
        migrationBuilder.DropColumn("RecipeId", "RptManualProduction");
        migrationBuilder.DropColumn("RecipeLabel", "RptManualProduction");
    }
}
