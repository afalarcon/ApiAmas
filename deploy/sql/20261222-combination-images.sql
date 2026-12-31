START TRANSACTION;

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
COMMIT;

