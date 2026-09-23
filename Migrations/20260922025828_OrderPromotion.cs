using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RestroSync.Migrations
{
    /// <inheritdoc />
    public partial class OrderPromotion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "PromotionId",
                table: "orders",
                type: "int",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_orders_PromotionId",
                table: "orders",
                column: "PromotionId");

            migrationBuilder.AddForeignKey(
                name: "FK_orders_promotions_PromotionId",
                table: "orders",
                column: "PromotionId",
                principalTable: "promotions",
                principalColumn: "PromotionId",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_orders_promotions_PromotionId",
                table: "orders");

            migrationBuilder.DropIndex(
                name: "IX_orders_PromotionId",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "PromotionId",
                table: "orders");
        }
    }
}
