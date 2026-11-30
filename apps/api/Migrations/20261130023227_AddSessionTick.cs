using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fenwick.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddSessionTick : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "Tick",
                table: "Sessions",
                type: "integer",
                nullable: false,
                defaultValue: 0);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Tick",
                table: "Sessions");
        }
    }
}
