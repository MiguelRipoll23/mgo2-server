using System;
using Mgo2Server.Shared.Persistence.Migrations.Seeds;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Mgo2Server.Shared.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RewardShop : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "shop_items",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false),
                    gear_slot = table.Column<int>(type: "integer", nullable: false),
                    color = table.Column<int>(type: "integer", nullable: false),
                    name = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    info = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                    icon = table.Column<int>(type: "integer", nullable: false),
                    cost = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_shop_items", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "shop_slots",
                columns: table => new
                {
                    gear_slot = table.Column<int>(type: "integer", nullable: false),
                    name = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    info = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_shop_slots", x => x.gear_slot);
                });

            migrationBuilder.CreateTable(
                name: "character_shop_skins",
                columns: table => new
                {
                    character_id = table.Column<int>(type: "integer", nullable: false),
                    skin_index = table.Column<int>(type: "integer", nullable: false),
                    item_id = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_character_shop_skins", x => new { x.character_id, x.skin_index });
                    table.ForeignKey(
                        name: "FK_character_shop_skins_characters_character_id",
                        column: x => x.character_id,
                        principalTable: "characters",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_character_shop_skins_shop_items_item_id",
                        column: x => x.item_id,
                        principalTable: "shop_items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "shop_purchases",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    account_id = table.Column<int>(type: "integer", nullable: false),
                    item_id = table.Column<int>(type: "integer", nullable: false),
                    cost = table.Column<int>(type: "integer", nullable: false),
                    purchased_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_shop_purchases", x => x.id);
                    table.ForeignKey(
                        name: "FK_shop_purchases_accounts_account_id",
                        column: x => x.account_id,
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_shop_purchases_shop_items_item_id",
                        column: x => x.item_id,
                        principalTable: "shop_items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_character_shop_skins_item_id",
                table: "character_shop_skins",
                column: "item_id");

            migrationBuilder.CreateIndex(
                name: "IX_shop_items_gear_slot_color",
                table: "shop_items",
                columns: new[] { "gear_slot", "color" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_shop_purchases_account_id_item_id",
                table: "shop_purchases",
                columns: new[] { "account_id", "item_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_shop_purchases_item_id",
                table: "shop_purchases",
                column: "item_id");

            // The catalogue the shop opens with. An operator changes prices and offers
            // on the rows from here on.
            migrationBuilder.Sql(ShopCatalogueSeedUtils.BuildInsertStatements());
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "character_shop_skins");

            migrationBuilder.DropTable(
                name: "shop_purchases");

            migrationBuilder.DropTable(
                name: "shop_slots");

            migrationBuilder.DropTable(
                name: "shop_items");
        }
    }
}
