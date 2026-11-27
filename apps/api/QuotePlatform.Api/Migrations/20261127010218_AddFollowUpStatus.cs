using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace QuotePlatform.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddFollowUpStatus : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterTable(
                name: "notifications",
                comment: "站內通知（跟進到期與客戶線上簽回提醒）；同一收件人、類型、專案、日期與來源紀錄只有一則",
                oldComment: "站內通知（跟進到期與客戶線上簽回提醒）；同一收件人、類型、專案、日期只有一則")
                .Annotation("MySql:CharSet", "utf8mb4")
                .OldAnnotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AlterColumn<DateOnly>(
                name: "NextFollowUpOn",
                table: "projects",
                type: "date",
                nullable: true,
                comment: "下次聯絡日（台灣日期）；所有待處理跟進紀錄中最早的約定日期，沒有待處理時為 NULL",
                oldClrType: typeof(DateOnly),
                oldType: "date",
                oldNullable: true,
                oldComment: "下次聯絡日（台灣日期）；最新一筆未填或已按不用跟進時為 NULL");

            migrationBuilder.AlterColumn<DateOnly>(
                name: "NextFollowUpOn",
                table: "project_followups",
                type: "date",
                nullable: true,
                comment: "約定日期（台灣日期）；沒有日期的紀錄只是單純記錄",
                oldClrType: typeof(DateOnly),
                oldType: "date",
                oldNullable: true,
                oldComment: "約定日期（台灣日期）");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "CompletedAt",
                table: "project_followups",
                type: "datetime(6)",
                nullable: true,
                comment: "標示完成的時間戳記（UTC）；NULL 表示待處理、單純記錄或舊資料轉入");

            migrationBuilder.AddColumn<Guid>(
                name: "CompletedBy",
                table: "project_followups",
                type: "char(36)",
                nullable: true,
                comment: "標示完成的使用者識別碼",
                collation: "ascii_general_ci");

            migrationBuilder.AddColumn<string>(
                name: "Status",
                table: "project_followups",
                type: "varchar(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "done",
                comment: "處理狀態（pending 待處理 / done 已完成）；沒有約定日期時固定為 done")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AlterColumn<DateOnly>(
                name: "DueOn",
                table: "notifications",
                type: "date",
                nullable: false,
                comment: "觸發通知的日期（台灣日期）；跟進到期為待辦的約定日期",
                oldClrType: typeof(DateOnly),
                oldType: "date",
                oldComment: "觸發通知的下次聯絡日（台灣日期）");

            migrationBuilder.AddColumn<Guid>(
                name: "SourceId",
                table: "notifications",
                type: "char(36)",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                comment: "來源紀錄識別碼；跟進到期通知為跟進紀錄，其他通知為空識別碼",
                collation: "ascii_general_ci");

            migrationBuilder.CreateIndex(
                name: "IX_project_followups_CompanyId_Status_NextFollowUpOn",
                table: "project_followups",
                columns: new[] { "CompanyId", "Status", "NextFollowUpOn" });

            migrationBuilder.AddCheckConstraint(
                name: "CK_project_followups_Status",
                table: "project_followups",
                sql: "Status IN ('pending', 'done')");

            // 舊規則：專案只有「最新一筆有約定日期、沒被按不用跟進」的那筆是待辦，其餘都視為當時就處理完了。
            // 照這個規則轉換，專案的下次聯絡日（projects.NextFollowUpOn）與轉換前完全一致，也不會讓歷史紀錄全部變成逾期。
            // 用視窗函數的衍生表：它一定會先具體化，才能在同一個 UPDATE 裡讀寫同一張表（否則 MariaDB 1093）。
            migrationBuilder.Sql("""
                UPDATE project_followups f
                JOIN (
                    SELECT Id, ROW_NUMBER() OVER (PARTITION BY ProjectId ORDER BY CreatedAt DESC, Id DESC) AS rn
                    FROM project_followups WHERE IsDeleted = 0
                ) latest ON latest.Id = f.Id AND latest.rn = 1
                SET f.Status = 'pending'
                WHERE f.NextFollowUpOn IS NOT NULL AND f.NextDismissedAt IS NULL;
                """);

            // 「不用跟進」就是一筆提早完成的待辦。
            migrationBuilder.Sql("UPDATE project_followups SET CompletedAt = NextDismissedAt, CompletedBy = NextDismissedBy WHERE NextDismissedAt IS NOT NULL;");

            // 既有的跟進到期通知改掛到它對應的那筆待辦；對不上的（已經作廢）直接刪除。
            migrationBuilder.Sql("""
                UPDATE notifications n
                JOIN project_followups f ON f.ProjectId = n.ProjectId AND f.Status = 'pending' AND f.NextFollowUpOn = n.DueOn AND f.IsDeleted = 0
                SET n.SourceId = f.Id
                WHERE n.Type = 'followup_due';
                """);
            migrationBuilder.Sql("DELETE FROM notifications WHERE Type = 'followup_due' AND SourceId = '00000000-0000-0000-0000-000000000000';");

            // 舊的唯一索引以 UserId 開頭，users 外鍵借用它；必須先建好新索引才能刪舊的（MariaDB 1553）。
            migrationBuilder.CreateIndex(
                name: "IX_notifications_UserId_Type_ProjectId_DueOn_SourceId",
                table: "notifications",
                columns: new[] { "UserId", "Type", "ProjectId", "DueOn", "SourceId" },
                unique: true);

            migrationBuilder.DropIndex(
                name: "IX_notifications_UserId_Type_ProjectId_DueOn",
                table: "notifications");

            migrationBuilder.DropColumn(
                name: "NextDismissedAt",
                table: "project_followups");

            migrationBuilder.DropColumn(
                name: "NextDismissedBy",
                table: "project_followups");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_project_followups_CompanyId_Status_NextFollowUpOn",
                table: "project_followups");

            migrationBuilder.DropCheckConstraint(
                name: "CK_project_followups_Status",
                table: "project_followups");

            // 舊唯一索引不含來源紀錄：同一專案、同一天的多筆通知只留一則。先建舊索引再刪新的（users 外鍵借用它）。
            migrationBuilder.Sql("""
                DELETE n FROM notifications n
                JOIN notifications m ON m.UserId = n.UserId AND m.Type = n.Type AND m.ProjectId = n.ProjectId AND m.DueOn = n.DueOn AND m.Id < n.Id;
                """);
            migrationBuilder.CreateIndex(
                name: "IX_notifications_UserId_Type_ProjectId_DueOn",
                table: "notifications",
                columns: new[] { "UserId", "Type", "ProjectId", "DueOn" },
                unique: true);

            migrationBuilder.DropIndex(
                name: "IX_notifications_UserId_Type_ProjectId_DueOn_SourceId",
                table: "notifications");

            migrationBuilder.DropColumn(
                name: "CompletedAt",
                table: "project_followups");

            migrationBuilder.DropColumn(
                name: "CompletedBy",
                table: "project_followups");

            migrationBuilder.DropColumn(
                name: "Status",
                table: "project_followups");

            migrationBuilder.DropColumn(
                name: "SourceId",
                table: "notifications");

            migrationBuilder.AlterTable(
                name: "notifications",
                comment: "站內通知（跟進到期與客戶線上簽回提醒）；同一收件人、類型、專案、日期只有一則",
                oldComment: "站內通知（跟進到期與客戶線上簽回提醒）；同一收件人、類型、專案、日期與來源紀錄只有一則")
                .Annotation("MySql:CharSet", "utf8mb4")
                .OldAnnotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AlterColumn<DateOnly>(
                name: "NextFollowUpOn",
                table: "projects",
                type: "date",
                nullable: true,
                comment: "下次聯絡日（台灣日期）；最新一筆未填或已按不用跟進時為 NULL",
                oldClrType: typeof(DateOnly),
                oldType: "date",
                oldNullable: true,
                oldComment: "下次聯絡日（台灣日期）；所有待處理跟進紀錄中最早的約定日期，沒有待處理時為 NULL");

            migrationBuilder.AlterColumn<DateOnly>(
                name: "NextFollowUpOn",
                table: "project_followups",
                type: "date",
                nullable: true,
                comment: "約定日期（台灣日期）",
                oldClrType: typeof(DateOnly),
                oldType: "date",
                oldNullable: true,
                oldComment: "約定日期（台灣日期）；沒有日期的紀錄只是單純記錄");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "NextDismissedAt",
                table: "project_followups",
                type: "datetime(6)",
                nullable: true,
                comment: "按「不用跟進」的時間（UTC）；NULL 表示仍需提醒");

            migrationBuilder.AddColumn<Guid>(
                name: "NextDismissedBy",
                table: "project_followups",
                type: "char(36)",
                nullable: true,
                comment: "按「不用跟進」的使用者識別碼",
                collation: "ascii_general_ci");

            migrationBuilder.AlterColumn<DateOnly>(
                name: "DueOn",
                table: "notifications",
                type: "date",
                nullable: false,
                comment: "觸發通知的下次聯絡日（台灣日期）",
                oldClrType: typeof(DateOnly),
                oldType: "date",
                oldComment: "觸發通知的日期（台灣日期）；跟進到期為待辦的約定日期");

            // 「不用跟進」的紀錄無法還原：已完成的紀錄一律視為已處理，不補回按下的時間與人。
        }
    }
}
