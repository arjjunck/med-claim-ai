using MediClaim.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace MediClaim.Infrastructure.Data;

public class MediClaimDbContext : DbContext
{
    public MediClaimDbContext(DbContextOptions<MediClaimDbContext> options)
        : base(options)
    {
    }

    public DbSet<Organisation> Organisations => Set<Organisation>();
    public DbSet<AppUser> Users => Set<AppUser>();
    public DbSet<UploadedDocument> Documents => Set<UploadedDocument>();
    public DbSet<DocumentChunk> DocumentChunks => Set<DocumentChunk>();
    public DbSet<ClaimRecord> Claims => Set<ClaimRecord>();
    public DbSet<ChatHistory> ChatHistory => Set<ChatHistory>();
    public DbSet<IngestionJob> IngestionJobs => Set<IngestionJob>();
    public DbSet<AgentRun> AgentRuns => Set<AgentRun>();
    public DbSet<AgentToolCall> AgentToolCalls => Set<AgentToolCall>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // Every tenant-owned table: indexed OrganisationId with a foreign key. Row-level security policies
        // on these tables are created in the AddOrganisationsAndRowLevelSecurity migration.
        foreach (var type in new[] { typeof(UploadedDocument), typeof(DocumentChunk), typeof(ClaimRecord), typeof(ChatHistory), typeof(IngestionJob), typeof(AgentRun), typeof(AgentToolCall) })
        {
            modelBuilder.Entity(type).HasIndex(nameof(ITenantOwned.OrganisationId));
            modelBuilder.Entity(type).HasOne(typeof(Organisation)).WithMany()
                .HasForeignKey(nameof(ITenantOwned.OrganisationId)).OnDelete(DeleteBehavior.Restrict);
        }

        modelBuilder.HasPostgresExtension("vector");

        modelBuilder.Entity<Organisation>(entity =>
        {
            entity.ToTable("Organisations");
            entity.HasKey(o => o.Id);
            entity.Property(o => o.Name).HasMaxLength(200).IsRequired();
        });

        modelBuilder.Entity<AppUser>(entity =>
        {
            entity.HasOne<Organisation>().WithMany().HasForeignKey(u => u.OrganisationId).OnDelete(DeleteBehavior.Restrict);
            entity.ToTable("Users");
            entity.HasKey(u => u.Id);
            entity.HasIndex(u => u.Email).IsUnique();
            entity.Property(u => u.FullName).HasMaxLength(150).IsRequired();
            entity.Property(u => u.Email).HasMaxLength(250).IsRequired();
            entity.Property(u => u.PasswordHash).IsRequired();
        });

        modelBuilder.Entity<UploadedDocument>(entity =>
        {
            entity.ToTable("Documents");
            entity.HasKey(d => d.Id);
            entity.Property(d => d.FileName).HasMaxLength(300).IsRequired();
            entity.Property(d => d.DocumentType).HasMaxLength(50).IsRequired();
            entity.Property(d => d.ContentHash).HasMaxLength(64);
            entity.Property(d => d.IsActive).HasDefaultValue(true);
            entity.Property(d => d.Version).HasDefaultValue(1);
            entity.HasIndex(d => new { d.OrganisationId, d.ContentHash });
            entity.HasIndex(d => new { d.OrganisationId, d.FileName });
            entity.HasMany(d => d.Chunks)
                  .WithOne(c => c.Document)
                  .HasForeignKey(c => c.DocumentId)
                  .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<DocumentChunk>(entity =>
        {
            entity.ToTable("DocumentChunks");
            entity.HasKey(c => c.Id);
            entity.Property(c => c.Content).IsRequired();
            entity.Property(c => c.SourcePage).HasMaxLength(50);
            entity.Property(c => c.EmbeddingModel).HasMaxLength(200);
            entity.Property(c => c.Embedding).HasColumnType("halfvec(2048)");
            // Nemotron returns 2048 dimensions. HNSW on `vector` stops at 2000, so we store
            // 16-bit halfvec (HNSW limit 4000). Approximate nearest-neighbour index for <=>.
            entity.HasIndex(c => c.Embedding)
                  .HasMethod("hnsw")
                  .HasOperators("halfvec_cosine_ops");
        });

        modelBuilder.Entity<ClaimRecord>(entity =>
        {
            entity.ToTable("Claims");
            entity.HasKey(c => c.Id);
            entity.Property(c => c.ClaimNumber).HasMaxLength(100).IsRequired();
            entity.Property(c => c.PatientReference).HasMaxLength(100).IsRequired();
            entity.Property(c => c.ProcedureCode).HasMaxLength(100).IsRequired();
            entity.Property(c => c.ProviderName).HasMaxLength(200).IsRequired();
            entity.Property(c => c.RiskLevel).HasMaxLength(30).IsRequired();
            entity.Property(c => c.Amount).HasPrecision(18, 2);
            entity.Property(c => c.Description).HasMaxLength(1000);
        });

        modelBuilder.Entity<AgentRun>(entity =>
        {
            entity.ToTable("AgentRuns");
            entity.HasKey(r => r.Id);
            entity.Property(r => r.Status).HasMaxLength(20).IsRequired();
            entity.Property(r => r.Verdict).HasMaxLength(20);
            entity.Property(r => r.Reasons).HasColumnType("jsonb").IsRequired();
            entity.Property(r => r.Citations).HasColumnType("jsonb").IsRequired();
            entity.Property(r => r.Model).HasMaxLength(200);
            entity.Property(r => r.HumanDecision).HasMaxLength(20);
            entity.HasIndex(r => r.ClaimId);
            entity.HasOne<ClaimRecord>().WithMany().HasForeignKey(r => r.ClaimId).OnDelete(DeleteBehavior.Cascade);
            // Verdicts are constrained in the database too: "approved" can never be stored.
            entity.ToTable(t => t.HasCheckConstraint("CK_AgentRuns_Verdict", "\"Verdict\" IS NULL OR \"Verdict\" IN ('flagged', 'no_issues')"));
        });

        modelBuilder.Entity<AgentToolCall>(entity =>
        {
            entity.ToTable("AgentToolCalls");
            entity.HasKey(c => c.Id);
            entity.Property(c => c.Tool).HasMaxLength(100).IsRequired();
            entity.Property(c => c.Input).HasColumnType("jsonb").IsRequired();
            entity.Property(c => c.Output).HasColumnType("jsonb");
            entity.HasIndex(c => new { c.RunId, c.Step });
            entity.HasOne<AgentRun>().WithMany().HasForeignKey(c => c.RunId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<IngestionJob>(entity =>
        {
            entity.ToTable("IngestionJobs");
            entity.HasKey(j => j.Id);
            entity.Property(j => j.FileName).HasMaxLength(300).IsRequired();
            entity.Property(j => j.Status).HasMaxLength(20).IsRequired();
            entity.Property(j => j.Error).HasMaxLength(2000);
            entity.HasIndex(j => new { j.Status, j.NextAttemptAt });
        });

        modelBuilder.Entity<ChatHistory>(entity =>
        {
            entity.ToTable("ChatHistory");
            entity.HasKey(c => c.Id);
            entity.Property(c => c.Question).IsRequired();
            entity.Property(c => c.Answer).IsRequired();
            entity.Property(c => c.Model).HasMaxLength(200);
            entity.Property(c => c.EmbeddingModel).HasMaxLength(200);
            entity.Property(c => c.TraceId).HasMaxLength(64);
            entity.Property(c => c.FeedbackComment).HasMaxLength(2000);
            entity.HasIndex(c => c.Rating);
        });
    }
}
