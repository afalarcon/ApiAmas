using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Amas.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddOrderAssignee : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "AssignedUserId",
                schema: "core",
                table: "orders",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_orders_AssignedUserId",
                schema: "core",
                table: "orders",
                column: "AssignedUserId");

            migrationBuilder.AddForeignKey(
                name: "FK_orders_users_AssignedUserId",
                schema: "core",
                table: "orders",
                column: "AssignedUserId",
                principalSchema: "identity",
                principalTable: "users",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_orders_users_AssignedUserId",
                schema: "core",
                table: "orders");

            migrationBuilder.DropIndex(
                name: "IX_orders_AssignedUserId",
                schema: "core",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "AssignedUserId",
                schema: "core",
                table: "orders");
        }
    }
}
