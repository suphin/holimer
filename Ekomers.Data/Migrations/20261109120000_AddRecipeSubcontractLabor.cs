using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Ekomers.Data.Migrations;

[DbContext(typeof(ApplicationDbContext))]
[Migration("20261109120000_AddRecipeSubcontractLabor")]
public sealed class AddRecipeSubcontractLabor : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<decimal>(
            "SubcontractLaborUnitCost", "PrdRecipeCostScenarioLine", type: "decimal(18,6)",
            precision: 18, scale: 6, nullable: true);

        migrationBuilder.CreateTable(
            name: "PrdRecipeLaborRate",
            columns: table => new
            {
                ID = table.Column<int>(nullable: false).Annotation("SqlServer:Identity", "1, 1"),
                RecipeId = table.Column<int>(nullable: false),
                UnitId = table.Column<int>(nullable: false),
                UnitCostTry = table.Column<decimal>(type: "decimal(18,6)", precision: 18, scale: 6, nullable: false),
                EffectiveAt = table.Column<DateTime>(nullable: false),
                CreatedBy = table.Column<string>(maxLength: 256, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_PrdRecipeLaborRate", x => x.ID);
                table.ForeignKey("FK_PrdRecipeLaborRate_PrdRecipe_RecipeId", x => x.RecipeId, "PrdRecipe", "ID", onDelete: ReferentialAction.Restrict);
                table.ForeignKey("FK_PrdRecipeLaborRate_PrdUnit_UnitId", x => x.UnitId, "PrdUnit", "ID", onDelete: ReferentialAction.Restrict);
            });
        migrationBuilder.CreateIndex("IX_PrdRecipeLaborRate_UnitId", "PrdRecipeLaborRate", "UnitId");
        migrationBuilder.CreateIndex("IX_PrdRecipeLaborRate_RecipeId_UnitId_EffectiveAt", "PrdRecipeLaborRate", new[] { "RecipeId", "UnitId", "EffectiveAt" });
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable("PrdRecipeLaborRate");
        migrationBuilder.DropColumn("SubcontractLaborUnitCost", "PrdRecipeCostScenarioLine");
    }
}
