-- CANDIDATO PARA ENSAYO AISLADO; NO APROBADO PARA PRODUCCIÓN.
-- Partida: historial exacto de la copia local observada el 28 de diciembre de 2026.
-- Revisar esquema físico, permisos, respaldos y destino antes de cualquier aplicación.
BEGIN;
SET LOCAL search_path = public, pg_catalog;
SET LOCAL lock_timeout = '5s';
LOCK TABLE public."__EFMigrationsHistory" IN EXCLUSIVE MODE;
DO $guard$
DECLARE
  actual text[];
  baseline constant text[] := ARRAY['20260603033801_InitialCreate', '20260604000000_AddCategoryImages', '20260605000000_AddIdentityRolesPermissions', '20260610171313_AddInventory', '20260611170105_AddInvoiceImports', '20260611191221_AddInvoiceExtractionJson', '20260611203000_SeedInventoryPermissions', '20260612194106_AddSuppliers', '20260616201951_AddVisibleNumbers', '20260617201332_AddProductGalleryAndInventoryImage', '20260618223140_AddContactRequests', '20260623004815_AlignContactRequestNumberIdentity']::text[];
  target constant text[] := ARRAY['20260603033801_InitialCreate', '20260604000000_AddCategoryImages', '20260605000000_AddIdentityRolesPermissions', '20260610171313_AddInventory', '20260611170105_AddInvoiceImports', '20260611191221_AddInvoiceExtractionJson', '20260611203000_SeedInventoryPermissions', '20260612194106_AddSuppliers', '20260616201951_AddVisibleNumbers', '20260617201332_AddProductGalleryAndInventoryImage', '20260618223140_AddContactRequests', '20260623004815_AlignContactRequestNumberIdentity', '20261027011238_AddCombinationOptions', '20261222231732_CombinationOptionImages', '20261227184835_AddOrderManagement', '20261228020037_AddOrderAssignee']::text[];
  new_columns constant text[] := ARRAY['AssignedUserId','CustomerEmailSnapshot','CustomerNameSnapshot','CustomerPhoneSnapshot','DeliveryDate','Notes','Source'];
  column_count integer;
  new_table_count integer;
  index_count integer;
  constraint_count integer;
