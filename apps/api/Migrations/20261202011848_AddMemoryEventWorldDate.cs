using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fenwick.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddMemoryEventWorldDate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Events written before this field existed are anchored at the world epoch, so they are
            // recalled at the default world date and hidden only if the clock is wound back before it.
            migrationBuilder.AddColumn<DateOnly>(
                name: "WorldDate",
                table: "MemoryEvents",
                type: "date",
                nullable: false,
                defaultValue: new DateOnly(2026, 12, 1));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "WorldDate",
                table: "MemoryEvents");
        }
    }
}
