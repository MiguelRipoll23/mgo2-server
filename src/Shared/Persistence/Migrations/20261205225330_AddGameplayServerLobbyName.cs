using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Mgo2Server.Shared.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddGameplayServerLobbyName : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "control_address",
                table: "gameplay_server_settings");

            migrationBuilder.DropColumn(
                name: "control_port",
                table: "gameplay_server_settings");

            migrationBuilder.AddColumn<string>(
                name: "lobby_name",
                table: "gameplay_server_settings",
                type: "character varying(32)",
                maxLength: 32,
                nullable: false,
                defaultValue: "");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "lobby_name",
                table: "gameplay_server_settings");

            migrationBuilder.AddColumn<string>(
                name: "control_address",
                table: "gameplay_server_settings",
                type: "character varying(64)",
                maxLength: 64,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<int>(
                name: "control_port",
                table: "gameplay_server_settings",
                type: "integer",
                nullable: false,
                defaultValue: 0);
        }
    }
}
