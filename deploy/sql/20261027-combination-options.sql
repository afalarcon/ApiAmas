START TRANSACTION;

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
COMMIT;

