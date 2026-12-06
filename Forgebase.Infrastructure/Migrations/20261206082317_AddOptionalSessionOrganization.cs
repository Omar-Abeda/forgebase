using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Forgebase.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddOptionalSessionOrganization : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "OrganizationId",
                table: "session",
                type: "uuid",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "OrganizationId",
                table: "session");
        }
    }
}
