using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Amas.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CombinationOptionImages : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "combination_option_images",
                schema: "core",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OptionId = table.Column<Guid>(type: "uuid", nullable: false),
                    Url = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    StoragePath = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    ContentType = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    SizeBytes = table.Column<long>(type: "bigint", nullable: true),
                    Position = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_combination_option_images", x => x.Id);
                    table.CheckConstraint("CK_combination_image_position", "\"Position\" >= 0");
                    table.ForeignKey(
                        name: "FK_combination_option_images_combination_options_OptionId",
                        column: x => x.OptionId,
                        principalSchema: "core",
                        principalTable: "combination_options",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.Sql("""
                INSERT INTO core.combination_option_images
                    ("Id", "OptionId", "Url", "StoragePath", "ContentType", "SizeBytes", "Position")
                SELECT "Id", "Id", "ImageUrl", "ImageStoragePath", "ImageContentType", "ImageSizeBytes", 0
                FROM core.combination_options
                WHERE "Kind" = 'product' AND "ImageUrl" IS NOT NULL;
                """);

            migrationBuilder.CreateIndex(
                name: "IX_combination_option_images_OptionId_Position",
                schema: "core",
                table: "combination_option_images",
                columns: new[] { "OptionId", "Position" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "combination_option_images",
                schema: "core");
        }
    }
}
