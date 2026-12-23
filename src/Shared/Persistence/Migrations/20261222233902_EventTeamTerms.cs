using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Mgo2Server.Shared.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class EventTeamTerms : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "clan_id",
                table: "event_teams",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "clan_name",
                table: "event_teams",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<int>(
                name: "level_limit_base",
                table: "event_teams",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "level_limit_tolerance",
                table: "event_teams",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "stance",
                table: "event_teams",
                type: "integer",
                nullable: false,
                defaultValue: 0);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "clan_id",
                table: "event_teams");

            migrationBuilder.DropColumn(
                name: "clan_name",
                table: "event_teams");

            migrationBuilder.DropColumn(
                name: "level_limit_base",
                table: "event_teams");

            migrationBuilder.DropColumn(
                name: "level_limit_tolerance",
                table: "event_teams");

            migrationBuilder.DropColumn(
                name: "stance",
                table: "event_teams");
        }
    }
}
