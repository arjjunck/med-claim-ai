using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MediClaim.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddChunkFullTextSearch : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Full-text search for hybrid retrieval. A generated column stays in sync with Content
            // automatically. It is deliberately not mapped in EF: only HybridSearchService's SQL reads it.
            migrationBuilder.Sql("""
                ALTER TABLE "DocumentChunks"
                ADD COLUMN "SearchVector" tsvector
                GENERATED ALWAYS AS (to_tsvector('english', "Content")) STORED;

                CREATE INDEX "IX_DocumentChunks_SearchVector" ON "DocumentChunks" USING gin ("SearchVector");
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP INDEX "IX_DocumentChunks_SearchVector";
                ALTER TABLE "DocumentChunks" DROP COLUMN "SearchVector";
                """);
        }
    }
}
