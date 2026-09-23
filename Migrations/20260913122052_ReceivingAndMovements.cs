using System;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RestroSync.Migrations
{
    /// <inheritdoc />
    public partial class ReceivingAndMovements : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "inventory_consumptions");

            migrationBuilder.AddColumn<DateTime>(
                name: "ApprovedAt",
                table: "purchases",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ApprovedByUserId",
                table: "purchases",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ReceivedAt",
                table: "purchases",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "UpdatedAt",
                table: "purchases",
                type: "datetime(6)",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified));

            migrationBuilder.AddColumn<int>(
                name: "QtyReceived",
                table: "purchase_items",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "QtyReturned",
                table: "purchase_items",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "PurchaseId",
                table: "inventory_batches",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PurchaseItemId",
                table: "inventory_batches",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ReceivedAt",
                table: "inventory_batches",
                type: "datetime(6)",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified));

            migrationBuilder.AddColumn<int>(
                name: "ReceivingId",
                table: "inventory_batches",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ReceivingItemId",
                table: "inventory_batches",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Status",
                table: "inventory_batches",
                type: "varchar(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "SupplierLotNumber",
                table: "inventory_batches",
                type: "varchar(50)",
                maxLength: 50,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<decimal>(
                name: "UnitCost",
                table: "inventory_batches",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.CreateTable(
                name: "inventory_movements",
                columns: table => new
                {
                    MovementId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.IdentityColumn),
                    RestaurantId = table.Column<int>(type: "int", nullable: false),
                    InventoryId = table.Column<int>(type: "int", nullable: false),
                    InvBatchId = table.Column<int>(type: "int", nullable: true),
                    PurchaseId = table.Column<int>(type: "int", nullable: true),
                    ReceivingId = table.Column<int>(type: "int", nullable: true),
                    OrderId = table.Column<int>(type: "int", nullable: true),
                    OrderItemId = table.Column<int>(type: "int", nullable: true),
                    MenuItemId = table.Column<int>(type: "int", nullable: true),
                    MovementType = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    QuantityChange = table.Column<int>(type: "int", nullable: false),
                    UnitCost = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    TotalCost = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    Reason = table.Column<string>(type: "varchar(300)", maxLength: 300, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    UserId = table.Column<int>(type: "int", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_inventory_movements", x => x.MovementId);
                    table.ForeignKey(
                        name: "FK_inventory_movements_inventory_InventoryId",
                        column: x => x.InventoryId,
                        principalTable: "inventory",
                        principalColumn: "InventoryId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_inventory_movements_inventory_batches_InvBatchId",
                        column: x => x.InvBatchId,
                        principalTable: "inventory_batches",
                        principalColumn: "InvBatchId",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_inventory_movements_restaurants_RestaurantId",
                        column: x => x.RestaurantId,
                        principalTable: "restaurants",
                        principalColumn: "RestaurantId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_inventory_movements_users_UserId",
                        column: x => x.UserId,
                        principalTable: "users",
                        principalColumn: "user_id",
                        onDelete: ReferentialAction.SetNull);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "purchase_returns",
                columns: table => new
                {
                    ReturnId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.IdentityColumn),
                    RestaurantId = table.Column<int>(type: "int", nullable: false),
                    PurchaseId = table.Column<int>(type: "int", nullable: false),
                    SupplierId = table.Column<int>(type: "int", nullable: false),
                    UserId = table.Column<int>(type: "int", nullable: false),
                    ReturnNumber = table.Column<string>(type: "varchar(50)", maxLength: 50, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    Reason = table.Column<string>(type: "varchar(300)", maxLength: 300, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    TotalAmount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    Status = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_purchase_returns", x => x.ReturnId);
                    table.ForeignKey(
                        name: "FK_purchase_returns_purchases_PurchaseId",
                        column: x => x.PurchaseId,
                        principalTable: "purchases",
                        principalColumn: "PurchaseId",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_purchase_returns_restaurants_RestaurantId",
                        column: x => x.RestaurantId,
                        principalTable: "restaurants",
                        principalColumn: "RestaurantId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_purchase_returns_suppliers_SupplierId",
                        column: x => x.SupplierId,
                        principalTable: "suppliers",
                        principalColumn: "SupplierId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_purchase_returns_users_UserId",
                        column: x => x.UserId,
                        principalTable: "users",
                        principalColumn: "user_id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "receivings",
                columns: table => new
                {
                    ReceivingId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.IdentityColumn),
                    RestaurantId = table.Column<int>(type: "int", nullable: false),
                    PurchaseId = table.Column<int>(type: "int", nullable: false),
                    SupplierId = table.Column<int>(type: "int", nullable: false),
                    ReceivedByUserId = table.Column<int>(type: "int", nullable: false),
                    ReceivingNumber = table.Column<string>(type: "varchar(50)", maxLength: 50, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    Status = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    Notes = table.Column<string>(type: "varchar(500)", maxLength: 500, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    ConfirmedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_receivings", x => x.ReceivingId);
                    table.ForeignKey(
                        name: "FK_receivings_purchases_PurchaseId",
                        column: x => x.PurchaseId,
                        principalTable: "purchases",
                        principalColumn: "PurchaseId",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_receivings_restaurants_RestaurantId",
                        column: x => x.RestaurantId,
                        principalTable: "restaurants",
                        principalColumn: "RestaurantId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_receivings_suppliers_SupplierId",
                        column: x => x.SupplierId,
                        principalTable: "suppliers",
                        principalColumn: "SupplierId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_receivings_users_ReceivedByUserId",
                        column: x => x.ReceivedByUserId,
                        principalTable: "users",
                        principalColumn: "user_id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "purchase_return_items",
                columns: table => new
                {
                    ReturnItemId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.IdentityColumn),
                    ReturnId = table.Column<int>(type: "int", nullable: false),
                    PurchaseItemId = table.Column<int>(type: "int", nullable: false),
                    InventoryId = table.Column<int>(type: "int", nullable: false),
                    RestaurantId = table.Column<int>(type: "int", nullable: false),
                    InvBatchId = table.Column<int>(type: "int", nullable: true),
                    Qty = table.Column<int>(type: "int", nullable: false),
                    UnitCost = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    Subtotal = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_purchase_return_items", x => x.ReturnItemId);
                    table.ForeignKey(
                        name: "FK_purchase_return_items_inventory_InventoryId",
                        column: x => x.InventoryId,
                        principalTable: "inventory",
                        principalColumn: "InventoryId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_purchase_return_items_inventory_batches_InvBatchId",
                        column: x => x.InvBatchId,
                        principalTable: "inventory_batches",
                        principalColumn: "InvBatchId",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_purchase_return_items_purchase_items_PurchaseItemId",
                        column: x => x.PurchaseItemId,
                        principalTable: "purchase_items",
                        principalColumn: "PurchaseItemId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_purchase_return_items_purchase_returns_ReturnId",
                        column: x => x.ReturnId,
                        principalTable: "purchase_returns",
                        principalColumn: "ReturnId",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_purchase_return_items_restaurants_RestaurantId",
                        column: x => x.RestaurantId,
                        principalTable: "restaurants",
                        principalColumn: "RestaurantId",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "receiving_items",
                columns: table => new
                {
                    ReceivingItemId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.IdentityColumn),
                    ReceivingId = table.Column<int>(type: "int", nullable: false),
                    PurchaseItemId = table.Column<int>(type: "int", nullable: false),
                    InventoryId = table.Column<int>(type: "int", nullable: false),
                    RestaurantId = table.Column<int>(type: "int", nullable: false),
                    OrderedQty = table.Column<int>(type: "int", nullable: false),
                    QtyReceived = table.Column<int>(type: "int", nullable: false),
                    UnitCost = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    SupplierLotNumber = table.Column<string>(type: "varchar(50)", maxLength: 50, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    ExpDate = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_receiving_items", x => x.ReceivingItemId);
                    table.ForeignKey(
                        name: "FK_receiving_items_inventory_InventoryId",
                        column: x => x.InventoryId,
                        principalTable: "inventory",
                        principalColumn: "InventoryId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_receiving_items_purchase_items_PurchaseItemId",
                        column: x => x.PurchaseItemId,
                        principalTable: "purchase_items",
                        principalColumn: "PurchaseItemId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_receiving_items_receivings_ReceivingId",
                        column: x => x.ReceivingId,
                        principalTable: "receivings",
                        principalColumn: "ReceivingId",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_receiving_items_restaurants_RestaurantId",
                        column: x => x.RestaurantId,
                        principalTable: "restaurants",
                        principalColumn: "RestaurantId",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "IX_purchases_ApprovedByUserId",
                table: "purchases",
                column: "ApprovedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_inventory_batches_PurchaseId",
                table: "inventory_batches",
                column: "PurchaseId");

            migrationBuilder.CreateIndex(
                name: "IX_inventory_batches_PurchaseItemId",
                table: "inventory_batches",
                column: "PurchaseItemId");

            migrationBuilder.CreateIndex(
                name: "IX_inventory_batches_ReceivingId",
                table: "inventory_batches",
                column: "ReceivingId");

            migrationBuilder.CreateIndex(
                name: "IX_inventory_batches_ReceivingItemId",
                table: "inventory_batches",
                column: "ReceivingItemId");

            migrationBuilder.CreateIndex(
                name: "IX_inventory_batches_Status",
                table: "inventory_batches",
                column: "Status");

            migrationBuilder.CreateIndex(
                name: "IX_inventory_movements_InvBatchId",
                table: "inventory_movements",
                column: "InvBatchId");

            migrationBuilder.CreateIndex(
                name: "IX_inventory_movements_InventoryId",
                table: "inventory_movements",
                column: "InventoryId");

            migrationBuilder.CreateIndex(
                name: "IX_inventory_movements_OrderId",
                table: "inventory_movements",
                column: "OrderId");

            migrationBuilder.CreateIndex(
                name: "IX_inventory_movements_OrderItemId_InvBatchId",
                table: "inventory_movements",
                columns: new[] { "OrderItemId", "InvBatchId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_inventory_movements_RestaurantId_InventoryId_CreatedAt",
                table: "inventory_movements",
                columns: new[] { "RestaurantId", "InventoryId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_inventory_movements_UserId",
                table: "inventory_movements",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_purchase_return_items_InvBatchId",
                table: "purchase_return_items",
                column: "InvBatchId");

            migrationBuilder.CreateIndex(
                name: "IX_purchase_return_items_InventoryId",
                table: "purchase_return_items",
                column: "InventoryId");

            migrationBuilder.CreateIndex(
                name: "IX_purchase_return_items_PurchaseItemId",
                table: "purchase_return_items",
                column: "PurchaseItemId");

            migrationBuilder.CreateIndex(
                name: "IX_purchase_return_items_RestaurantId",
                table: "purchase_return_items",
                column: "RestaurantId");

            migrationBuilder.CreateIndex(
                name: "IX_purchase_return_items_ReturnId",
                table: "purchase_return_items",
                column: "ReturnId");

            migrationBuilder.CreateIndex(
                name: "IX_purchase_returns_PurchaseId",
                table: "purchase_returns",
                column: "PurchaseId");

            migrationBuilder.CreateIndex(
                name: "IX_purchase_returns_RestaurantId",
                table: "purchase_returns",
                column: "RestaurantId");

            migrationBuilder.CreateIndex(
                name: "IX_purchase_returns_ReturnNumber",
                table: "purchase_returns",
                column: "ReturnNumber");

            migrationBuilder.CreateIndex(
                name: "IX_purchase_returns_SupplierId",
                table: "purchase_returns",
                column: "SupplierId");

            migrationBuilder.CreateIndex(
                name: "IX_purchase_returns_UserId",
                table: "purchase_returns",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_receiving_items_InventoryId",
                table: "receiving_items",
                column: "InventoryId");

            migrationBuilder.CreateIndex(
                name: "IX_receiving_items_PurchaseItemId",
                table: "receiving_items",
                column: "PurchaseItemId");

            migrationBuilder.CreateIndex(
                name: "IX_receiving_items_ReceivingId",
                table: "receiving_items",
                column: "ReceivingId");

            migrationBuilder.CreateIndex(
                name: "IX_receiving_items_RestaurantId",
                table: "receiving_items",
                column: "RestaurantId");

            migrationBuilder.CreateIndex(
                name: "IX_receivings_PurchaseId",
                table: "receivings",
                column: "PurchaseId");

            migrationBuilder.CreateIndex(
                name: "IX_receivings_ReceivedByUserId",
                table: "receivings",
                column: "ReceivedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_receivings_ReceivingNumber",
                table: "receivings",
                column: "ReceivingNumber");

            migrationBuilder.CreateIndex(
                name: "IX_receivings_RestaurantId",
                table: "receivings",
                column: "RestaurantId");

            migrationBuilder.CreateIndex(
                name: "IX_receivings_SupplierId",
                table: "receivings",
                column: "SupplierId");

            migrationBuilder.AddForeignKey(
                name: "FK_inventory_batches_purchase_items_PurchaseItemId",
                table: "inventory_batches",
                column: "PurchaseItemId",
                principalTable: "purchase_items",
                principalColumn: "PurchaseItemId",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_inventory_batches_purchases_PurchaseId",
                table: "inventory_batches",
                column: "PurchaseId",
                principalTable: "purchases",
                principalColumn: "PurchaseId",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_inventory_batches_receiving_items_ReceivingItemId",
                table: "inventory_batches",
                column: "ReceivingItemId",
                principalTable: "receiving_items",
                principalColumn: "ReceivingItemId",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_inventory_batches_receivings_ReceivingId",
                table: "inventory_batches",
                column: "ReceivingId",
                principalTable: "receivings",
                principalColumn: "ReceivingId",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_purchases_users_ApprovedByUserId",
                table: "purchases",
                column: "ApprovedByUserId",
                principalTable: "users",
                principalColumn: "user_id",
                onDelete: ReferentialAction.SetNull);

            // ---- Data migration: normalise existing rows to the new status vocabulary ----
            migrationBuilder.Sql(
                "UPDATE purchases SET Status = CASE Status " +
                "WHEN 'Draft' THEN 'DRAFT' WHEN 'Pending' THEN 'PENDING_APPROVAL' " +
                "WHEN 'Approved' THEN 'APPROVED' WHEN 'Received' THEN 'FULLY_RECEIVED' " +
                "WHEN 'Cancelled' THEN 'CANCELLED' ELSE Status END;");
            migrationBuilder.Sql("UPDATE purchases SET UpdatedAt = PurchaseDate WHERE UpdatedAt < '2000-01-01';");

            // Existing batches pre-date the status/received-at columns: classify them and
            // backfill received_at from created_at so the UI doesn't show year 0001.
            migrationBuilder.Sql("UPDATE inventory_batches SET ReceivedAt = CreatedAt WHERE ReceivedAt < '2000-01-01';");
            migrationBuilder.Sql(
                "UPDATE inventory_batches SET Status = CASE " +
                "WHEN QtyRemaining <= 0 THEN 'DEPLETED' " +
                "WHEN ExpDate IS NOT NULL AND ExpDate < CURDATE() THEN 'EXPIRED' " +
                "ELSE 'AVAILABLE' END;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_inventory_batches_purchase_items_PurchaseItemId",
                table: "inventory_batches");

            migrationBuilder.DropForeignKey(
                name: "FK_inventory_batches_purchases_PurchaseId",
                table: "inventory_batches");

            migrationBuilder.DropForeignKey(
                name: "FK_inventory_batches_receiving_items_ReceivingItemId",
                table: "inventory_batches");

            migrationBuilder.DropForeignKey(
                name: "FK_inventory_batches_receivings_ReceivingId",
                table: "inventory_batches");

            migrationBuilder.DropForeignKey(
                name: "FK_purchases_users_ApprovedByUserId",
                table: "purchases");

            migrationBuilder.DropTable(
                name: "inventory_movements");

            migrationBuilder.DropTable(
                name: "purchase_return_items");

            migrationBuilder.DropTable(
                name: "receiving_items");

            migrationBuilder.DropTable(
                name: "purchase_returns");

            migrationBuilder.DropTable(
                name: "receivings");

            migrationBuilder.DropIndex(
                name: "IX_purchases_ApprovedByUserId",
                table: "purchases");

            migrationBuilder.DropIndex(
                name: "IX_inventory_batches_PurchaseId",
                table: "inventory_batches");

            migrationBuilder.DropIndex(
                name: "IX_inventory_batches_PurchaseItemId",
                table: "inventory_batches");

            migrationBuilder.DropIndex(
                name: "IX_inventory_batches_ReceivingId",
                table: "inventory_batches");

            migrationBuilder.DropIndex(
                name: "IX_inventory_batches_ReceivingItemId",
                table: "inventory_batches");

            migrationBuilder.DropIndex(
                name: "IX_inventory_batches_Status",
                table: "inventory_batches");

            migrationBuilder.DropColumn(
                name: "ApprovedAt",
                table: "purchases");

            migrationBuilder.DropColumn(
                name: "ApprovedByUserId",
                table: "purchases");

            migrationBuilder.DropColumn(
                name: "ReceivedAt",
                table: "purchases");

            migrationBuilder.DropColumn(
                name: "UpdatedAt",
                table: "purchases");

            migrationBuilder.DropColumn(
                name: "QtyReceived",
                table: "purchase_items");

            migrationBuilder.DropColumn(
                name: "QtyReturned",
                table: "purchase_items");

            migrationBuilder.DropColumn(
                name: "PurchaseId",
                table: "inventory_batches");

            migrationBuilder.DropColumn(
                name: "PurchaseItemId",
                table: "inventory_batches");

            migrationBuilder.DropColumn(
                name: "ReceivedAt",
                table: "inventory_batches");

            migrationBuilder.DropColumn(
                name: "ReceivingId",
                table: "inventory_batches");

            migrationBuilder.DropColumn(
                name: "ReceivingItemId",
                table: "inventory_batches");

            migrationBuilder.DropColumn(
                name: "Status",
                table: "inventory_batches");

            migrationBuilder.DropColumn(
                name: "SupplierLotNumber",
                table: "inventory_batches");

            migrationBuilder.DropColumn(
                name: "UnitCost",
                table: "inventory_batches");

            migrationBuilder.CreateTable(
                name: "inventory_consumptions",
                columns: table => new
                {
                    ConsumptionId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.IdentityColumn),
                    InvBatchId = table.Column<int>(type: "int", nullable: false),
                    InventoryId = table.Column<int>(type: "int", nullable: false),
                    MenuItemId = table.Column<int>(type: "int", nullable: false),
                    OrderId = table.Column<int>(type: "int", nullable: false),
                    OrderItemId = table.Column<int>(type: "int", nullable: false),
                    RestaurantId = table.Column<int>(type: "int", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    QuantityConsumed = table.Column<int>(type: "int", nullable: false),
                    TotalCost = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    UnitCost = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false)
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
    }
}
