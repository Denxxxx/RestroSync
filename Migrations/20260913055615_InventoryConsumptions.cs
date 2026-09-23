using System;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RestroSync.Migrations
{
    /// <inheritdoc />
    public partial class InventoryConsumptions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "inventory_consumptions",
                columns: table => new
                {
                    ConsumptionId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.IdentityColumn),
                    RestaurantId = table.Column<int>(type: "int", nullable: false),
                    OrderId = table.Column<int>(type: "int", nullable: false),
                    OrderItemId = table.Column<int>(type: "int", nullable: false),
                    MenuItemId = table.Column<int>(type: "int", nullable: false),
                    InventoryId = table.Column<int>(type: "int", nullable: false),
                    InvBatchId = table.Column<int>(type: "int", nullable: false),
                    QuantityConsumed = table.Column<int>(type: "int", nullable: false),
                    UnitCost = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    TotalCost = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_inventory_consumptions", x => x.ConsumptionId);
                    table.ForeignKey(
                        name: "FK_inventory_consumptions_inventory_InventoryId",
                        column: x => x.InventoryId,
                        principalTable: "inventory",
                        principalColumn: "InventoryId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_inventory_consumptions_inventory_batches_InvBatchId",
                        column: x => x.InvBatchId,
                        principalTable: "inventory_batches",
                        principalColumn: "InvBatchId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_inventory_consumptions_menu_items_MenuItemId",
                        column: x => x.MenuItemId,
                        principalTable: "menu_items",
                        principalColumn: "MenuItemId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_inventory_consumptions_order_items_OrderItemId",
                        column: x => x.OrderItemId,
                        principalTable: "order_items",
                        principalColumn: "OrderItemId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_inventory_consumptions_orders_OrderId",
                        column: x => x.OrderId,
                        principalTable: "orders",
                        principalColumn: "OrderId",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_inventory_consumptions_restaurants_RestaurantId",
                        column: x => x.RestaurantId,
                        principalTable: "restaurants",
                        principalColumn: "RestaurantId",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "IX_inventory_batches_RestaurantId_InventoryId_ExpDate",
                table: "inventory_batches",
                columns: new[] { "RestaurantId", "InventoryId", "ExpDate" });

            // The composite index starts with RestaurantId and so serves the restaurant FK;
            // drop the now-redundant single-column index only AFTER the replacement exists
            // (MySQL refuses to drop an index still needed by a foreign key).
            migrationBuilder.DropIndex(
                name: "IX_inventory_batches_RestaurantId",
                table: "inventory_batches");

            migrationBuilder.CreateIndex(
                name: "IX_inventory_consumptions_InvBatchId",
                table: "inventory_consumptions",
                column: "InvBatchId");

            migrationBuilder.CreateIndex(
                name: "IX_inventory_consumptions_InventoryId",
                table: "inventory_consumptions",
                column: "InventoryId");

            migrationBuilder.CreateIndex(
                name: "IX_inventory_consumptions_MenuItemId",
                table: "inventory_consumptions",
                column: "MenuItemId");

            migrationBuilder.CreateIndex(
                name: "IX_inventory_consumptions_OrderId",
                table: "inventory_consumptions",
                column: "OrderId");

            migrationBuilder.CreateIndex(
                name: "IX_inventory_consumptions_OrderItemId_InvBatchId",
                table: "inventory_consumptions",
                columns: new[] { "OrderItemId", "InvBatchId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_inventory_consumptions_RestaurantId_InventoryId_CreatedAt",
                table: "inventory_consumptions",
                columns: new[] { "RestaurantId", "InventoryId", "CreatedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "inventory_consumptions");

            // Recreate the single-column FK index BEFORE dropping the composite one.
            migrationBuilder.CreateIndex(
                name: "IX_inventory_batches_RestaurantId",
                table: "inventory_batches",
                column: "RestaurantId");

            migrationBuilder.DropIndex(
                name: "IX_inventory_batches_RestaurantId_InventoryId_ExpDate",
                table: "inventory_batches");
        }
    }
}
