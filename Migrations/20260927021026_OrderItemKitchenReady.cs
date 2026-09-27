using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RestroSync.Migrations
{
    /// <summary>
    /// Adds <c>order_items.KitchenReadyAt</c> — the kitchen's per-line "this dish is done" stamp, so a
    /// dish ordered after the kitchen already finished a ticket shows up as new work instead of
    /// riding along as ready.
    ///
    /// The body is hand-written on purpose. Scaffolding also emits DropTable statements for the
    /// supplier planning / AP / transfers tables (<c>supplier_prices</c>, <c>supplier_invoices</c>,
    /// <c>purchase_requests</c>, <c>inventory_transfers</c> and their columns) because those entities
    /// are no longer in the compiled model, but the tables are live in the database. Only the new
    /// column is applied here; the orphaned tables are left untouched.
    /// </summary>
    public partial class OrderItemKitchenReady : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "KitchenReadyAt",
                table: "order_items",
                type: "datetime(6)",
                nullable: true);

            // Tickets that already left the board were cooked before this column existed. Stamping
            // them keeps them from reappearing on the kitchen board as unfinished work.
            migrationBuilder.Sql(@"
UPDATE order_items oi
JOIN orders o ON o.OrderId = oi.OrderId
SET oi.KitchenReadyAt = COALESCE(o.PaidAt, o.CreatedAt)
WHERE o.Status IN ('Ready', 'Served', 'Paid', 'Completed');");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "KitchenReadyAt",
                table: "order_items");
        }
    }
}
