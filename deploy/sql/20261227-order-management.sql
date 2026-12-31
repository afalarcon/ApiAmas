START TRANSACTION;
ALTER TABLE core.orders ADD "CustomerEmailSnapshot" character varying(180);

ALTER TABLE core.orders ADD "CustomerNameSnapshot" character varying(180);

ALTER TABLE core.orders ADD "CustomerPhoneSnapshot" character varying(80);

ALTER TABLE core.orders ADD "DeliveryDate" date;

ALTER TABLE core.orders ADD "Notes" character varying(2000);

ALTER TABLE core.orders ADD "Source" character varying(40);

CREATE TABLE core.order_lines (
    "Id" uuid NOT NULL,
    "OrderId" uuid NOT NULL,
    "InventoryItemId" uuid,
    "Description" character varying(250) NOT NULL,
    "Unit" character varying(40),
    "Quantity" numeric(18,3) NOT NULL,
    "UnitPrice" numeric(18,2) NOT NULL,
    "CreatedAt" timestamp with time zone NOT NULL,
    "UpdatedAt" timestamp with time zone,
    CONSTRAINT "PK_order_lines" PRIMARY KEY ("Id"),
    CONSTRAINT "FK_order_lines_inventory_items_InventoryItemId" FOREIGN KEY ("InventoryItemId") REFERENCES core.inventory_items ("Id") ON DELETE RESTRICT,
    CONSTRAINT "FK_order_lines_orders_OrderId" FOREIGN KEY ("OrderId") REFERENCES core.orders ("Id") ON DELETE CASCADE
);

CREATE TABLE core.order_status_history (
    "Id" uuid NOT NULL,
    "OrderId" uuid NOT NULL,
    "Status" character varying(80) NOT NULL,
    "Actor" character varying(180) NOT NULL,
    "Note" character varying(1000),
    "CreatedAt" timestamp with time zone NOT NULL,
    "UpdatedAt" timestamp with time zone,
    CONSTRAINT "PK_order_status_history" PRIMARY KEY ("Id"),
    CONSTRAINT "FK_order_status_history_orders_OrderId" FOREIGN KEY ("OrderId") REFERENCES core.orders ("Id") ON DELETE CASCADE
);

CREATE INDEX "IX_orders_Status_DeliveryDate" ON core.orders ("Status", "DeliveryDate");

CREATE INDEX "IX_order_lines_InventoryItemId" ON core.order_lines ("InventoryItemId");

CREATE INDEX "IX_order_lines_OrderId" ON core.order_lines ("OrderId");

CREATE INDEX "IX_order_status_history_OrderId" ON core.order_status_history ("OrderId");

INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
VALUES ('20261227184835_AddOrderManagement', '10.0.4');

COMMIT;

