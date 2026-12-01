using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fenwick.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddBirthdayAndWorldDate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Add the new intrinsic columns first, so we can back-fill them from the old Age before it
            // is dropped. Birthday is nullable (unknown age stays fail-safe/locked); OriginatesAsMinor
            // defaults to false and is set true below for anyone who was a minor.
            migrationBuilder.AddColumn<DateOnly>(
                name: "Birthday",
                table: "Characters",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "OriginatesAsMinor",
                table: "Characters",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            // Back-fill: anchor each known age at the world epoch (2026-12-01) as a birthday, and set
            // the calendar-immune minor marker from the old age. Rows with a null Age keep a null
            // birthday and OriginatesAsMinor = false, which the gate still locks down (unknown age).
            migrationBuilder.Sql(
                """
                UPDATE "Characters"
                SET "Birthday" = (DATE '2026-12-01' - ("Age" * INTERVAL '1 year'))::date,
                    "OriginatesAsMinor" = ("Age" < 18)
                WHERE "Age" IS NOT NULL;
                """);

            // Now the old age columns can go.
            migrationBuilder.DropColumn(
                name: "Age",
                table: "Characters");

            migrationBuilder.DropColumn(
                name: "MinAge",
                table: "CharacterRatingRules");

            // Every session gets a calendar day; existing rows start at the world epoch to match the
            // entity's default.
            migrationBuilder.AddColumn<DateOnly>(
                name: "WorldDate",
                table: "Sessions",
                type: "date",
                nullable: false,
                defaultValue: new DateOnly(2026, 12, 1));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "WorldDate",
                table: "Sessions");

            migrationBuilder.DropColumn(
                name: "Birthday",
                table: "Characters");

            migrationBuilder.DropColumn(
                name: "OriginatesAsMinor",
                table: "Characters");

            migrationBuilder.AddColumn<int>(
                name: "Age",
                table: "Characters",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "MinAge",
                table: "CharacterRatingRules",
                type: "integer",
                nullable: true);
        }
    }
}
