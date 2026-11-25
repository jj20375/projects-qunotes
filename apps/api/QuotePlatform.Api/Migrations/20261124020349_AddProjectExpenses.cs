using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace QuotePlatform.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddProjectExpenses : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "project_expenses",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false, comment: "支出紀錄唯一識別碼", collation: "ascii_general_ci"),
                    CompanyId = table.Column<Guid>(type: "char(36)", nullable: false, comment: "所屬公司識別碼", collation: "ascii_general_ci"),
                    ProjectId = table.Column<Guid>(type: "char(36)", nullable: false, comment: "所屬專案識別碼", collation: "ascii_general_ci"),
                    Category = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false, defaultValue: "material", comment: "支出類別（material 材料採購 / subcontract 外包施工 / travel 差旅交通 / other 其他成本）")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    ExpenseDate = table.Column<DateOnly>(type: "date", nullable: false, comment: "支出發生日期（台灣業務日期）"),
                    VendorName = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: true, comment: "廠商或收款對象名稱")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    Description = table.Column<string>(type: "varchar(300)", maxLength: 300, nullable: false, comment: "支出項目摘要說明")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    Amount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false, comment: "未稅支出金額"),
                    TaxAmount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false, comment: "進項稅額"),
                    TotalAmount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false, comment: "含稅支出合計（由後端計算）"),
                    InvoiceNo = table.Column<string>(type: "varchar(50)", maxLength: 50, nullable: true, comment: "進項發票或憑證編號")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    Note = table.Column<string>(type: "text", nullable: true, comment: "備註說明")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    IsDeleted = table.Column<bool>(type: "tinyint(1)", nullable: false, comment: "是否已軟刪除"),
                    DeletedAt = table.Column<DateTimeOffset>(type: "datetime(6)", nullable: true, comment: "軟刪除時間戳記（UTC）"),
                    CreatedBy = table.Column<Guid>(type: "char(36)", nullable: false, comment: "建立者使用者識別碼", collation: "ascii_general_ci"),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetime(6)", nullable: false, comment: "建立時間戳記（UTC）"),
                    UpdatedBy = table.Column<Guid>(type: "char(36)", nullable: true, comment: "最後修改者使用者識別碼", collation: "ascii_general_ci"),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetime(6)", nullable: false, comment: "最後更新時間戳記（UTC）")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_project_expenses", x => x.Id);
                    table.CheckConstraint("CK_project_expenses_Category", "Category IN ('material', 'subcontract', 'travel', 'other')");
                    table.ForeignKey(
                        name: "FK_project_expenses_companies_CompanyId",
                        column: x => x.CompanyId,
                        principalTable: "companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_project_expenses_projects_ProjectId",
                        column: x => x.ProjectId,
                        principalTable: "projects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                },
                comment: "專案實際成本與費用支出紀錄檔（供預估毛利與實際毛利對比）")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "IX_project_expenses_CompanyId_ExpenseDate",
                table: "project_expenses",
                columns: new[] { "CompanyId", "ExpenseDate" });

            migrationBuilder.CreateIndex(
                name: "IX_project_expenses_CompanyId_ProjectId_IsDeleted_ExpenseDate",
                table: "project_expenses",
                columns: new[] { "CompanyId", "ProjectId", "IsDeleted", "ExpenseDate" });

            migrationBuilder.CreateIndex(
                name: "IX_project_expenses_ProjectId",
                table: "project_expenses",
                column: "ProjectId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "project_expenses");
        }
    }
}
