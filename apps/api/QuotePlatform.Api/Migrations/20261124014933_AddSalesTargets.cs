using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace QuotePlatform.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddSalesTargets : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "sales_targets",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false, comment: "業績目標唯一識別碼", collation: "ascii_general_ci"),
                    CompanyId = table.Column<Guid>(type: "char(36)", nullable: false, comment: "所屬公司識別碼", collation: "ascii_general_ci"),
                    FiscalYear = table.Column<int>(type: "int", nullable: false, comment: "會計年度（起始月所在西元年）"),
                    Metric = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false, defaultValue: "accepted", comment: "衡量口徑（accepted 報價接受 / orders 接單 / invoiced 開票）")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    ScopeType = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false, comment: "目標層級（company 全公司 / department 部門 / user 個人）")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    TargetId = table.Column<Guid>(type: "char(36)", nullable: false, comment: "目標對象識別碼；全公司層級固定為 00000000-0000-0000-0000-000000000000", collation: "ascii_general_ci"),
                    Q1 = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false, comment: "第 1 季目標金額（未稅）"),
                    Q2 = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false, comment: "第 2 季目標金額（未稅）"),
                    Q3 = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false, comment: "第 3 季目標金額（未稅）"),
                    Q4 = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false, comment: "第 4 季目標金額（未稅）"),
                    UpdatedBy = table.Column<Guid>(type: "char(36)", nullable: true, comment: "最後修改者使用者識別碼", collation: "ascii_general_ci"),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetime(6)", nullable: false, comment: "最後更新時間戳記（UTC）")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_sales_targets", x => x.Id);
                    table.CheckConstraint("CK_sales_targets_Metric", "Metric IN ('accepted', 'orders', 'invoiced')");
                    table.CheckConstraint("CK_sales_targets_ScopeType", "ScopeType IN ('company', 'department', 'user')");
                    table.ForeignKey(
                        name: "FK_sales_targets_companies_CompanyId",
                        column: x => x.CompanyId,
                        principalTable: "companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                },
                comment: "公司、部門與業務之年度／季度業績目標檔")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "IX_sales_targets_CompanyId_FiscalYear_Metric",
                table: "sales_targets",
                columns: new[] { "CompanyId", "FiscalYear", "Metric" });

            migrationBuilder.CreateIndex(
                name: "IX_sales_targets_CompanyId_FiscalYear_Metric_ScopeType_TargetId",
                table: "sales_targets",
                columns: new[] { "CompanyId", "FiscalYear", "Metric", "ScopeType", "TargetId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "sales_targets");
        }
    }
}
