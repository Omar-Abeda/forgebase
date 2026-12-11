using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Forgebase.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class MembershipLifecycle : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "membershipRevokedOutbox",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OrganizationId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    ActorId = table.Column<Guid>(type: "uuid", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    OccurredAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    DeliveredAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    Attempts = table.Column<int>(type: "integer", nullable: false),
                    NextAttemptAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    LastError = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_membershipRevokedOutbox", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "membershipScopedGrant",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OrganizationId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    ResourceId = table.Column<Guid>(type: "uuid", nullable: false),
                    Scope = table.Column<int>(type: "integer", nullable: false),
                    RevokedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_membershipScopedGrant", x => x.Id);
                    table.ForeignKey(
                        name: "FK_membershipScopedGrant_organizationMembership_OrganizationId~",
                        columns: x => new { x.OrganizationId, x.UserId },
                        principalTable: "organizationMembership",
                        principalColumns: new[] { "OrganizationId", "OrgUserId" },
                        onDelete: ReferentialAction.Restrict);
                });

            // Startup seeding may already have created these permissions and their grants.
            migrationBuilder.Sql("""
                INSERT INTO "permission" ("Id", "CreatedAt", "Description", "IsDeleted", "Name", "UpdatedAt")
                VALUES
                ('90000000-0000-0000-0000-000000000008', '2026-12-09T00:00:00Z', 'Change member roles', false, 'members.role.change', '0001-01-01T00:00:00Z'),
                ('90000000-0000-0000-0000-000000000009', '2026-12-09T00:00:00Z', 'Deactivate organization members', false, 'members.deactivate', '0001-01-01T00:00:00Z'),
                ('90000000-0000-0000-0000-000000000010', '2026-12-09T00:00:00Z', 'Reactivate organization members', false, 'members.reactivate', '0001-01-01T00:00:00Z'),
                ('90000000-0000-0000-0000-000000000011', '2026-12-09T00:00:00Z', 'Remove organization members', false, 'members.remove', '0001-01-01T00:00:00Z')
                ON CONFLICT DO NOTHING;
                """);

            migrationBuilder.CreateIndex(
                name: "IX_membershipRevokedOutbox_DeliveredAtUtc_NextAttemptAtUtc",
                table: "membershipRevokedOutbox",
                columns: new[] { "DeliveredAtUtc", "NextAttemptAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_membershipScopedGrant_OrganizationId_UserId_Scope_ResourceId",
                table: "membershipScopedGrant",
                columns: new[] { "OrganizationId", "UserId", "Scope", "ResourceId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "membershipRevokedOutbox");

            migrationBuilder.DropTable(
                name: "membershipScopedGrant");

            migrationBuilder.DeleteData(
                table: "permission",
                keyColumn: "Id",
                keyValue: new Guid("90000000-0000-0000-0000-000000000008"));

            migrationBuilder.DeleteData(
                table: "permission",
                keyColumn: "Id",
                keyValue: new Guid("90000000-0000-0000-0000-000000000009"));

            migrationBuilder.DeleteData(
                table: "permission",
                keyColumn: "Id",
                keyValue: new Guid("90000000-0000-0000-0000-000000000010"));

            migrationBuilder.DeleteData(
                table: "permission",
                keyColumn: "Id",
                keyValue: new Guid("90000000-0000-0000-0000-000000000011"));
        }
    }
}
