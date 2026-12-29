using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Amas.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCombinationOptions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "combination_options",
                schema: "core",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    ProductId = table.Column<Guid>(type: "uuid", nullable: true),
                    Name = table.Column<string>(type: "character varying(180)", maxLength: 180, nullable: false),
                    PackagingType = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    VisualMode = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Icon = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    ImageUrl = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    ImageStoragePath = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    ImageContentType = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    ImageSizeBytes = table.Column<long>(type: "bigint", nullable: true),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false),
                    Revision = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_combination_options", x => x.Id);
                    table.CheckConstraint("CK_combination_kind", "\"Kind\" IN ('product', 'packaging')");
                    table.CheckConstraint("CK_combination_order", "\"SortOrder\" >= 0");
                    table.CheckConstraint("CK_combination_visual", "\"VisualMode\" IN ('image', 'icon') AND (\"Kind\" <> 'product' OR \"VisualMode\" = 'image')");
                    table.ForeignKey(
                        name: "FK_combination_options_products_ProductId",
                        column: x => x.ProductId,
                        principalSchema: "core",
                        principalTable: "products",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_combination_options_Kind_IsActive_SortOrder_Id",
                schema: "core",
                table: "combination_options",
                columns: new[] { "Kind", "IsActive", "SortOrder", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_combination_options_ProductId",
                schema: "core",
                table: "combination_options",
                column: "ProductId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "combination_options",
                schema: "core");
        }
    }
}