BEGIN
  IF to_regclass('public."__EFMigrationsHistory"') IS NULL THEN
    RAISE EXCEPTION 'No se encuentra el historial EF esperado';
  END IF;
  SELECT array_agg("MigrationId" ORDER BY "MigrationId") INTO actual FROM public."__EFMigrationsHistory";
  IF actual IS DISTINCT FROM baseline AND actual IS DISTINCT FROM target THEN
    RAISE EXCEPTION 'Historial distinto del estado de referencia o del estado completo';
  END IF;
  IF to_regclass('core.orders') IS NULL OR to_regclass('core.customers') IS NULL OR
     to_regclass('core.inventory_items') IS NULL OR to_regclass('identity.users') IS NULL OR
     to_regclass('core.products') IS NULL THEN
    RAISE EXCEPTION 'Faltan tablas base requeridas';
  END IF;
  SELECT count(*) INTO column_count FROM information_schema.columns
    WHERE table_schema='core' AND table_name='orders' AND column_name = ANY(new_columns);
  SELECT count(*) INTO new_table_count FROM unnest(ARRAY[
    'core.combination_options','core.combination_option_images','core.order_lines','core.order_status_history']) AS t(name)
    WHERE to_regclass(t.name) IS NOT NULL;
  SELECT count(*) INTO index_count FROM (VALUES
    ('combination_option_images','PK_combination_option_images'),
    ('combination_option_images','IX_combination_option_images_OptionId_Position'),
    ('combination_options','PK_combination_options'),
    ('combination_options','IX_combination_options_Kind_IsActive_SortOrder_Id'),
    ('combination_options','IX_combination_options_ProductId'),
    ('order_lines','PK_order_lines'), ('order_lines','IX_order_lines_InventoryItemId'),
    ('order_lines','IX_order_lines_OrderId'), ('order_status_history','PK_order_status_history'),
    ('order_status_history','IX_order_status_history_OrderId'),
    ('orders','IX_orders_AssignedUserId'), ('orders','IX_orders_Status_DeliveryDate')
  ) AS expected(table_name,index_name)
  WHERE EXISTS (SELECT 1 FROM pg_indexes i WHERE i.schemaname='core'
    AND i.tablename=expected.table_name AND i.indexname=expected.index_name);
  SELECT count(*) INTO constraint_count FROM (VALUES
    ('combination_option_images','CK_combination_image_position'),
    ('combination_option_images','FK_combination_option_images_combination_options_OptionId'),
    ('combination_option_images','PK_combination_option_images'),
    ('combination_options','CK_combination_kind'), ('combination_options','CK_combination_order'),
    ('combination_options','CK_combination_visual'), ('combination_options','FK_combination_options_products_ProductId'),
    ('combination_options','PK_combination_options'), ('order_lines','FK_order_lines_inventory_items_InventoryItemId'),
    ('order_lines','FK_order_lines_orders_OrderId'), ('order_lines','PK_order_lines'),
    ('order_status_history','FK_order_status_history_orders_OrderId'), ('order_status_history','PK_order_status_history'),
    ('orders','FK_orders_users_AssignedUserId')
  ) AS expected(table_name,constraint_name)
  WHERE EXISTS (SELECT 1 FROM pg_constraint c JOIN pg_class t ON t.oid=c.conrelid
    JOIN pg_namespace n ON n.oid=t.relnamespace WHERE n.nspname='core' AND t.relname=expected.table_name
    AND c.conname=expected.constraint_name AND c.convalidated);
  IF actual = baseline AND (column_count <> 0 OR new_table_count <> 0 OR index_count <> 0 OR constraint_count <> 0) THEN
    RAISE EXCEPTION 'Esquema parcialmente actualizado: detener y revisar';
  END IF;
  IF actual = target AND (column_count <> 7 OR new_table_count <> 4 OR index_count <> 12 OR constraint_count <> 14) THEN
    RAISE EXCEPTION 'Historial completo pero faltan objetos esperados: detener y revisar';
  END IF;
