using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Mgo2Server.Shared.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class StoreBotSeatsAndGameplayServerSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "is_bot",
                table: "game_players",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "gameplay_server_settings",
                columns: table => new
                {
                    account_name = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    room_name = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false, defaultValue: ""),
                    defaults = table.Column<string>(type: "jsonb", nullable: false, defaultValue: "{}"),
                    overrides = table.Column<string>(type: "jsonb", nullable: false, defaultValue: "{}"),
                    revision = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                    control_address = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false, defaultValue: ""),
                    control_port = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                    updated_by_account_id = table.Column<int>(type: "integer", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_gameplay_server_settings", x => x.account_name);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "gameplay_server_settings");

            migrationBuilder.DropColumn(
                name: "is_bot",
                table: "game_players");
        }
    }
}
