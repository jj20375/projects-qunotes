using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace QuotePlatform.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddQuotePaymentTerms : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "quote_payment_terms",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false, comment: "分期識別碼", collation: "ascii_general_ci"),
                    CompanyId = table.Column<Guid>(type: "char(36)", nullable: false, comment: "所屬公司識別碼", collation: "ascii_general_ci"),
                    QuoteId = table.Column<Guid>(type: "char(36)", nullable: false, comment: "所屬報價單識別碼", collation: "ascii_general_ci"),
                    SortOrder = table.Column<int>(type: "int", nullable: false, comment: "排列順序"),
                    Description = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: false, comment: "款項說明（如訂金、第一批到貨、驗收後）")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    InputMode = table.Column<string>(type: "varchar(10)", maxLength: 10, nullable: false, comment: "輸入方式：percent 比例、amount 金額")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    Percent = table.Column<decimal>(type: "decimal(7,4)", precision: 7, scale: 4, nullable: true, comment: "比例（百分比）；僅比例輸入時有值"),
                    Amount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false, comment: "該期金額，由後端依報價總價換算"),
                    DeliveryTerms = table.Column<string>(type: "varchar(500)", maxLength: 500, nullable: true, comment: "該期對應的交貨條件（多行文字，選填）；與付款 1:1")
                        .Annotation("MySql:CharSet", "utf8mb4")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_quote_payment_terms", x => x.Id);
                    table.ForeignKey(
                        name: "FK_quote_payment_terms_quotes_QuoteId",
                        column: x => x.QuoteId,
                        principalTable: "quotes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                },
                comment: "報價單付款條件分期；各期金額加總須等於報價總價")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "IX_quote_payment_terms_CompanyId_QuoteId_SortOrder",
                table: "quote_payment_terms",
                columns: new[] { "CompanyId", "QuoteId", "SortOrder" });

            migrationBuilder.CreateIndex(
                name: "IX_quote_payment_terms_QuoteId",
                table: "quote_payment_terms",
                column: "QuoteId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "quote_payment_terms");
        }
    }
}
