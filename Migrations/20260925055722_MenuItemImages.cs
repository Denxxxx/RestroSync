using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RestroSync.Migrations
{
    /// <inheritdoc />
    public partial class MenuItemImages : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "MenuImgPublicId",
                table: "menu_items",
                type: "varchar(200)",
                maxLength: 200,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "MenuImgPublicId",
                table: "menu_items");
        }
    }
}
