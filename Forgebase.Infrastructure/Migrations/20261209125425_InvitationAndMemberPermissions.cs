using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Forgebase.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class InvitationAndMemberPermissions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Startup seeding may already have inserted these definitions.
            migrationBuilder.Sql("""
                INSERT INTO "permission" ("Id", "CreatedAt", "Description", "IsDeleted", "Name", "UpdatedAt")
                VALUES
                ('90000000-0000-0000-0000-000000000006', '2026-12-09T00:00:00Z', 'Send, view, resend and cancel organization invitations', false, 'invitations.manage', '0001-01-01T00:00:00Z'),
                ('90000000-0000-0000-0000-000000000007', '2026-12-09T00:00:00Z', 'View organization members for access management', false, 'members.read', '0001-01-01T00:00:00Z')
                ON CONFLICT DO NOTHING;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DELETE FROM "rolePermission" WHERE "PermissionId" IN ('90000000-0000-0000-0000-000000000006', '90000000-0000-0000-0000-000000000007');
                DELETE FROM "userPermission" WHERE "PermissionId" IN ('90000000-0000-0000-0000-000000000006', '90000000-0000-0000-0000-000000000007');
                """);
            migrationBuilder.DeleteData(
                table: "permission",
                keyColumn: "Id",
                keyValue: new Guid("90000000-0000-0000-0000-000000000006"));

            migrationBuilder.DeleteData(
                table: "permission",
                keyColumn: "Id",
                keyValue: new Guid("90000000-0000-0000-0000-000000000007"));
        }
    }
}
