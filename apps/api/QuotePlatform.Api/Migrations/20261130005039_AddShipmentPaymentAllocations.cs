using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace QuotePlatform.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddShipmentPaymentAllocations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterTable(
                name: "order_payment_terms",
                comment: "訂單付款條件分期；自報價分期複製並鎖定，出貨單依此分配金額",
                oldComment: "訂單付款條件分期；自報價分期複製並鎖定")
                .Annotation("MySql:CharSet", "utf8mb4")
                .OldAnnotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AlterColumn<decimal>(
                name: "Amount",
                table: "order_payment_terms",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                comment: "該期金額；出貨單分配合計不可超過此金額",
                oldClrType: typeof(decimal),
                oldType: "decimal(18,2)",
                oldPrecision: 18,
                oldScale: 2,
                oldComment: "該期金額");

            migrationBuilder.CreateTable(
                name: "shipment_payment_allocations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false, comment: "分配識別碼", collation: "ascii_general_ci"),
                    CompanyId = table.Column<Guid>(type: "char(36)", nullable: false, comment: "所屬公司識別碼", collation: "ascii_general_ci"),
                    ShipmentId = table.Column<Guid>(type: "char(36)", nullable: false, comment: "所屬出貨單識別碼", collation: "ascii_general_ci"),
                    OrderPaymentTermId = table.Column<Guid>(type: "char(36)", nullable: false, comment: "分配到的訂單付款條件識別碼", collation: "ascii_general_ci"),
                    Amount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false, comment: "分配金額（大於 0，基準與付款條件相同）")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_shipment_payment_allocations", x => x.Id);
                    table.ForeignKey(
                        name: "FK_shipment_payment_allocations_order_payment_terms_OrderPaymen~",
                        column: x => x.OrderPaymentTermId,
                        principalTable: "order_payment_terms",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_shipment_payment_allocations_project_shipments_ShipmentId",
                        column: x => x.ShipmentId,
                        principalTable: "project_shipments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                },
                comment: "出貨單對訂單付款條件的金額分配（多對多）")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "IX_shipment_payment_allocations_CompanyId_OrderPaymentTermId",
                table: "shipment_payment_allocations",
                columns: new[] { "CompanyId", "OrderPaymentTermId" });

            migrationBuilder.CreateIndex(
                name: "IX_shipment_payment_allocations_OrderPaymentTermId",
                table: "shipment_payment_allocations",
                column: "OrderPaymentTermId");

            migrationBuilder.CreateIndex(
                name: "IX_shipment_payment_allocations_ShipmentId_OrderPaymentTermId",
                table: "shipment_payment_allocations",
                columns: new[] { "ShipmentId", "OrderPaymentTermId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "shipment_payment_allocations");

            migrationBuilder.AlterTable(
                name: "order_payment_terms",
                comment: "訂單付款條件分期；自報價分期複製並鎖定",
                oldComment: "訂單付款條件分期；自報價分期複製並鎖定，出貨單依此分配金額")
                .Annotation("MySql:CharSet", "utf8mb4")
                .OldAnnotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AlterColumn<decimal>(
                name: "Amount",
                table: "order_payment_terms",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                comment: "該期金額",
                oldClrType: typeof(decimal),
                oldType: "decimal(18,2)",
                oldPrecision: 18,
                oldScale: 2,
                oldComment: "該期金額；出貨單分配合計不可超過此金額");
        }
    }
}
