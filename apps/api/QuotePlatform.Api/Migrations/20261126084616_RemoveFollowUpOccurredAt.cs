using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace QuotePlatform.Api.Migrations
{
    /// <inheritdoc />
    public partial class RemoveFollowUpOccurredAt : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // companies 外鍵借用以 CompanyId 開頭的舊索引，必須先建好新索引才能刪舊的（MariaDB 1553）。
            migrationBuilder.CreateIndex(
                name: "IX_project_followups_CompanyId_CreatedAt",
                table: "project_followups",
                columns: new[] { "CompanyId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_project_followups_CompanyId_ProjectId_IsDeleted_CreatedAt",
                table: "project_followups",
                columns: new[] { "CompanyId", "ProjectId", "IsDeleted", "CreatedAt" });

            migrationBuilder.DropIndex(
                name: "IX_project_followups_CompanyId_OccurredAt",
                table: "project_followups");

            migrationBuilder.DropIndex(
                name: "IX_project_followups_CompanyId_ProjectId_IsDeleted_OccurredAt",
                table: "project_followups");

            // 「最新一筆」改依 CreatedAt 判斷。把既有紀錄的 CreatedAt 換成原本的發生時間，
            // 時間軸順序與 projects.LastFollowUpAt／NextFollowUpOn 的快取才會和移除前一致；實際建立時間仍可在 audit_logs 查到。
            migrationBuilder.Sql("UPDATE project_followups SET CreatedAt = OccurredAt;");

            migrationBuilder.DropColumn(
                name: "OccurredAt",
                table: "project_followups");

            migrationBuilder.AlterTable(
                name: "project_followups",
                comment: "專案跟進紀錄（與客戶約定的電話、拜訪、會議等事項與約定日期）",
                oldComment: "專案跟進紀錄（電話、拜訪、會議等客戶互動與下次聯絡日）")
                .Annotation("MySql:CharSet", "utf8mb4")
                .OldAnnotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AlterColumn<DateTimeOffset>(
                name: "LastFollowUpAt",
                table: "projects",
                type: "datetime(6)",
                nullable: true,
                comment: "最新一筆跟進紀錄的建立時間（UTC）；由跟進紀錄重算",
                oldClrType: typeof(DateTimeOffset),
                oldType: "datetime(6)",
                oldNullable: true,
                oldComment: "最新一筆跟進紀錄的發生時間（UTC）；由跟進紀錄重算");

            migrationBuilder.AlterColumn<DateOnly>(
                name: "NextFollowUpOn",
                table: "project_followups",
                type: "date",
                nullable: true,
                comment: "約定日期（台灣日期）",
                oldClrType: typeof(DateOnly),
                oldType: "date",
                oldNullable: true,
                oldComment: "下次聯絡日（台灣日期）");

            migrationBuilder.AlterColumn<string>(
                name: "NextAction",
                table: "project_followups",
                type: "varchar(200)",
                maxLength: 200,
                nullable: true,
                comment: "約定事項",
                oldClrType: typeof(string),
                oldType: "varchar(200)",
                oldMaxLength: 200,
                oldNullable: true,
                oldComment: "下次要做的事")
                .Annotation("MySql:CharSet", "utf8mb4")
                .OldAnnotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AlterColumn<DateTimeOffset>(
                name: "CreatedAt",
                table: "project_followups",
                type: "datetime(6)",
                nullable: false,
                comment: "建立時間戳記（UTC）；「最新一筆」的排序依據",
                oldClrType: typeof(DateTimeOffset),
                oldType: "datetime(6)",
                oldComment: "建立時間戳記（UTC）");

        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterTable(
                name: "project_followups",
                comment: "專案跟進紀錄（電話、拜訪、會議等客戶互動與下次聯絡日）",
                oldComment: "專案跟進紀錄（與客戶約定的電話、拜訪、會議等事項與約定日期）")
                .Annotation("MySql:CharSet", "utf8mb4")
                .OldAnnotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AlterColumn<DateTimeOffset>(
                name: "LastFollowUpAt",
                table: "projects",
                type: "datetime(6)",
                nullable: true,
                comment: "最新一筆跟進紀錄的發生時間（UTC）；由跟進紀錄重算",
                oldClrType: typeof(DateTimeOffset),
                oldType: "datetime(6)",
                oldNullable: true,
                oldComment: "最新一筆跟進紀錄的建立時間（UTC）；由跟進紀錄重算");

            migrationBuilder.AlterColumn<DateOnly>(
                name: "NextFollowUpOn",
                table: "project_followups",
                type: "date",
                nullable: true,
                comment: "下次聯絡日（台灣日期）",
                oldClrType: typeof(DateOnly),
                oldType: "date",
                oldNullable: true,
                oldComment: "約定日期（台灣日期）");

            migrationBuilder.AlterColumn<string>(
                name: "NextAction",
                table: "project_followups",
                type: "varchar(200)",
                maxLength: 200,
                nullable: true,
                comment: "下次要做的事",
                oldClrType: typeof(string),
                oldType: "varchar(200)",
                oldMaxLength: 200,
                oldNullable: true,
                oldComment: "約定事項")
                .Annotation("MySql:CharSet", "utf8mb4")
                .OldAnnotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AlterColumn<DateTimeOffset>(
                name: "CreatedAt",
                table: "project_followups",
                type: "datetime(6)",
                nullable: false,
                comment: "建立時間戳記（UTC）",
                oldClrType: typeof(DateTimeOffset),
                oldType: "datetime(6)",
                oldComment: "建立時間戳記（UTC）；「最新一筆」的排序依據");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "OccurredAt",
                table: "project_followups",
                type: "datetime(6)",
                nullable: false,
                defaultValue: new DateTimeOffset(new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)),
                comment: "互動發生時間（UTC）");

            migrationBuilder.Sql("UPDATE project_followups SET OccurredAt = CreatedAt;");

            migrationBuilder.CreateIndex(
                name: "IX_project_followups_CompanyId_OccurredAt",
                table: "project_followups",
                columns: new[] { "CompanyId", "OccurredAt" });

            migrationBuilder.CreateIndex(
                name: "IX_project_followups_CompanyId_ProjectId_IsDeleted_OccurredAt",
                table: "project_followups",
                columns: new[] { "CompanyId", "ProjectId", "IsDeleted", "OccurredAt" });

            migrationBuilder.DropIndex(
                name: "IX_project_followups_CompanyId_CreatedAt",
                table: "project_followups");

            migrationBuilder.DropIndex(
                name: "IX_project_followups_CompanyId_ProjectId_IsDeleted_CreatedAt",
                table: "project_followups");
        }
    }
}
