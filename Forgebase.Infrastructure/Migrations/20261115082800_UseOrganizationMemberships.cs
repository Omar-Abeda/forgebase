using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Forgebase.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class UseOrganizationMemberships : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_organization_user_OwnerId",
                table: "organization");

            migrationBuilder.DropForeignKey(
                name: "FK_user_organization_OrganizationId",
                table: "user");

            migrationBuilder.DropIndex(
                name: "IX_user_OrganizationId",
                table: "user");

            migrationBuilder.DropIndex(
                name: "IX_organization_OwnerId",
                table: "organization");

            migrationBuilder.CreateTable(
                name: "organizationMembership",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OrganizationId = table.Column<Guid>(type: "uuid", nullable: false),
                    OrgUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    IsOwner = table.Column<bool>(type: "boolean", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    SuspendedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_organizationMembership", x => x.Id);
                    table.ForeignKey(
                        name: "FK_organizationMembership_organization_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "organization",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_organizationMembership_user_OrgUserId",
                        column: x => x.OrgUserId,
                        principalTable: "user",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_organizationMembership_OrganizationId_OrgUserId",
                table: "organizationMembership",
                columns: new[] { "OrganizationId", "OrgUserId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_organizationMembership_OrgUserId",
                table: "organizationMembership",
                column: "OrgUserId");
            // Preserve both existing membership and ownership before removing the old columns.
            migrationBuilder.Sql("""
                INSERT INTO "organizationMembership"
                    ("Id", "OrganizationId", "OrgUserId", "IsOwner", "Status",
                     "CreatedAt", "UpdatedAt", "IsDeleted")
                SELECT gen_random_uuid(), links.org_id, links.user_id, bool_or(links.is_owner), 0,
                       CURRENT_TIMESTAMP, CURRENT_TIMESTAMP, false
                FROM (
                    SELECT "OrganizationId" AS org_id, "Id" AS user_id, false AS is_owner
                    FROM "user" WHERE "OrganizationId" IS NOT NULL
                    UNION ALL
                    SELECT "Id", "OwnerId", true FROM "organization"
                ) AS links
                GROUP BY links.org_id, links.user_id;
                """);

            migrationBuilder.DropColumn(
                name: "OrganizationId",
                table: "user");

            migrationBuilder.DropColumn(
                name: "OwnerId",
                table: "organization");

        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "OrganizationId",
                table: "user",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "OwnerId",
                table: "organization",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            // Reject rollback if the old model cannot represent the current relationships.
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM "organizationMembership" GROUP BY "OrgUserId" HAVING count(*) > 1)
                       OR EXISTS (
                           SELECT 1 FROM "organization" o
                           LEFT JOIN "organizationMembership" m ON m."OrganizationId" = o."Id" AND m."IsOwner"
                           GROUP BY o."Id" HAVING count(m."Id") <> 1
                       )
                    THEN RAISE EXCEPTION 'Cannot restore the old model without losing membership or ownership data.';
                    END IF;
                END $$;
                UPDATE "user" u SET "OrganizationId" = m."OrganizationId"
                FROM "organizationMembership" m WHERE m."OrgUserId" = u."Id";
                UPDATE "organization" o SET "OwnerId" = m."OrgUserId"
                FROM "organizationMembership" m WHERE m."OrganizationId" = o."Id" AND m."IsOwner";
                """);

            migrationBuilder.DropTable(name: "organizationMembership");

            migrationBuilder.CreateIndex(
                name: "IX_user_OrganizationId",
                table: "user",
                column: "OrganizationId");

            migrationBuilder.CreateIndex(
                name: "IX_organization_OwnerId",
                table: "organization",
                column: "OwnerId",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_organization_user_OwnerId",
                table: "organization",
                column: "OwnerId",
                principalTable: "user",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_user_organization_OrganizationId",
                table: "user",
                column: "OrganizationId",
                principalTable: "organization",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }
    }
}
