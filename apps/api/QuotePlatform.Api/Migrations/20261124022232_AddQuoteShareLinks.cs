using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace QuotePlatform.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddQuoteShareLinks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_notifications_Type",
                table: "notifications");

            migrationBuilder.AlterTable(
                name: "notifications",
                comment: "站內通知（跟進到期與客戶線上簽回提醒）；同一收件人、類型、專案、日期只有一則",
                oldComment: "站內通知（跟進到期提醒）；同一收件人、類型、專案、到期日只有一則")
                .Annotation("MySql:CharSet", "utf8mb4")
                .OldAnnotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AlterColumn<string>(
                name: "Type",
                table: "notifications",
                type: "varchar(30)",
                maxLength: 30,
                nullable: false,
                comment: "通知類型（followup_due 跟進到期 / quote_client_accepted 客戶簽回 / quote_client_rejected 客戶婉拒）",
                oldClrType: typeof(string),
                oldType: "varchar(30)",
                oldMaxLength: 30,
                oldComment: "通知類型（followup_due 跟進到期）")
                .Annotation("MySql:CharSet", "utf8mb4")
                .OldAnnotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "quote_share_links",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false, comment: "分享連結唯一識別碼", collation: "ascii_general_ci"),
                    CompanyId = table.Column<Guid>(type: "char(36)", nullable: false, comment: "所屬公司識別碼", collation: "ascii_general_ci"),
                    QuoteId = table.Column<Guid>(type: "char(36)", nullable: false, comment: "對應報價單識別碼", collation: "ascii_general_ci"),
                    TokenHash = table.Column<string>(type: "char(64)", fixedLength: true, maxLength: 64, nullable: false, comment: "分享權杖 SHA-256 雜湊值")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    TokenPrefix = table.Column<string>(type: "varchar(12)", maxLength: 12, nullable: false, comment: "分享權杖前 8 碼識別前綴")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    PinHash = table.Column<string>(type: "varchar(160)", maxLength: 160, nullable: true, comment: "選填存取驗證碼之加鹽雜湊")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    AllowRespond = table.Column<bool>(type: "tinyint(1)", nullable: false, defaultValue: true, comment: "是否允許客戶線上簽回或婉拒"),
                    ExpiresAt = table.Column<DateTimeOffset>(type: "datetime(6)", nullable: false, comment: "連結到期時間戳記（UTC）"),
                    RevokedAt = table.Column<DateTimeOffset>(type: "datetime(6)", nullable: true, comment: "手動撤銷時間戳記（UTC）"),
                    ViewCount = table.Column<int>(type: "int", nullable: false, comment: "客戶開啟檢視累計次數"),
                    FirstViewedAt = table.Column<DateTimeOffset>(type: "datetime(6)", nullable: true, comment: "首次開啟檢視時間戳記（UTC）"),
                    LastViewedAt = table.Column<DateTimeOffset>(type: "datetime(6)", nullable: true, comment: "最後開啟檢視時間戳記（UTC）"),
                    LastViewedIp = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: true, comment: "最後開啟檢視之來源 IP 位址")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    RespondedAction = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: true, comment: "客戶回覆結果（accepted 簽回接受 / rejected 婉拒）")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    RespondedAt = table.Column<DateTimeOffset>(type: "datetime(6)", nullable: true, comment: "客戶回覆時間戳記（UTC）"),
                    ResponderName = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: true, comment: "客戶簽核人姓名")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    ResponderTitle = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: true, comment: "客戶簽核人職稱或部門")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    ResponderNote = table.Column<string>(type: "text", nullable: true, comment: "客戶簽回備註或婉拒意見")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    ResponderIp = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: true, comment: "客戶簽核來源 IP 位址")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    SignatureDataUrl = table.Column<string>(type: "mediumtext", nullable: true, comment: "客戶手寫簽名 PNG Data URL")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    CreatedBy = table.Column<Guid>(type: "char(36)", nullable: false, comment: "建立連結之內部使用者識別碼", collation: "ascii_general_ci"),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetime(6)", nullable: false, comment: "建立時間戳記（UTC）")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_quote_share_links", x => x.Id);
                    table.CheckConstraint("CK_quote_share_links_RespondedAction", "RespondedAction IS NULL OR RespondedAction IN ('accepted', 'rejected')");
                    table.ForeignKey(
                        name: "FK_quote_share_links_companies_CompanyId",
                        column: x => x.CompanyId,
                        principalTable: "companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_quote_share_links_quotes_QuoteId",
                        column: x => x.QuoteId,
                        principalTable: "quotes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                },
                comment: "報價單客戶免登入檢視與線上簽回連結紀錄檔（僅存權杖雜湊與簽核存證）")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddCheckConstraint(
                name: "CK_notifications_Type",
                table: "notifications",
                sql: "Type IN ('followup_due', 'quote_client_accepted', 'quote_client_rejected')");

            migrationBuilder.CreateIndex(
                name: "IX_quote_share_links_CompanyId_QuoteId_CreatedAt",
                table: "quote_share_links",
                columns: new[] { "CompanyId", "QuoteId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_quote_share_links_QuoteId",
                table: "quote_share_links",
                column: "QuoteId");

            migrationBuilder.CreateIndex(
                name: "IX_quote_share_links_TokenHash",
                table: "quote_share_links",
                column: "TokenHash",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "quote_share_links");

            migrationBuilder.DropCheckConstraint(
                name: "CK_notifications_Type",
                table: "notifications");

            migrationBuilder.AlterTable(
                name: "notifications",
                comment: "站內通知（跟進到期提醒）；同一收件人、類型、專案、到期日只有一則",
                oldComment: "站內通知（跟進到期與客戶線上簽回提醒）；同一收件人、類型、專案、日期只有一則")
                .Annotation("MySql:CharSet", "utf8mb4")
                .OldAnnotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AlterColumn<string>(
                name: "Type",
                table: "notifications",
                type: "varchar(30)",
                maxLength: 30,
                nullable: false,
                comment: "通知類型（followup_due 跟進到期）",
                oldClrType: typeof(string),
                oldType: "varchar(30)",
                oldMaxLength: 30,
                oldComment: "通知類型（followup_due 跟進到期 / quote_client_accepted 客戶簽回 / quote_client_rejected 客戶婉拒）")
                .Annotation("MySql:CharSet", "utf8mb4")
                .OldAnnotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddCheckConstraint(
                name: "CK_notifications_Type",
                table: "notifications",
                sql: "Type IN ('followup_due')");
        }
    }
}
