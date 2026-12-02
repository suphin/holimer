using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Ekomers.Data.Migrations;

[DbContext(typeof(ApplicationDbContext))]
[Migration("20261106120000_AddManualProductionReports")]
public sealed class AddManualProductionReports : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable("RptManualProduction", columns: table => new {
            ID = table.Column<int>(nullable: false).Annotation("SqlServer:Identity", "1, 1"),
            PlannedDate = table.Column<DateTime>(type: "date", nullable: false),
            ProductionName = table.Column<string>(maxLength: 200, nullable: false),
            PlannedQuantity = table.Column<int>(nullable: false),
            ProducedDate = table.Column<DateTime>(type: "date", nullable: true),
            ActualQuantity = table.Column<int>(nullable: true),
            TotalCostExcludingVat = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
            Status = table.Column<int>(nullable: false),
            Responsible = table.Column<string>(maxLength: 150, nullable: true),
            Notes = table.Column<string>(maxLength: 2000, nullable: true),
            IsArchived = table.Column<bool>(nullable: false),
            CreatedAtUtc = table.Column<DateTime>(nullable: false),
            CreatedBy = table.Column<string>(maxLength: 256, nullable: false),
            UpdatedAtUtc = table.Column<DateTime>(nullable: false),
            UpdatedBy = table.Column<string>(maxLength: 256, nullable: false),
            Version = table.Column<byte[]>(rowVersion: true, nullable: false)
        }, constraints: table => table.PrimaryKey("PK_RptManualProduction", x => x.ID));
        migrationBuilder.CreateTable("RptManualProductionHistory", columns: table => new {
            ID = table.Column<int>(nullable: false).Annotation("SqlServer:Identity", "1, 1"),
            ProductionId = table.Column<int>(nullable: false),
            ChangedAtUtc = table.Column<DateTime>(nullable: false),
            ChangedBy = table.Column<string>(maxLength: 256, nullable: false),
            Action = table.Column<string>(maxLength: 30, nullable: false),
            BeforeJson = table.Column<string>(nullable: true),
            AfterJson = table.Column<string>(nullable: false)
        }, constraints: table => {
            table.PrimaryKey("PK_RptManualProductionHistory", x => x.ID);
            table.ForeignKey("FK_RptManualProductionHistory_RptManualProduction_ProductionId", x => x.ProductionId, "RptManualProduction", "ID", onDelete: ReferentialAction.Cascade);
        });
        migrationBuilder.CreateIndex("IX_RptManualProduction_IsArchived_PlannedDate", "RptManualProduction", new[] { "IsArchived", "PlannedDate" });
        migrationBuilder.CreateIndex("IX_RptManualProductionHistory_ProductionId_ChangedAtUtc", "RptManualProductionHistory", new[] { "ProductionId", "ChangedAtUtc" });
        migrationBuilder.Sql("""
            DECLARE @CategoryId int;
            SELECT TOP(1) @CategoryId=ID FROM AuthorizationCategory WHERE Ad=N'Raporlar' AND ISNULL(IsDelete,0)=0 ORDER BY ID;
            IF @CategoryId IS NULL
            BEGIN
                INSERT AuthorizationCategory(Ad,Aciklama,IsActive,IsDelete,CreateDate)
                VALUES(N'Raporlar',N'Rapor erişim yetkileri',1,0,GETDATE());
                SET @CategoryId=CONVERT(int,SCOPE_IDENTITY());
            END;
            MERGE Yetkilendirme AS target USING (VALUES
                (N'Üretim Takip Raporunu Görüntüleme',N'Manuel üretim planı ve gerçekleşme raporu, Excel aktarımı ve değişiklik geçmişi',N'UretimTakip'),
                (N'Üretim Takip Kayıtlarını Yönetme',N'Üretim raporuna erişim, manuel kayıt ekleme, düzenleme ve arşivleme',N'UretimTakipYonet')
            ) AS source(Ad,Aciklama,ClaimName)
            ON target.ClaimType=N'Rapor' AND target.ClaimName=source.ClaimName
            WHEN MATCHED THEN UPDATE SET Ad=source.Ad,Aciklama=source.Aciklama,KategoriID=@CategoryId,
                PolicyName=N'Rapor.'+source.ClaimName,IsActive=1,IsDelete=0,UpdateDate=GETDATE()
            WHEN NOT MATCHED THEN INSERT(Ad,Aciklama,KategoriID,PolicyName,ClaimType,ClaimName,IsActive,IsDelete,CreateDate)
                VALUES(source.Ad,source.Aciklama,@CategoryId,N'Rapor.'+source.ClaimName,N'Rapor',source.ClaimName,1,0,GETDATE());
            """);
    }
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable("RptManualProductionHistory");
        migrationBuilder.DropTable("RptManualProduction");
        migrationBuilder.Sql("""
            UPDATE Yetkilendirme SET IsActive=0,IsDelete=1,UpdateDate=GETDATE()
            WHERE ClaimType=N'Rapor' AND ClaimName IN(N'UretimTakip',N'UretimTakipYonet');
            """);
    }
}
