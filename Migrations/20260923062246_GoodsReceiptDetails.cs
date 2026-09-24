using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RestroSync.Migrations
{
    /// <inheritdoc />
    public partial class GoodsReceiptDetails : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "AmountPaid",
                table: "receivings",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<DateTime>(
                name: "PaidAt",
                table: "receivings",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PaymentStatus",
                table: "receivings",
                type: "varchar(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "UNPAID")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "SupplierInvoiceNumber",
                table: "receivings",
                type: "varchar(100)",
                maxLength: 100,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            // Receivings booked in before this column existed must read as unpaid, otherwise the
            // payment filter and the unpaid-balance totals would silently ignore them.
            migrationBuilder.Sql("UPDATE `receivings` SET `PaymentStatus` = 'UNPAID' WHERE `PaymentStatus` IS NULL OR `PaymentStatus` = '';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AmountPaid",
                table: "receivings");

            migrationBuilder.DropColumn(
                name: "PaidAt",
                table: "receivings");

            migrationBuilder.DropColumn(
                name: "PaymentStatus",
                table: "receivings");

            migrationBuilder.DropColumn(
                name: "SupplierInvoiceNumber",
                table: "receivings");
        }
    }
}
