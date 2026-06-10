using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Coeurva.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class SyncPendingModelChanges : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "Phone",
                table: "tenants",
                newName: "phone");

            migrationBuilder.RenameColumn(
                name: "Address",
                table: "tenants",
                newName: "address");

            migrationBuilder.RenameColumn(
                name: "LogoUrl",
                table: "tenants",
                newName: "logo_url");

            migrationBuilder.RenameColumn(
                name: "ContactEmail",
                table: "tenants",
                newName: "contact_email");

            migrationBuilder.AlterColumn<string>(
                name: "phone",
                table: "tenants",
                type: "character varying(30)",
                maxLength: 30,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "text",
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "contact_email",
                table: "tenants",
                type: "character varying(254)",
                maxLength: 254,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "text",
                oldNullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "phone",
                table: "tenants",
                newName: "Phone");

            migrationBuilder.RenameColumn(
                name: "address",
                table: "tenants",
                newName: "Address");

            migrationBuilder.RenameColumn(
                name: "logo_url",
                table: "tenants",
                newName: "LogoUrl");

            migrationBuilder.RenameColumn(
                name: "contact_email",
                table: "tenants",
                newName: "ContactEmail");

            migrationBuilder.AlterColumn<string>(
                name: "Phone",
                table: "tenants",
                type: "text",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(30)",
                oldMaxLength: 30,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "ContactEmail",
                table: "tenants",
                type: "text",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(254)",
                oldMaxLength: 254,
                oldNullable: true);
        }
    }
}
