using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace QuotePlatform.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddWarrantyPromissoryNote : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "HasPromissoryNote",
                table: "project_warranties",
                type: "tinyint(1)",
                nullable: false,
                defaultValue: false,
                comment: "是否附銀行本票（保固保證本票），保固結束後要向客戶取回");

            migrationBuilder.AddColumn<decimal>(
                name: "PromissoryNoteAmount",
                table: "project_warranties",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: true,
                comment: "本票金額（選填）");

            migrationBuilder.AddColumn<Guid>(
                name: "PromissoryNoteReturnedBy",
                table: "project_warranties",
                type: "char(36)",
                nullable: true,
                comment: "登記本票取回的使用者識別碼",
                collation: "ascii_general_ci");

            migrationBuilder.AddColumn<DateOnly>(
                name: "PromissoryNoteReturnedOn",
                table: "project_warranties",
                type: "date",
                nullable: true,
                comment: "本票取回日期（台灣日期）；NULL 表示尚未取回");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "HasPromissoryNote",
                table: "project_warranties");

            migrationBuilder.DropColumn(
                name: "PromissoryNoteAmount",
                table: "project_warranties");

            migrationBuilder.DropColumn(
                name: "PromissoryNoteReturnedBy",
                table: "project_warranties");

            migrationBuilder.DropColumn(
                name: "PromissoryNoteReturnedOn",
                table: "project_warranties");
        }
    }
}
