using Fenwick.Api.Domain;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace Fenwick.Api.Data;

/// <summary>
/// The application data context. Extends the Identity context so auth tables and domain tables
/// live in one schema. EF migrations are the source of truth for the database, reviewed like code.
/// </summary>
public class FenwickDbContext(DbContextOptions<FenwickDbContext> options)
    : IdentityDbContext<ApplicationUser>(options)
{
    // --- P1 core tables ---
    public DbSet<Character> Characters => Set<Character>();
    public DbSet<CharacterRatingRules> CharacterRatingRules => Set<CharacterRatingRules>();

    // --- World graph: towns, the location facet, and the people/place + people/people relations ---
    public DbSet<Town> Towns => Set<Town>();
    public DbSet<Place> Places => Set<Place>();
    public DbSet<Affiliation> Affiliations => Set<Affiliation>();
    public DbSet<Relationship> Relationships => Set<Relationship>();
    public DbSet<AuthoredIdentity> AuthoredIdentities => Set<AuthoredIdentity>();
    public DbSet<Session> Sessions => Set<Session>();
    public DbSet<SessionModes> SessionModes => Set<SessionModes>();
    public DbSet<MemoryEvent> MemoryEvents => Set<MemoryEvent>();
    public DbSet<SessionMemoryDigest> SessionMemoryDigests => Set<SessionMemoryDigest>();
    public DbSet<WorldFact> WorldFacts => Set<WorldFact>();
    public DbSet<MinorSafetyAuditEvent> MinorSafetyAuditEvents => Set<MinorSafetyAuditEvent>();

    // --- Stub tables (shape settled now; logic lands in P3/P5) ---
    public DbSet<ImageAsset> ImageAssets => Set<ImageAsset>();
    public DbSet<ImageScore> ImageScores => Set<ImageScore>();
    public DbSet<LoraAsset> LoraAssets => Set<LoraAsset>();
    public DbSet<RenderJob> RenderJobs => Set<RenderJob>();
    public DbSet<SessionClone> SessionClones => Set<SessionClone>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        // Store all enums as strings for readable, stable, migration-friendly columns.
        builder.Entity<Character>(e =>
        {
            e.Property(c => c.CharacterType).HasConversion<string>();
            e.Property(c => c.Personality).HasColumnType("jsonb");
            e.Property(c => c.Mood).HasColumnType("jsonb");
            e.HasOne(c => c.RatingRules)
                .WithOne(r => r.Character)
                .HasForeignKey<CharacterRatingRules>(r => r.CharacterId);
        });

        builder.Entity<CharacterRatingRules>(e =>
        {
            e.Property(r => r.MaxRatingExcl).HasConversion<string>();
            e.Property(r => r.MinRatingIncl).HasConversion<string>();
            e.Property(r => r.InteractionFloor).HasConversion<string>();
            e.HasIndex(r => r.CharacterId).IsUnique();
        });

        builder.Entity<Town>(e =>
        {
            e.HasKey(t => t.TownId);
            // "One town over" — a self-reference, never cascading.
            e.HasOne(t => t.NeighborTown)
                .WithMany()
                .HasForeignKey(t => t.NeighborTownId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        // Place is the location-only facet; it shares its PK with the owning Character (1:1), so
        // deleting the location row deletes its facet. Town and parent links never cascade.
        builder.Entity<Place>(e =>
        {
            e.HasKey(p => p.CharacterId);
            e.Property(p => p.Category).HasConversion<string>();
            e.HasOne(p => p.Character)
                .WithOne()
                .HasForeignKey<Place>(p => p.CharacterId)
                .OnDelete(DeleteBehavior.Cascade);
            e.HasOne(p => p.Town)
                .WithMany()
                .HasForeignKey(p => p.TownId)
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne(p => p.ParentLocation)
                .WithMany()
                .HasForeignKey(p => p.ParentLocationId)
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(p => p.TownId);
        });

        // Affiliation: the durable person -> place bond. Both FKs point at Character, so neither
        // cascades (avoids multiple cascade paths on the character table).
        builder.Entity<Affiliation>(e =>
        {
            e.HasKey(a => a.AffiliationId);
            e.Property(a => a.Kind).HasConversion<string>();
            e.HasOne(a => a.Character)
                .WithMany()
                .HasForeignKey(a => a.CharacterId)
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne(a => a.Location)
                .WithMany()
                .HasForeignKey(a => a.LocationId)
                .OnDelete(DeleteBehavior.Restrict);
            // At most one bond of a given kind between a person and a place.
            e.HasIndex(a => new { a.CharacterId, a.LocationId, a.Kind }).IsUnique();
            e.HasIndex(a => a.LocationId);
        });

        // Relationship: the directed person <-> person edge. Two FKs to Character, neither cascading.
        builder.Entity<Relationship>(e =>
        {
            e.HasKey(r => r.RelationshipId);
            e.Property(r => r.Kind).HasConversion<string>();
            e.HasOne(r => r.FromCharacter)
                .WithMany()
                .HasForeignKey(r => r.FromCharacterId)
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne(r => r.ToCharacter)
                .WithMany()
                .HasForeignKey(r => r.ToCharacterId)
                .OnDelete(DeleteBehavior.Restrict);
            // One edge of a given kind in a given direction between two characters.
            e.HasIndex(r => new { r.FromCharacterId, r.ToCharacterId, r.Kind }).IsUnique();
            e.HasIndex(r => r.ToCharacterId);
        });

        // AuthoredIdentity: provenance from a canonical minor to a deliberately authored adult. Both
        // FKs point at Character and never cascade. At most one adult identity per origin minor.
        builder.Entity<AuthoredIdentity>(e =>
        {
            e.HasKey(a => a.AuthoredIdentityId);
            e.HasOne(a => a.OriginCharacter)
                .WithMany()
                .HasForeignKey(a => a.OriginCharacterId)
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne(a => a.AdultCharacter)
                .WithMany()
                .HasForeignKey(a => a.AdultCharacterId)
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(a => a.OriginCharacterId).IsUnique();
            e.HasIndex(a => a.AdultCharacterId).IsUnique();
        });

        builder.Entity<Session>(e =>
        {
            e.HasOne(s => s.Owner)
                .WithMany()
                .HasForeignKey(s => s.OwnerUserId)
                .OnDelete(DeleteBehavior.Cascade);
            e.HasOne(s => s.Modes)
                .WithOne(m => m.Session)
                .HasForeignKey<SessionModes>(m => m.SessionId);
            e.HasIndex(s => s.OwnerUserId);
        });

        // SessionModes shares its PK with Session (one-to-one).
        builder.Entity<SessionModes>(e =>
        {
            e.HasKey(m => m.SessionId);
            e.Property(m => m.ContentRating).HasConversion<string>();
        });

        builder.Entity<MemoryEvent>(e =>
        {
            e.HasKey(m => m.MemoryId);
            e.Property(m => m.Kind).HasConversion<string>();
            e.HasIndex(m => new { m.SessionId, m.CharacterId, m.TurnIndex });
            e.HasIndex(m => new { m.SessionId, m.Kind });
            e.HasOne(m => m.Session).WithMany().HasForeignKey(m => m.SessionId);
            e.HasOne(m => m.Character).WithMany().HasForeignKey(m => m.CharacterId);
        });

        // The digest is one row per (session, character) — shared composite PK.
        builder.Entity<SessionMemoryDigest>(e =>
        {
            e.HasKey(d => new { d.SessionId, d.CharacterId });
        });

        // An objective world fact is session + location scoped (SCRUM-10) — perceived by presence, not
        // held per character. Indexed for "the facts true at this location in this session".
        builder.Entity<WorldFact>(e =>
        {
            e.HasKey(f => f.WorldFactId);
            e.HasOne(f => f.Session).WithMany().HasForeignKey(f => f.SessionId);
            e.HasIndex(f => new { f.SessionId, f.LocationId });
        });

        builder.Entity<MinorSafetyAuditEvent>(e =>
        {
            e.HasKey(a => a.AuditEventId);
            e.Property(a => a.SessionRating).HasConversion<string>();
            e.HasIndex(a => a.SessionId);
            e.HasIndex(a => a.CreatedAt);
        });

        builder.Entity<ImageAsset>(e =>
        {
            e.Property(i => i.Source).HasConversion<string>();
            e.Property(i => i.Status).HasConversion<string>();
            // Supports "find the approved image for this character" without a scan.
            e.HasIndex(i => new { i.CharacterId, i.Status });
        });

        builder.Entity<ImageScore>(e =>
        {
            e.Property(i => i.ScoredBy).HasConversion<string>();
            e.Property(i => i.Categories).HasColumnType("jsonb");
            e.HasIndex(i => new { i.ImageAssetId, i.IsCurrent });
        });

        builder.Entity<LoraAsset>(e =>
        {
            e.HasKey(l => l.LoraId);
            e.Property(l => l.Source).HasConversion<string>();
        });

        builder.Entity<RenderJob>(e =>
        {
            e.Property(j => j.Status).HasConversion<string>();
            // The worker scans for the oldest queued job.
            e.HasIndex(j => new { j.Status, j.CreatedAt });
        });

        builder.Entity<SessionClone>(e =>
        {
            e.HasIndex(s => s.SourceSessionId);
            e.HasIndex(s => s.CloneSessionId);
        });
    }
}
