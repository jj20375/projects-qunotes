using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace QuotePlatform.Api.Migrations
{
    /// <inheritdoc />
    public partial class RemoveFollowUpNextAction : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 約定事項併入主旨後不再單獨存放；舊紀錄的約定事項接到內容最後，避免資料遺失。
            migrationBuilder.Sql("""
                UPDATE project_followups
                SET Content = CASE
                    WHEN Content IS NULL OR Content = '' THEN CONCAT('約定事項：', NextAction)
                    ELSE CONCAT(Content, CHAR(10 USING utf8mb4), '約定事項：', NextAction)
                END
                WHERE NextAction IS NOT NULL AND NextAction <> '';
                """);

            migrationBuilder.DropColumn(
                name: "NextAction",
                table: "project_followups");

            migrationBuilder.AlterColumn<string>(
                name: "Summary",
                table: "project_followups",
                type: "varchar(200)",
                maxLength: 200,
                nullable: false,
                comment: "主旨：約好要做的事",
                oldClrType: typeof(string),
                oldType: "varchar(200)",
                oldMaxLength: 200,
                oldComment: "主旨")
                .Annotation("MySql:CharSet", "utf8mb4")
                .OldAnnotation("MySql:CharSet", "utf8mb4");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "Summary",
                table: "project_followups",
                type: "varchar(200)",
                maxLength: 200,
                nullable: false,
                comment: "主旨",
                oldClrType: typeof(string),
                oldType: "varchar(200)",
                oldMaxLength: 200,
                oldComment: "主旨：約好要做的事")
                .Annotation("MySql:CharSet", "utf8mb4")
                .OldAnnotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "NextAction",
                table: "project_followups",
                type: "varchar(200)",
                maxLength: 200,
                nullable: true,
                comment: "約定事項")
                .Annotation("MySql:CharSet", "utf8mb4");
        }
    }
}
