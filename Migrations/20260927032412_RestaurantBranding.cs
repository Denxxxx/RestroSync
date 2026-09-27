using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RestroSync.Migrations
{
    /// <summary>
    /// Adds the branch's sidebar branding: <c>restaurants.LogoUrl</c> (the uploaded logo — null while
    /// the branch shows the RestroSync default) and <c>restaurants.LogoPublicId</c> (its Cloudinary
    /// public id, kept so a replace or a remove can delete the asset it replaced).
    ///
    /// The body is hand-written on purpose. Scaffolding also emits DropTable / DropColumn statements for
    /// the supplier planning / AP / transfers tables (<c>supplier_prices</c>, <c>supplier_invoices</c>,
    /// <c>purchase_requests</c>, <c>inventory_transfers</c> and their columns) because those entities
    /// are no longer in the compiled model while the tables are live in the database. Only the two new
    /// columns are applied here.
    /// </summary>
    public partial class RestaurantBranding : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "LogoPublicId",
                table: "restaurants",
                type: "varchar(200)",
                maxLength: 200,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "LogoUrl",
                table: "restaurants",
                type: "varchar(500)",
                maxLength: 500,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "LogoPublicId",
                table: "restaurants");

            migrationBuilder.DropColumn(
                name: "LogoUrl",
                table: "restaurants");
        }
    }
}
