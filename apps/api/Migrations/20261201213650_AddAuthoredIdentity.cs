using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fenwick.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddAuthoredIdentity : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AuthoredIdentities",
                columns: table => new
                {
                    AuthoredIdentityId = table.Column<Guid>(type: "uuid", nullable: false),
                    OriginCharacterId = table.Column<Guid>(type: "uuid", nullable: false),
                    AdultCharacterId = table.Column<Guid>(type: "uuid", nullable: false),
                    AuthoredByUserId = table.Column<string>(type: "text", nullable: true),
                    Note = table.Column<string>(type: "text", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AuthoredIdentities", x => x.AuthoredIdentityId);
                    table.ForeignKey(
                        name: "FK_AuthoredIdentities_Characters_AdultCharacterId",
                        column: x => x.AdultCharacterId,
                        principalTable: "Characters",
                        principalColumn: "CharacterId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AuthoredIdentities_Characters_OriginCharacterId",
                        column: x => x.OriginCharacterId,
                        principalTable: "Characters",
                        principalColumn: "CharacterId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AuthoredIdentities_AdultCharacterId",
                table: "AuthoredIdentities",
                column: "AdultCharacterId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AuthoredIdentities_OriginCharacterId",
                table: "AuthoredIdentities",
                column: "OriginCharacterId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AuthoredIdentities");
        }
    }
}
