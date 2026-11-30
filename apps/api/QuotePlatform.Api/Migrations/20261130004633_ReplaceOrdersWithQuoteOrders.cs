using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace QuotePlatform.Api.Migrations
{
    /// <inheritdoc />
    public partial class ReplaceOrdersWithQuoteOrders : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 訂單改由定案報價產生：舊的手動訂單與出貨單一律清除（業務決策，目前只有開發／展示資料）。
            // 發票與保固書保留，只清掉對舊訂單的關聯；附件只刪 metadata，file-server 上的檔案本體需另外清理。
            migrationBuilder.Sql("UPDATE project_invoices SET OrderId = NULL WHERE OrderId IS NOT NULL;");
            migrationBuilder.Sql("UPDATE project_warranties SET OrderId = NULL WHERE OrderId IS NOT NULL;");
            migrationBuilder.Sql("DELETE FROM attachments WHERE OwnerType IN ('order', 'shipment');");
            migrationBuilder.Sql("DELETE FROM project_shipments;");
            migrationBuilder.Sql("DELETE FROM project_orders;");

            migrationBuilder.AlterTable(
                name: "project_orders",
                comment: "客戶訂單；由定案報價產生並完整複製報價快照，明細與付款條件鎖定")
                .Annotation("MySql:CharSet", "utf8mb4")
                .OldAnnotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AlterColumn<decimal>(
                name: "Total",
                table: "project_orders",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                comment: "含稅訂單總額",
                oldClrType: typeof(decimal),
                oldType: "decimal(18,2)",
                oldPrecision: 18,
                oldScale: 2);

            migrationBuilder.AlterColumn<decimal>(
                name: "TaxAmount",
                table: "project_orders",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                comment: "營業稅總額",
                oldClrType: typeof(decimal),
                oldType: "decimal(18,2)",
                oldPrecision: 18,
                oldScale: 2);

            migrationBuilder.AlterColumn<string>(
                name: "Status",
                table: "project_orders",
                type: "varchar(20)",
                maxLength: 20,
                nullable: false,
                comment: "訂單狀態 received / in_progress / delivered / cancelled",
                oldClrType: typeof(string),
                oldType: "varchar(20)",
                oldMaxLength: 20)
                .Annotation("MySql:CharSet", "utf8mb4")
                .OldAnnotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AlterColumn<string>(
                name: "OrderNo",
                table: "project_orders",
                type: "varchar(100)",
                maxLength: 100,
                nullable: false,
                comment: "訂單編號；系統取號 O{年月}-{4 碼}",
                oldClrType: typeof(string),
                oldType: "varchar(100)",
                oldMaxLength: 100)
                .Annotation("MySql:CharSet", "utf8mb4")
                .OldAnnotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AlterColumn<DateOnly>(
                name: "OrderDate",
                table: "project_orders",
                type: "date",
                nullable: false,
                comment: "訂單日期",
                oldClrType: typeof(DateOnly),
                oldType: "date");

            migrationBuilder.AlterColumn<string>(
                name: "Note",
                table: "project_orders",
                type: "text",
                nullable: true,
                comment: "備註",
                oldClrType: typeof(string),
                oldType: "text",
                oldNullable: true)
                .Annotation("MySql:CharSet", "utf8mb4")
                .OldAnnotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AlterColumn<decimal>(
                name: "Amount",
                table: "project_orders",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                comment: "未稅訂單總額",
                oldClrType: typeof(decimal),
                oldType: "decimal(18,2)",
                oldPrecision: 18,
                oldScale: 2);

            migrationBuilder.AddColumn<Guid>(
                name: "ActiveQuoteId",
                table: "project_orders",
                type: "char(36)",
                nullable: true,
                comment: "未取消時等於 QuoteId、取消時為 NULL；唯一索引確保一份報價同時只有一張有效訂單",
                collation: "ascii_general_ci");

            migrationBuilder.AddColumn<string>(
                name: "ClientAddress",
                table: "project_orders",
                type: "varchar(500)",
                maxLength: 500,
                nullable: true,
                comment: "客戶地址（報價快照）")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "ClientName",
                table: "project_orders",
                type: "varchar(200)",
                maxLength: 200,
                nullable: false,
                defaultValue: "",
                comment: "客戶名稱（報價快照）")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "ClientTaxId",
                table: "project_orders",
                type: "varchar(20)",
                maxLength: 20,
                nullable: true,
                comment: "客戶統一編號（報價快照）")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "ContactEmail",
                table: "project_orders",
                type: "varchar(200)",
                maxLength: 200,
                nullable: true,
                comment: "聯絡 Email（報價快照）")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "ContactName",
                table: "project_orders",
                type: "varchar(100)",
                maxLength: 100,
                nullable: true,
                comment: "聯絡人（報價快照）")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "ContactPhone",
                table: "project_orders",
                type: "varchar(50)",
                maxLength: 50,
                nullable: true,
                comment: "聯絡電話（報價快照）")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "Currency",
                table: "project_orders",
                type: "char(3)",
                fixedLength: true,
                maxLength: 3,
                nullable: false,
                defaultValue: "TWD",
                comment: "幣別（報價快照）")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "CustomerPoNo",
                table: "project_orders",
                type: "varchar(100)",
                maxLength: 100,
                nullable: true,
                comment: "客戶採購單（PO）號碼，選填")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<decimal>(
                name: "DiscountAmount",
                table: "project_orders",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m,
                comment: "整單折扣金額（報價快照）");

            migrationBuilder.AddColumn<string>(
                name: "DiscountType",
                table: "project_orders",
                type: "varchar(10)",
                maxLength: 10,
                nullable: false,
                defaultValue: "none",
                comment: "整單折扣方式 none / percent / amount（報價快照）")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<decimal>(
                name: "DiscountValue",
                table: "project_orders",
                type: "decimal(18,4)",
                precision: 18,
                scale: 4,
                nullable: false,
                defaultValue: 0m,
                comment: "整單折扣數值（報價快照）");

            migrationBuilder.AddColumn<decimal>(
                name: "PaymentBase",
                table: "project_orders",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m,
                comment: "付款條件各期金額加總的基準（含稅報價為含稅總額，否則為未稅總額）");

            migrationBuilder.AddColumn<string>(
                name: "QuoteNo",
                table: "project_orders",
                type: "varchar(50)",
                maxLength: 50,
                nullable: false,
                defaultValue: "",
                comment: "來源報價單號（快照）")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<int>(
                name: "QuoteRevisionNo",
                table: "project_orders",
                type: "int",
                nullable: false,
                defaultValue: 0,
                comment: "來源報價版次（快照）");

            migrationBuilder.AddColumn<decimal>(
                name: "Subtotal",
                table: "project_orders",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m,
                comment: "明細小計（報價快照）");

            migrationBuilder.AddColumn<bool>(
                name: "TaxIncluded",
                table: "project_orders",
                type: "tinyint(1)",
                nullable: false,
                defaultValue: false,
                comment: "單價是否含稅（報價快照）；決定付款條件金額基準");

            migrationBuilder.AddColumn<decimal>(
                name: "TaxRate",
                table: "project_orders",
                type: "decimal(5,2)",
                precision: 5,
                scale: 2,
                nullable: false,
                defaultValue: 0m,
                comment: "營業稅率百分比（報價快照）");

            migrationBuilder.AddColumn<string>(
                name: "TaxType",
                table: "project_orders",
                type: "varchar(10)",
                maxLength: 10,
                nullable: false,
                defaultValue: "taxable",
                comment: "稅別 taxable / zero / exempt（報價快照）")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "Terms",
                table: "project_orders",
                type: "text",
                nullable: true,
                comment: "備註條款（報價快照，一條一行）")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "Title",
                table: "project_orders",
                type: "varchar(200)",
                maxLength: 200,
                nullable: true,
                comment: "案名（報價快照）")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "order_items",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false, comment: "明細識別碼", collation: "ascii_general_ci"),
                    CompanyId = table.Column<Guid>(type: "char(36)", nullable: false, comment: "所屬公司識別碼", collation: "ascii_general_ci"),
                    OrderId = table.Column<Guid>(type: "char(36)", nullable: false, comment: "所屬訂單識別碼", collation: "ascii_general_ci"),
                    SortOrder = table.Column<int>(type: "int", nullable: false, comment: "排列順序"),
                    LineType = table.Column<string>(type: "varchar(10)", maxLength: 10, nullable: false, comment: "明細列類型 item / section / note")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    ProductId = table.Column<Guid>(type: "char(36)", nullable: true, comment: "關聯品項主檔識別碼", collation: "ascii_general_ci"),
                    ItemCode = table.Column<string>(type: "varchar(50)", maxLength: 50, nullable: true, comment: "品號")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    Name = table.Column<string>(type: "varchar(500)", maxLength: 500, nullable: false, comment: "品名或分組標題")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    Spec = table.Column<string>(type: "text", nullable: true, comment: "規格")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    Unit = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: true, comment: "單位")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    Quantity = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false, comment: "數量"),
                    UnitPrice = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false, comment: "單價"),
                    DiscountRate = table.Column<decimal>(type: "decimal(5,2)", precision: 5, scale: 2, nullable: false, comment: "單列折扣百分比"),
                    Amount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false, comment: "單列金額"),
                    UnitCost = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: true, comment: "單位成本（需 view_cost 才看得到）"),
                    Remark = table.Column<string>(type: "varchar(500)", maxLength: 500, nullable: true, comment: "單列備註")
                        .Annotation("MySql:CharSet", "utf8mb4")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_order_items", x => x.Id);
                    table.ForeignKey(
                        name: "FK_order_items_products_ProductId",
                        column: x => x.ProductId,
                        principalTable: "products",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_order_items_project_orders_OrderId",
                        column: x => x.OrderId,
                        principalTable: "project_orders",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                },
                comment: "訂單明細；自報價明細複製，建立後鎖定")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "order_payment_terms",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false, comment: "分期識別碼", collation: "ascii_general_ci"),
                    CompanyId = table.Column<Guid>(type: "char(36)", nullable: false, comment: "所屬公司識別碼", collation: "ascii_general_ci"),
                    OrderId = table.Column<Guid>(type: "char(36)", nullable: false, comment: "所屬訂單識別碼", collation: "ascii_general_ci"),
                    SortOrder = table.Column<int>(type: "int", nullable: false, comment: "排列順序"),
                    Description = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: false, comment: "款項說明（如訂金、第一批到貨、驗收後）")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    InputMode = table.Column<string>(type: "varchar(10)", maxLength: 10, nullable: false, comment: "輸入方式：percent 比例、amount 金額")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    Percent = table.Column<decimal>(type: "decimal(7,4)", precision: 7, scale: 4, nullable: true, comment: "比例（百分比）；僅比例輸入時有值"),
                    Amount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false, comment: "該期金額"),
                    DeliveryTerms = table.Column<string>(type: "varchar(500)", maxLength: 500, nullable: true, comment: "該期對應的交貨條件")
                        .Annotation("MySql:CharSet", "utf8mb4")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_order_payment_terms", x => x.Id);
                    table.ForeignKey(
                        name: "FK_order_payment_terms_project_orders_OrderId",
                        column: x => x.OrderId,
                        principalTable: "project_orders",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                },
                comment: "訂單付款條件分期；自報價分期複製並鎖定")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "IX_project_orders_CompanyId_ActiveQuoteId",
                table: "project_orders",
                columns: new[] { "CompanyId", "ActiveQuoteId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_order_items_CompanyId_OrderId_SortOrder",
                table: "order_items",
                columns: new[] { "CompanyId", "OrderId", "SortOrder" });

            migrationBuilder.CreateIndex(
                name: "IX_order_items_OrderId",
                table: "order_items",
                column: "OrderId");

            migrationBuilder.CreateIndex(
                name: "IX_order_items_ProductId",
                table: "order_items",
                column: "ProductId");

            migrationBuilder.CreateIndex(
                name: "IX_order_payment_terms_CompanyId_OrderId_SortOrder",
                table: "order_payment_terms",
                columns: new[] { "CompanyId", "OrderId", "SortOrder" });

            migrationBuilder.CreateIndex(
                name: "IX_order_payment_terms_OrderId",
                table: "order_payment_terms",
                column: "OrderId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "order_items");

            migrationBuilder.DropTable(
                name: "order_payment_terms");

            migrationBuilder.DropIndex(
                name: "IX_project_orders_CompanyId_ActiveQuoteId",
                table: "project_orders");

            migrationBuilder.DropColumn(
                name: "ActiveQuoteId",
                table: "project_orders");

            migrationBuilder.DropColumn(
                name: "ClientAddress",
                table: "project_orders");

            migrationBuilder.DropColumn(
                name: "ClientName",
                table: "project_orders");

            migrationBuilder.DropColumn(
                name: "ClientTaxId",
                table: "project_orders");

            migrationBuilder.DropColumn(
                name: "ContactEmail",
                table: "project_orders");

            migrationBuilder.DropColumn(
                name: "ContactName",
                table: "project_orders");

            migrationBuilder.DropColumn(
                name: "ContactPhone",
                table: "project_orders");

            migrationBuilder.DropColumn(
                name: "Currency",
                table: "project_orders");

            migrationBuilder.DropColumn(
                name: "CustomerPoNo",
                table: "project_orders");

            migrationBuilder.DropColumn(
                name: "DiscountAmount",
                table: "project_orders");

            migrationBuilder.DropColumn(
                name: "DiscountType",
                table: "project_orders");

            migrationBuilder.DropColumn(
                name: "DiscountValue",
                table: "project_orders");

            migrationBuilder.DropColumn(
                name: "PaymentBase",
                table: "project_orders");

            migrationBuilder.DropColumn(
                name: "QuoteNo",
                table: "project_orders");

            migrationBuilder.DropColumn(
                name: "QuoteRevisionNo",
                table: "project_orders");

            migrationBuilder.DropColumn(
                name: "Subtotal",
                table: "project_orders");

            migrationBuilder.DropColumn(
                name: "TaxIncluded",
                table: "project_orders");

            migrationBuilder.DropColumn(
                name: "TaxRate",
                table: "project_orders");

            migrationBuilder.DropColumn(
                name: "TaxType",
                table: "project_orders");

            migrationBuilder.DropColumn(
                name: "Terms",
                table: "project_orders");

            migrationBuilder.DropColumn(
                name: "Title",
                table: "project_orders");

            migrationBuilder.AlterTable(
                name: "project_orders",
                oldComment: "客戶訂單；由定案報價產生並完整複製報價快照，明細與付款條件鎖定")
                .Annotation("MySql:CharSet", "utf8mb4")
                .OldAnnotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AlterColumn<decimal>(
                name: "Total",
                table: "project_orders",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "decimal(18,2)",
                oldPrecision: 18,
                oldScale: 2,
                oldComment: "含稅訂單總額");

            migrationBuilder.AlterColumn<decimal>(
                name: "TaxAmount",
                table: "project_orders",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "decimal(18,2)",
                oldPrecision: 18,
                oldScale: 2,
                oldComment: "營業稅總額");

            migrationBuilder.AlterColumn<string>(
                name: "Status",
                table: "project_orders",
                type: "varchar(20)",
                maxLength: 20,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "varchar(20)",
                oldMaxLength: 20,
                oldComment: "訂單狀態 received / in_progress / delivered / cancelled")
                .Annotation("MySql:CharSet", "utf8mb4")
                .OldAnnotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AlterColumn<string>(
                name: "OrderNo",
                table: "project_orders",
                type: "varchar(100)",
                maxLength: 100,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "varchar(100)",
                oldMaxLength: 100,
                oldComment: "訂單編號；系統取號 O{年月}-{4 碼}")
                .Annotation("MySql:CharSet", "utf8mb4")
                .OldAnnotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AlterColumn<DateOnly>(
                name: "OrderDate",
                table: "project_orders",
                type: "date",
                nullable: false,
                oldClrType: typeof(DateOnly),
                oldType: "date",
                oldComment: "訂單日期");

            migrationBuilder.AlterColumn<string>(
                name: "Note",
                table: "project_orders",
                type: "text",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "text",
                oldNullable: true,
                oldComment: "備註")
                .Annotation("MySql:CharSet", "utf8mb4")
                .OldAnnotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AlterColumn<decimal>(
                name: "Amount",
                table: "project_orders",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "decimal(18,2)",
                oldPrecision: 18,
                oldScale: 2,
                oldComment: "未稅訂單總額");
        }
    }
}