END $guard$;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261027011238_AddCombinationOptions') THEN
    CREATE TABLE core.combination_options (
        "Id" uuid NOT NULL,
        "Kind" character varying(20) NOT NULL,
        "ProductId" uuid,
        "Name" character varying(180) NOT NULL,
        "PackagingType" character varying(20),
        "VisualMode" character varying(20) NOT NULL,
        "Icon" character varying(32) NOT NULL,
        "ImageUrl" character varying(1000),
        "ImageStoragePath" character varying(1000),
        "ImageContentType" character varying(120),
        "ImageSizeBytes" bigint,
        "IsActive" boolean NOT NULL,
        "SortOrder" integer NOT NULL,
        "Revision" uuid NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_combination_options" PRIMARY KEY ("Id"),
        CONSTRAINT "CK_combination_kind" CHECK ("Kind" IN ('product', 'packaging')),
        CONSTRAINT "CK_combination_order" CHECK ("SortOrder" >= 0),
        CONSTRAINT "CK_combination_visual" CHECK ("VisualMode" IN ('image', 'icon') AND ("Kind" <> 'product' OR "VisualMode" = 'image')),
        CONSTRAINT "FK_combination_options_products_ProductId" FOREIGN KEY ("ProductId") REFERENCES core.products ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261027011238_AddCombinationOptions') THEN
    CREATE INDEX "IX_combination_options_Kind_IsActive_SortOrder_Id" ON core.combination_options ("Kind", "IsActive", "SortOrder", "Id");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261027011238_AddCombinationOptions') THEN
    CREATE UNIQUE INDEX "IX_combination_options_ProductId" ON core.combination_options ("ProductId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261027011238_AddCombinationOptions') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261027011238_AddCombinationOptions', '10.0.4');
    END IF;
END $EF$;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222231732_CombinationOptionImages') THEN
    CREATE TABLE core.combination_option_images (
        "Id" uuid NOT NULL,
        "OptionId" uuid NOT NULL,
        "Url" character varying(1000) NOT NULL,
        "StoragePath" character varying(1000),
        "ContentType" character varying(120),
        "SizeBytes" bigint,
        "Position" integer NOT NULL,
        CONSTRAINT "PK_combination_option_images" PRIMARY KEY ("Id"),
        CONSTRAINT "CK_combination_image_position" CHECK ("Position" >= 0),
        CONSTRAINT "FK_combination_option_images_combination_options_OptionId" FOREIGN KEY ("OptionId") REFERENCES core.combination_options ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222231732_CombinationOptionImages') THEN
    INSERT INTO core.combination_option_images
        ("Id", "OptionId", "Url", "StoragePath", "ContentType", "SizeBytes", "Position")
    SELECT "Id", "Id", "ImageUrl", "ImageStoragePath", "ImageContentType", "ImageSizeBytes", 0
    FROM core.combination_options
    WHERE "Kind" = 'product' AND "ImageUrl" IS NOT NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222231732_CombinationOptionImages') THEN
    CREATE INDEX "IX_combination_option_images_OptionId_Position" ON core.combination_option_images ("OptionId", "Position");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222231732_CombinationOptionImages') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261222231732_CombinationOptionImages', '10.0.4');
    END IF;
END $EF$;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261227184835_AddOrderManagement') THEN
    ALTER TABLE core.orders ADD "CustomerEmailSnapshot" character varying(180);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261227184835_AddOrderManagement') THEN
    ALTER TABLE core.orders ADD "CustomerNameSnapshot" character varying(180);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261227184835_AddOrderManagement') THEN
    ALTER TABLE core.orders ADD "CustomerPhoneSnapshot" character varying(80);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261227184835_AddOrderManagement') THEN
    ALTER TABLE core.orders ADD "DeliveryDate" date;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261227184835_AddOrderManagement') THEN
    ALTER TABLE core.orders ADD "Notes" character varying(2000);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261227184835_AddOrderManagement') THEN
    ALTER TABLE core.orders ADD "Source" character varying(40);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261227184835_AddOrderManagement') THEN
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
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261227184835_AddOrderManagement') THEN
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
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261227184835_AddOrderManagement') THEN
    CREATE INDEX "IX_orders_Status_DeliveryDate" ON core.orders ("Status", "DeliveryDate");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261227184835_AddOrderManagement') THEN
    CREATE INDEX "IX_order_lines_InventoryItemId" ON core.order_lines ("InventoryItemId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261227184835_AddOrderManagement') THEN
    CREATE INDEX "IX_order_lines_OrderId" ON core.order_lines ("OrderId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261227184835_AddOrderManagement') THEN
    CREATE INDEX "IX_order_status_history_OrderId" ON core.order_status_history ("OrderId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261227184835_AddOrderManagement') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261227184835_AddOrderManagement', '10.0.4');
    END IF;
END $EF$;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261228020037_AddOrderAssignee') THEN
    ALTER TABLE core.orders ADD "AssignedUserId" uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261228020037_AddOrderAssignee') THEN
    CREATE INDEX "IX_orders_AssignedUserId" ON core.orders ("AssignedUserId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261228020037_AddOrderAssignee') THEN
    ALTER TABLE core.orders ADD CONSTRAINT "FK_orders_users_AssignedUserId" FOREIGN KEY ("AssignedUserId") REFERENCES identity.users ("Id") ON DELETE RESTRICT;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261228020037_AddOrderAssignee') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261228020037_AddOrderAssignee', '10.0.4');
    END IF;
END $EF$;


COMMIT;
