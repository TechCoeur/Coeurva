using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Coeurva.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddOnboardingFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "business_type",
                table: "tenants",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "timezone",
                table: "tenants",
                type: "character varying(100)",
                maxLength: 100,
                nullable: false,
                defaultValue: "Asia/Manila");

            migrationBuilder.CreateTable(
                name: "tenant_invites",
                columns: table => new
                {
                    id           = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id    = table.Column<Guid>(type: "uuid", nullable: false),
                    email        = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    role         = table.Column<string>(type: "text", nullable: false),
                    token        = table.Column<Guid>(type: "uuid", nullable: false),
                    status       = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false, defaultValue: "pending"),
                    created_at   = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at   = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_tenant_invites", x => x.id);
                    table.ForeignKey(
                        name: "FK_tenant_invites_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_tenant_invites_tenant_id",
                table: "tenant_invites",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "IX_tenant_invites_token",
                table: "tenant_invites",
                column: "token",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "tenant_invites");
            migrationBuilder.DropColumn(name: "business_type", table: "tenants");
            migrationBuilder.DropColumn(name: "timezone",      table: "tenants");
        }
    }
}
