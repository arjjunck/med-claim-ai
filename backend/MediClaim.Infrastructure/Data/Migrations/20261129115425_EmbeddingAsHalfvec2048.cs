using Microsoft.EntityFrameworkCore.Migrations;
using Pgvector;

#nullable disable

namespace MediClaim.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class EmbeddingAsHalfvec2048 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterDatabase()
                .Annotation("Npgsql:PostgresExtension:vector", ",,");

            // Hand-edited: EF generates a plain ALTER COLUMN, which Postgres rejects for text -> halfvec.
            // Existing embeddings are stored as "0.1,0.2,..." (2048 values from Nemotron), so wrapping
            // them in [] makes valid literals. Converts in place: no re-embedding and no API calls.
            migrationBuilder.Sql("""
                ALTER TABLE "DocumentChunks"
                ALTER COLUMN "Embedding" TYPE halfvec(2048)
                USING CASE WHEN "Embedding" IS NULL THEN NULL
                           ELSE ('[' || "Embedding" || ']')::halfvec(2048) END;
                """);

            migrationBuilder.CreateIndex(
                name: "IX_DocumentChunks_Embedding",
                table: "DocumentChunks",
                column: "Embedding")
                .Annotation("Npgsql:IndexMethod", "hnsw")
                .Annotation("Npgsql:IndexOperators", new[] { "halfvec_cosine_ops" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_DocumentChunks_Embedding",
                table: "DocumentChunks");

            migrationBuilder.AlterDatabase()
                .OldAnnotation("Npgsql:PostgresExtension:vector", ",,");

            // Back to the comma-separated text format the old value converter expects.
            migrationBuilder.Sql("""
                ALTER TABLE "DocumentChunks"
                ALTER COLUMN "Embedding" TYPE text
                USING trim(both '[]' from "Embedding"::text);
                """);
        }
    }
}
