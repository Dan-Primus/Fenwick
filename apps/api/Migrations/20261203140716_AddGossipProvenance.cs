using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fenwick.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddGossipProvenance : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "HeardFromCharacterId",
                table: "MemoryEvents",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Hops",
                table: "MemoryEvents",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<Guid>(
                name: "RumorId",
                table: "MemoryEvents",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_MemoryEvents_SessionId_Kind",
                table: "MemoryEvents",
                columns: new[] { "SessionId", "Kind" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_MemoryEvents_SessionId_Kind",
                table: "MemoryEvents");

            migrationBuilder.DropColumn(
                name: "HeardFromCharacterId",
                table: "MemoryEvents");

            migrationBuilder.DropColumn(
                name: "Hops",
                table: "MemoryEvents");

            migrationBuilder.DropColumn(
                name: "RumorId",
                table: "MemoryEvents");
        }
    }
}
