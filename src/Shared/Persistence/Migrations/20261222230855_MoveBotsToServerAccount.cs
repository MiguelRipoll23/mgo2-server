using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Mgo2Server.Shared.Persistence.Migrations
{
    /// <summary>
    /// Moves the bots' characters from the account they had of their own to the server
    /// account, the one that owns the dedicated hosts' characters, and retires theirs.
    /// </summary>
    public partial class MoveBotsToServerAccount : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // The server account's name is a deployment's choice, so it is found by the
            // hosts' characters it owns.
            migrationBuilder.Sql(
                """
                UPDATE characters AS bot
                SET account_id = host.account_id
                FROM (
                    SELECT account_id
                    FROM characters
                    WHERE name LIKE 'server%' AND comment = 'Gameplay server'
                    ORDER BY id
                    LIMIT 1
                ) AS host
                WHERE bot.account_id = (SELECT id FROM accounts WHERE display_name = 'mgo2-bots');
                """);

            // A database that never ran a dedicated host has no such account yet, so the
            // bots' own becomes it under the default name.
            migrationBuilder.Sql(
                """
                UPDATE accounts AS bots
                SET display_name = 'server'
                WHERE bots.display_name = 'mgo2-bots'
                    AND EXISTS (SELECT 1 FROM characters WHERE account_id = bots.id)
                    AND NOT EXISTS (SELECT 1 FROM accounts WHERE display_name = 'server');
                """);

            migrationBuilder.Sql(
                """
                DELETE FROM accounts AS bots
                WHERE bots.display_name = 'mgo2-bots'
                    AND NOT EXISTS (SELECT 1 FROM characters WHERE account_id = bots.id);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The bots play the same from either account, so they stay where they are.
        }
    }
}
