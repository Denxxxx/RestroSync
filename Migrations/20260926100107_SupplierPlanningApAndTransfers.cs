using System;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RestroSync.Migrations
{
    /// <inheritdoc />
    public partial class SupplierPlanningApAndTransfers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "DeliverySchedule",
                table: "suppliers",
                type: "varchar(100)",
                maxLength: 100,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "RejectReason",
                table: "receiving_items",
                type: "varchar(300)",
                maxLength: 300,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<int>(
                name: "RejectedQty",
                table: "receiving_items",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTime>(
                name: "ClosedShortAt",
                table: "purchases",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ClosedShortReason",
                table: "purchases",
                type: "varchar(300)",
                maxLength: 300,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<DateTime>(
                name: "ExpectedDeliveryDate",
                table: "purchases",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ParLevel",
                table: "inventory",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "PreferredSupplierId",
                table: "inventory",
                type: "int",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "inventory_transfers",
                columns: table => new
                {
                    TransferId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.IdentityColumn),
                    OrgId = table.Column<int>(type: "int", nullable: false),
                    FromRestaurantId = table.Column<int>(type: "int", nullable: false),
                    ToRestaurantId = table.Column<int>(type: "int", nullable: false),
                    RequestedByUserId = table.Column<int>(type: "int", nullable: false),
                    TransferNumber = table.Column<string>(type: "varchar(50)", maxLength: 50, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    Status = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    Notes = table.Column<string>(type: "varchar(300)", maxLength: 300, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    DispatchedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    ReceivedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    ReceivedByUserId = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_inventory_transfers", x => x.TransferId);
                    table.ForeignKey(
                        name: "FK_inventory_transfers_restaurants_FromRestaurantId",
                        column: x => x.FromRestaurantId,
                        principalTable: "restaurants",
                        principalColumn: "RestaurantId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_inventory_transfers_restaurants_ToRestaurantId",
                        column: x => x.ToRestaurantId,
                        principalTable: "restaurants",
                        principalColumn: "RestaurantId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_inventory_transfers_users_ReceivedByUserId",
                        column: x => x.ReceivedByUserId,
                        principalTable: "users",
                        principalColumn: "user_id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_inventory_transfers_users_RequestedByUserId",
                        column: x => x.RequestedByUserId,
                        principalTable: "users",
                        principalColumn: "user_id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "purchase_requests",
                columns: table => new
                {
                    RequestId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.IdentityColumn),
                    RestaurantId = table.Column<int>(type: "int", nullable: false),
                    RequestedByUserId = table.Column<int>(type: "int", nullable: false),
                    RequestNumber = table.Column<string>(type: "varchar(50)", maxLength: 50, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    Notes = table.Column<string>(type: "varchar(300)", maxLength: 300, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    Status = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    DecidedByUserId = table.Column<int>(type: "int", nullable: true),
                    DecidedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    DecisionNote = table.Column<string>(type: "varchar(300)", maxLength: 300, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    PurchaseId = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_purchase_requests", x => x.RequestId);
                    table.ForeignKey(
                        name: "FK_purchase_requests_purchases_PurchaseId",
                        column: x => x.PurchaseId,
                        principalTable: "purchases",
                        principalColumn: "PurchaseId",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_purchase_requests_restaurants_RestaurantId",
                        column: x => x.RestaurantId,
                        principalTable: "restaurants",
                        principalColumn: "RestaurantId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_purchase_requests_users_DecidedByUserId",
                        column: x => x.DecidedByUserId,
                        principalTable: "users",
                        principalColumn: "user_id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_purchase_requests_users_RequestedByUserId",
                        column: x => x.RequestedByUserId,
                        principalTable: "users",
                        principalColumn: "user_id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "supplier_invoices",
                columns: table => new
                {
                    SupplierInvoiceId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.IdentityColumn),
                    RestaurantId = table.Column<int>(type: "int", nullable: false),
                    SupplierId = table.Column<int>(type: "int", nullable: false),
                    PurchaseId = table.Column<int>(type: "int", nullable: true),
                    ReceivingId = table.Column<int>(type: "int", nullable: true),
                    InvoiceNumber = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    InvoiceDate = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    PaymentTermDays = table.Column<int>(type: "int", nullable: false),
                    DueDate = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    Amount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    AmountPaid = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    Status = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    Notes = table.Column<string>(type: "varchar(300)", maxLength: 300, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    PaidAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_supplier_invoices", x => x.SupplierInvoiceId);
                    table.ForeignKey(
                        name: "FK_supplier_invoices_purchases_PurchaseId",
                        column: x => x.PurchaseId,
                        principalTable: "purchases",
                        principalColumn: "PurchaseId",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_supplier_invoices_receivings_ReceivingId",
                        column: x => x.ReceivingId,
                        principalTable: "receivings",
                        principalColumn: "ReceivingId",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_supplier_invoices_restaurants_RestaurantId",
                        column: x => x.RestaurantId,
                        principalTable: "restaurants",
                        principalColumn: "RestaurantId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_supplier_invoices_suppliers_SupplierId",
                        column: x => x.SupplierId,
                        principalTable: "suppliers",
                        principalColumn: "SupplierId",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "supplier_prices",
                columns: table => new
                {
                    SupplierPriceId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.IdentityColumn),
                    RestaurantId = table.Column<int>(type: "int", nullable: false),
                    SupplierId = table.Column<int>(type: "int", nullable: false),
                    InventoryId = table.Column<int>(type: "int", nullable: false),
                    UnitCost = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    PackUnit = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    UnitsPerPack = table.Column<int>(type: "int", nullable: false),
                    MinOrderQty = table.Column<int>(type: "int", nullable: false),
                    LeadTimeDays = table.Column<int>(type: "int", nullable: false),
                    Status = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_supplier_prices", x => x.SupplierPriceId);
                    table.ForeignKey(
                        name: "FK_supplier_prices_inventory_InventoryId",
                        column: x => x.InventoryId,
                        principalTable: "inventory",
                        principalColumn: "InventoryId",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_supplier_prices_restaurants_RestaurantId",
                        column: x => x.RestaurantId,
                        principalTable: "restaurants",
                        principalColumn: "RestaurantId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_supplier_prices_suppliers_SupplierId",
                        column: x => x.SupplierId,
                        principalTable: "suppliers",
                        principalColumn: "SupplierId",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "inventory_transfer_items",
                columns: table => new
                {
                    TransferItemId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.IdentityColumn),
                    TransferId = table.Column<int>(type: "int", nullable: false),
                    InventoryId = table.Column<int>(type: "int", nullable: false),
                    Qty = table.Column<int>(type: "int", nullable: false),
                    QtyReceived = table.Column<int>(type: "int", nullable: false),
                    UnitCost = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    ExpDate = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    Notes = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_inventory_transfer_items", x => x.TransferItemId);
                    table.ForeignKey(
                        name: "FK_inventory_transfer_items_inventory_InventoryId",
                        column: x => x.InventoryId,
                        principalTable: "inventory",
                        principalColumn: "InventoryId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_inventory_transfer_items_inventory_transfers_TransferId",
                        column: x => x.TransferId,
                        principalTable: "inventory_transfers",
                        principalColumn: "TransferId",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "purchase_request_items",
                columns: table => new
                {
                    RequestItemId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.IdentityColumn),
                    RequestId = table.Column<int>(type: "int", nullable: false),
                    InventoryId = table.Column<int>(type: "int", nullable: false),
                    Qty = table.Column<int>(type: "int", nullable: false),
                    Notes = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_purchase_request_items", x => x.RequestItemId);
                    table.ForeignKey(
                        name: "FK_purchase_request_items_inventory_InventoryId",
                        column: x => x.InventoryId,
                        principalTable: "inventory",
                        principalColumn: "InventoryId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_purchase_request_items_purchase_requests_RequestId",
                        column: x => x.RequestId,
                        principalTable: "purchase_requests",
                        principalColumn: "RequestId",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "IX_inventory_PreferredSupplierId",
                table: "inventory",
                column: "PreferredSupplierId");

            migrationBuilder.CreateIndex(
                name: "IX_inventory_transfer_items_InventoryId",
                table: "inventory_transfer_items",
                column: "InventoryId");

            migrationBuilder.CreateIndex(
                name: "IX_inventory_transfer_items_TransferId",
                table: "inventory_transfer_items",
                column: "TransferId");

            migrationBuilder.CreateIndex(
                name: "IX_inventory_transfers_FromRestaurantId",
                table: "inventory_transfers",
                column: "FromRestaurantId");

            migrationBuilder.CreateIndex(
                name: "IX_inventory_transfers_OrgId_Status",
                table: "inventory_transfers",
                columns: new[] { "OrgId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_inventory_transfers_ReceivedByUserId",
                table: "inventory_transfers",
                column: "ReceivedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_inventory_transfers_RequestedByUserId",
                table: "inventory_transfers",
                column: "RequestedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_inventory_transfers_ToRestaurantId",
                table: "inventory_transfers",
                column: "ToRestaurantId");

            migrationBuilder.CreateIndex(
                name: "IX_inventory_transfers_TransferNumber",
                table: "inventory_transfers",
                column: "TransferNumber");

            migrationBuilder.CreateIndex(
                name: "IX_purchase_request_items_InventoryId",
                table: "purchase_request_items",
                column: "InventoryId");

            migrationBuilder.CreateIndex(
                name: "IX_purchase_request_items_RequestId",
                table: "purchase_request_items",
                column: "RequestId");

            migrationBuilder.CreateIndex(
                name: "IX_purchase_requests_DecidedByUserId",
                table: "purchase_requests",
                column: "DecidedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_purchase_requests_PurchaseId",
                table: "purchase_requests",
                column: "PurchaseId");

            migrationBuilder.CreateIndex(
                name: "IX_purchase_requests_RequestedByUserId",
                table: "purchase_requests",
                column: "RequestedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_purchase_requests_RequestNumber",
                table: "purchase_requests",
                column: "RequestNumber");

            migrationBuilder.CreateIndex(
                name: "IX_purchase_requests_RestaurantId_Status",
                table: "purchase_requests",
                columns: new[] { "RestaurantId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_supplier_invoices_DueDate",
                table: "supplier_invoices",
                column: "DueDate");

            migrationBuilder.CreateIndex(
                name: "IX_supplier_invoices_InvoiceNumber",
                table: "supplier_invoices",
                column: "InvoiceNumber");

            migrationBuilder.CreateIndex(
                name: "IX_supplier_invoices_PurchaseId",
                table: "supplier_invoices",
                column: "PurchaseId");

            migrationBuilder.CreateIndex(
                name: "IX_supplier_invoices_ReceivingId",
                table: "supplier_invoices",
                column: "ReceivingId");

            migrationBuilder.CreateIndex(
                name: "IX_supplier_invoices_RestaurantId_Status",
                table: "supplier_invoices",
                columns: new[] { "RestaurantId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_supplier_invoices_SupplierId",
                table: "supplier_invoices",
                column: "SupplierId");

            migrationBuilder.CreateIndex(
                name: "IX_supplier_prices_InventoryId",
                table: "supplier_prices",
                column: "InventoryId");

            migrationBuilder.CreateIndex(
                name: "IX_supplier_prices_RestaurantId",
                table: "supplier_prices",
                column: "RestaurantId");

            migrationBuilder.CreateIndex(
                name: "IX_supplier_prices_SupplierId_InventoryId",
                table: "supplier_prices",
                columns: new[] { "SupplierId", "InventoryId" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_inventory_suppliers_PreferredSupplierId",
                table: "inventory",
                column: "PreferredSupplierId",
                principalTable: "suppliers",
                principalColumn: "SupplierId",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_inventory_suppliers_PreferredSupplierId",
                table: "inventory");

            migrationBuilder.DropTable(
                name: "inventory_transfer_items");

            migrationBuilder.DropTable(
                name: "purchase_request_items");

            migrationBuilder.DropTable(
                name: "supplier_invoices");

            migrationBuilder.DropTable(
                name: "supplier_prices");

            migrationBuilder.DropTable(
                name: "inventory_transfers");

            migrationBuilder.DropTable(
                name: "purchase_requests");

            migrationBuilder.DropIndex(
                name: "IX_inventory_PreferredSupplierId",
                table: "inventory");

            migrationBuilder.DropColumn(
                name: "DeliverySchedule",
                table: "suppliers");

            migrationBuilder.DropColumn(
                name: "RejectReason",
                table: "receiving_items");

            migrationBuilder.DropColumn(
                name: "RejectedQty",
                table: "receiving_items");

            migrationBuilder.DropColumn(
                name: "ClosedShortAt",
                table: "purchases");

            migrationBuilder.DropColumn(
                name: "ClosedShortReason",
                table: "purchases");

            migrationBuilder.DropColumn(
                name: "ExpectedDeliveryDate",
                table: "purchases");

            migrationBuilder.DropColumn(
                name: "ParLevel",
                table: "inventory");

            migrationBuilder.DropColumn(
                name: "PreferredSupplierId",
                table: "inventory");
        }
    }
}
