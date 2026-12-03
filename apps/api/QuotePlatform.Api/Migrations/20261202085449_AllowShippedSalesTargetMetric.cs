using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace QuotePlatform.Api.Migrations
{
    /// <inheritdoc />
    public partial class AllowShippedSalesTargetMetric : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_sales_targets_Metric",
                table: "sales_targets");

            migrationBuilder.AlterColumn<string>(
                name: "Metric",
                table: "sales_targets",
                type: "varchar(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "accepted",
                comment: "衡量口徑（shipped 出貨 / accepted 報價接受 / orders 接單 / invoiced 開票）",
                oldClrType: typeof(string),
                oldType: "varchar(20)",
                oldMaxLength: 20,
                oldDefaultValue: "accepted",
                oldComment: "衡量口徑（accepted 報價接受 / orders 接單 / invoiced 開票）")
                .Annotation("MySql:CharSet", "utf8mb4")
                .OldAnnotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddCheckConstraint(
                name: "CK_sales_targets_Metric",
                table: "sales_targets",
                sql: "Metric IN ('shipped', 'accepted', 'orders', 'invoiced')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_sales_targets_Metric",
                table: "sales_targets");

            migrationBuilder.AlterColumn<string>(
                name: "Metric",
                table: "sales_targets",
                type: "varchar(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "accepted",
                comment: "衡量口徑（accepted 報價接受 / orders 接單 / invoiced 開票）",
                oldClrType: typeof(string),
                oldType: "varchar(20)",
                oldMaxLength: 20,
                oldDefaultValue: "accepted",
                oldComment: "衡量口徑（shipped 出貨 / accepted 報價接受 / orders 接單 / invoiced 開票）")
                .Annotation("MySql:CharSet", "utf8mb4")
                .OldAnnotation("MySql:CharSet", "utf8mb4");

            // 舊版的檢查條件不認得 shipped：回復前先移除出貨口徑的目標，否則加回條件會失敗。
            migrationBuilder.Sql("DELETE FROM sales_targets WHERE Metric = 'shipped';");

            migrationBuilder.AddCheckConstraint(
                name: "CK_sales_targets_Metric",
                table: "sales_targets",
                sql: "Metric IN ('accepted', 'orders', 'invoiced')");
        }
    }
}
