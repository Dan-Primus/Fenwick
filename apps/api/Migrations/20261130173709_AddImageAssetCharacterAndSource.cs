using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fenwick.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddImageAssetCharacterAndSource : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "CharacterId",
                table: "ImageAssets",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SourceReference",
                table: "ImageAssets",
                type: "text",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_ImageAssets_CharacterId_Status",
                table: "ImageAssets",
                columns: new[] { "CharacterId", "Status" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ImageAssets_CharacterId_Status",
                table: "ImageAssets");

            migrationBuilder.DropColumn(
                name: "CharacterId",
                table: "ImageAssets");

            migrationBuilder.DropColumn(
                name: "SourceReference",
                table: "ImageAssets");
        }
    }
}
