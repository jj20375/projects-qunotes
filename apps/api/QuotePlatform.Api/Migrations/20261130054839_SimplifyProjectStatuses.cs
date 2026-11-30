using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace QuotePlatform.Api.Migrations
{
    /// <inheritdoc />
    public partial class SimplifyProjectStatuses : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 專案狀態改為 7 種：草稿、報價中併入評估中；得標併入執行中；已取消併入未成案（原因留在狀態紀錄）。
            // 狀態紀錄 project_status_histories 保留舊代碼不改寫；已完成且保固已開始的專案，由背景掃描在啟動後改為保固中。
            migrationBuilder.Sql("UPDATE projects SET Status = 'evaluating' WHERE Status IN ('draft', 'quoting');");
            migrationBuilder.Sql("UPDATE projects SET Status = 'in_progress' WHERE Status = 'won';");
            migrationBuilder.Sql("UPDATE projects SET Status = 'lost' WHERE Status = 'cancelled';");

            migrationBuilder.AlterColumn<DateTimeOffset>(
                name: "WonAt",
                table: "projects",
                type: "datetime(6)",
                nullable: true,
                comment: "成交時間（第一次進入執行中，通常是客戶接受報價）；戰情室成交率以此計算",
                oldClrType: typeof(DateTimeOffset),
                oldType: "datetime(6)",
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "Status",
                table: "projects",
                type: "varchar(20)",
                maxLength: 20,
                nullable: false,
                comment: "專案狀態：evaluating 評估中、lost 未成案、in_progress 執行中、completed 已完成、under_warranty 保固中、warranty_expired 已過保、closed 已結案",
                oldClrType: typeof(string),
                oldType: "varchar(20)",
                oldMaxLength: 20)
                .Annotation("MySql:CharSet", "utf8mb4")
                .OldAnnotation("MySql:CharSet", "utf8mb4");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // 無法完全還原（合併後分不出原本是草稿或報價中、未得標或已取消），只把新狀態對回最接近的舊狀態。
            migrationBuilder.Sql("UPDATE projects SET Status = 'quoting' WHERE Status = 'evaluating';");
            migrationBuilder.Sql("UPDATE projects SET Status = 'completed' WHERE Status = 'under_warranty';");

            migrationBuilder.AlterColumn<DateTimeOffset>(
                name: "WonAt",
                table: "projects",
                type: "datetime(6)",
                nullable: true,
                oldClrType: typeof(DateTimeOffset),
                oldType: "datetime(6)",
                oldNullable: true,
                oldComment: "成交時間（第一次進入執行中，通常是客戶接受報價）；戰情室成交率以此計算");

            migrationBuilder.AlterColumn<string>(
                name: "Status",
                table: "projects",
                type: "varchar(20)",
                maxLength: 20,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "varchar(20)",
                oldMaxLength: 20,
                oldComment: "專案狀態：evaluating 評估中、lost 未成案、in_progress 執行中、completed 已完成、under_warranty 保固中、warranty_expired 已過保、closed 已結案")
                .Annotation("MySql:CharSet", "utf8mb4")
                .OldAnnotation("MySql:CharSet", "utf8mb4");
        }
    }
}
