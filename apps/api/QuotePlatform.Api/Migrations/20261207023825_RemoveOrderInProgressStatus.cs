using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace QuotePlatform.Api.Migrations
{
    /// <inheritdoc />
    public partial class RemoveOrderInProgressStatus : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 訂單不再有「處理中」：既有資料一律回到已接單（Down 無法還原哪些原本是處理中）。
            migrationBuilder.Sql("UPDATE project_orders SET Status = 'received' WHERE Status = 'in_progress'");

            migrationBuilder.AlterColumn<DateTimeOffset>(
                name: "WonAt",
                table: "projects",
                type: "datetime(6)",
                nullable: true,
                comment: "成交時間（第一次進入執行中）；戰情室成交率以此計算",
                oldClrType: typeof(DateTimeOffset),
                oldType: "datetime(6)",
                oldNullable: true,
                oldComment: "成交時間（第一次進入執行中，通常是客戶接受報價）；戰情室成交率以此計算");

            migrationBuilder.AlterColumn<string>(
                name: "Status",
                table: "project_orders",
                type: "varchar(20)",
                maxLength: 20,
                nullable: false,
                comment: "訂單狀態 received / delivered / cancelled",
                oldClrType: typeof(string),
                oldType: "varchar(20)",
                oldMaxLength: 20,
                oldComment: "訂單狀態 received / in_progress / delivered / cancelled")
                .Annotation("MySql:CharSet", "utf8mb4")
                .OldAnnotation("MySql:CharSet", "utf8mb4");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<DateTimeOffset>(
                name: "WonAt",
                table: "projects",
                type: "datetime(6)",
                nullable: true,
                comment: "成交時間（第一次進入執行中，通常是客戶接受報價）；戰情室成交率以此計算",
                oldClrType: typeof(DateTimeOffset),
                oldType: "datetime(6)",
                oldNullable: true,
                oldComment: "成交時間（第一次進入執行中）；戰情室成交率以此計算");

            migrationBuilder.AlterColumn<string>(
                name: "Status",
                table: "project_orders",
                type: "varchar(20)",
                maxLength: 20,
                nullable: false,
                comment: "訂單狀態 received / in_progress / delivered / cancelled",
                oldClrType: typeof(string),
                oldType: "varchar(20)",
                oldMaxLength: 20,
                oldComment: "訂單狀態 received / delivered / cancelled")
                .Annotation("MySql:CharSet", "utf8mb4")
                .OldAnnotation("MySql:CharSet", "utf8mb4");
        }
    }
}
