using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MediClaim.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddOrganisationsAndRowLevelSecurity : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Hand-written. EF's generated version adds NOT NULL columns defaulting to an empty GUID, which
            // would break the foreign keys on existing rows. Instead: add nullable, backfill, enforce.
            migrationBuilder.Sql("""
                CREATE TABLE "Organisations" (
                    "Id" uuid NOT NULL PRIMARY KEY,
                    "Name" character varying(200) NOT NULL,
                    "CreatedAt" timestamp with time zone NOT NULL DEFAULT now()
                );

                ALTER TABLE "Users"          ADD COLUMN "OrganisationId" uuid;
                ALTER TABLE "Documents"      ADD COLUMN "OrganisationId" uuid;
                ALTER TABLE "DocumentChunks" ADD COLUMN "OrganisationId" uuid;
                ALTER TABLE "Claims"         ADD COLUMN "OrganisationId" uuid;
                ALTER TABLE "ChatHistory"    ADD COLUMN "OrganisationId" uuid;

                -- Backfill: every existing user gets their own organisation, and their rows move into it.
                UPDATE "Users" SET "OrganisationId" = gen_random_uuid();
                INSERT INTO "Organisations" ("Id", "Name", "CreatedAt")
                SELECT "OrganisationId", "FullName" || chr(39) || 's organisation', now() FROM "Users";
                UPDATE "Documents" d SET "OrganisationId" = u."OrganisationId" FROM "Users" u WHERE u."Id" = d."UserId";
                UPDATE "DocumentChunks" c SET "OrganisationId" = d."OrganisationId" FROM "Documents" d WHERE d."Id" = c."DocumentId";
                UPDATE "Claims" c SET "OrganisationId" = u."OrganisationId" FROM "Users" u WHERE u."Id" = c."UserId";
                UPDATE "ChatHistory" h SET "OrganisationId" = u."OrganisationId" FROM "Users" u WHERE u."Id" = h."UserId";
                -- Rows whose user no longer exists cannot be assigned to a tenant.
                DELETE FROM "ChatHistory" WHERE "OrganisationId" IS NULL;
                DELETE FROM "Claims" WHERE "OrganisationId" IS NULL;
                DELETE FROM "Documents" WHERE "OrganisationId" IS NULL;

                ALTER TABLE "Users"          ALTER COLUMN "OrganisationId" SET NOT NULL;
                ALTER TABLE "Documents"      ALTER COLUMN "OrganisationId" SET NOT NULL;
                ALTER TABLE "DocumentChunks" ALTER COLUMN "OrganisationId" SET NOT NULL;
                ALTER TABLE "Claims"         ALTER COLUMN "OrganisationId" SET NOT NULL;
                ALTER TABLE "ChatHistory"    ALTER COLUMN "OrganisationId" SET NOT NULL;
                """);

            foreach (var table in new[] { "Users", "Documents", "DocumentChunks", "Claims", "ChatHistory" })
            {
                migrationBuilder.CreateIndex($"IX_{table}_OrganisationId", table, "OrganisationId");
                migrationBuilder.AddForeignKey($"FK_{table}_Organisations_OrganisationId", table, "OrganisationId",
                    "Organisations", principalColumn: "Id", onDelete: ReferentialAction.Restrict);
            }

            // Row-level security. The app switches to the mediclaim_tenant role on every connection
            // (TenantConnectionInterceptor), because superusers always bypass RLS and owners bypass it
            // unless FORCE is set. Users and Organisations are not tenant-filtered: sign-in must find
            // the user before a tenant is known.
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'mediclaim_tenant') THEN
                        CREATE ROLE mediclaim_tenant NOLOGIN NOBYPASSRLS;
                    END IF;
                END $$;
                -- The connecting user must be a member to SET ROLE (superusers can anyway).
                DO $$
                BEGIN
                    EXECUTE format('GRANT mediclaim_tenant TO %I', current_user);
                EXCEPTION WHEN others THEN
                    RAISE NOTICE 'Could not grant mediclaim_tenant to %: %', current_user, SQLERRM;
                END $$;
                GRANT USAGE ON SCHEMA public TO mediclaim_tenant;
                GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA public TO mediclaim_tenant;
                ALTER DEFAULT PRIVILEGES IN SCHEMA public GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO mediclaim_tenant;
                """);

            foreach (var table in new[] { "Documents", "DocumentChunks", "Claims", "ChatHistory" })
            {
                migrationBuilder.Sql($"""
                    ALTER TABLE "{table}" ENABLE ROW LEVEL SECURITY;
                    ALTER TABLE "{table}" FORCE ROW LEVEL SECURITY;
                    CREATE POLICY tenant_isolation ON "{table}"
                        USING ("OrganisationId" = NULLIF(current_setting('app.current_tenant', true), '')::uuid)
                        WITH CHECK ("OrganisationId" = NULLIF(current_setting('app.current_tenant', true), '')::uuid);
                    """);
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            foreach (var table in new[] { "Documents", "DocumentChunks", "Claims", "ChatHistory" })
            {
                migrationBuilder.Sql($"""
                    DROP POLICY IF EXISTS tenant_isolation ON "{table}";
                    ALTER TABLE "{table}" NO FORCE ROW LEVEL SECURITY;
                    ALTER TABLE "{table}" DISABLE ROW LEVEL SECURITY;
                    """);
            }

            migrationBuilder.DropForeignKey(
                name: "FK_ChatHistory_Organisations_OrganisationId",
                table: "ChatHistory");

            migrationBuilder.DropForeignKey(
                name: "FK_Claims_Organisations_OrganisationId",
                table: "Claims");

            migrationBuilder.DropForeignKey(
                name: "FK_DocumentChunks_Organisations_OrganisationId",
                table: "DocumentChunks");

            migrationBuilder.DropForeignKey(
                name: "FK_Documents_Organisations_OrganisationId",
                table: "Documents");

            migrationBuilder.DropForeignKey(
                name: "FK_Users_Organisations_OrganisationId",
                table: "Users");

            migrationBuilder.DropTable(
                name: "Organisations");

            migrationBuilder.DropIndex(
                name: "IX_Users_OrganisationId",
                table: "Users");

            migrationBuilder.DropIndex(
                name: "IX_Documents_OrganisationId",
                table: "Documents");

            migrationBuilder.DropIndex(
                name: "IX_DocumentChunks_OrganisationId",
                table: "DocumentChunks");

            migrationBuilder.DropIndex(
                name: "IX_Claims_OrganisationId",
                table: "Claims");

            migrationBuilder.DropIndex(
                name: "IX_ChatHistory_OrganisationId",
                table: "ChatHistory");

            migrationBuilder.DropColumn(
                name: "OrganisationId",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "OrganisationId",
                table: "Documents");

            migrationBuilder.DropColumn(
                name: "OrganisationId",
                table: "DocumentChunks");

            migrationBuilder.DropColumn(
                name: "OrganisationId",
                table: "Claims");

            migrationBuilder.DropColumn(
                name: "OrganisationId",
                table: "ChatHistory");
        }
    }
}
