using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MediClaim.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddDocumentVersioning : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ContentHash",
                table: "Documents",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsActive",
                table: "Documents",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<int>(
                name: "Version",
                table: "Documents",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<string>(
                name: "EmbeddingModel",
                table: "DocumentChunks",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Documents_OrganisationId_ContentHash",
                table: "Documents",
                columns: new[] { "OrganisationId", "ContentHash" });

            migrationBuilder.CreateIndex(
                name: "IX_Documents_OrganisationId_FileName",
                table: "Documents",
                columns: new[] { "OrganisationId", "FileName" });

            // Existing chunks were embedded with the app's default model before this column existed.
            migrationBuilder.Sql("""
                UPDATE "DocumentChunks" SET "EmbeddingModel" = 'nvidia/nemotron-3.5-embed-1b'
                WHERE "Embedding" IS NOT NULL AND "EmbeddingModel" IS NULL;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Documents_OrganisationId_ContentHash",
                table: "Documents");

            migrationBuilder.DropIndex(
                name: "IX_Documents_OrganisationId_FileName",
                table: "Documents");

            migrationBuilder.DropColumn(
                name: "ContentHash",
                table: "Documents");

            migrationBuilder.DropColumn(
                name: "IsActive",
                table: "Documents");

            migrationBuilder.DropColumn(
                name: "Version",
                table: "Documents");

            migrationBuilder.DropColumn(
                name: "EmbeddingModel",
                table: "DocumentChunks");
        }
    }
}
