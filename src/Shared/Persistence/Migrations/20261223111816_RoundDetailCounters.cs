using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Mgo2Server.Shared.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RoundDetailCounters : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "completed",
                table: "round_reports",
                type: "boolean",
                nullable: true);

            migrationBuilder.AddColumn<short?[]>(
                name: "detail_counters",
                table: "round_reports",
                type: "smallint[]",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "completed",
                table: "round_reports");

            migrationBuilder.DropColumn(
                name: "detail_counters",
                table: "round_reports");
        }
    }
}
