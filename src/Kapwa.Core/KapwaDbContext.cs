using Kapwa.Core.Model;

using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kapwa.Core;

public class KapwaDbContext(DbContextOptions<KapwaDbContext> options) : IdentityUserContext<User, Guid>(options)
{
    public DbSet<Tree> Trees => Set<Tree>();

    public DbSet<AccessToken> AccessTokens => Set<AccessToken>();

    public DbSet<AuditEntry> AuditEntries => Set<AuditEntry>();

    public DbSet<IdempotencyRecord> IdempotencyRecords => Set<IdempotencyRecord>();

    public DbSet<Source> Sources => Set<Source>();

    public DbSet<Citation> Citations => Set<Citation>();

    public DbSet<RecordPerson> RecordPersons => Set<RecordPerson>();

    public DbSet<EntryName> EntryNames => Set<EntryName>();

    public DbSet<CitationLink> CitationLinks => Set<CitationLink>();

    public DbSet<Claim> Claims => Set<Claim>();

    public DbSet<ClaimParticipant> ClaimParticipants => Set<ClaimParticipant>();

    public DbSet<Person> Persons => Set<Person>();

    public DbSet<PersonName> PersonNames => Set<PersonName>();

    public DbSet<Fact> Facts => Set<Fact>();

    public DbSet<FactParticipant> FactParticipants => Set<FactParticipant>();

    public DbSet<Relationship> Relationships => Set<Relationship>();

    public DbSet<IdentityLink> IdentityLinks => Set<IdentityLink>();

    public DbSet<SupportLink> SupportLinks => Set<SupportLink>();

    public DbSet<Repository> Repositories => Set<Repository>();

    public DbSet<Place> Places => Set<Place>();

    public DbSet<NamePart> NameParts => Set<NamePart>();

    public DbSet<ExternalId> ExternalIds => Set<ExternalId>();

    public DbSet<MediaItem> Media => Set<MediaItem>();

    public Guid? CurrentTreeId { get; set; }

    // Set only while a user's own trees are listed, when no tree is selected yet.
    public Guid? CurrentOwnerId { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<User>(user =>
        {
            user.ToTable("Users");
            user.Property(u => u.Id).ValueGeneratedNever();
            user.Property(u => u.UserName).HasMaxLength(User.UserNameMaxLength);
            user.HasIndex(u => u.UserName).IsUnique();
        });

        modelBuilder.Entity<Tree>(tree =>
        {
            tree.Property(t => t.Id).ValueGeneratedNever();
            tree.Property(t => t.Version).HasDefaultValue(1).IsConcurrencyToken();
            tree.HasOne<User>().WithMany().HasForeignKey(t => t.OwnerUserId);
            tree.HasQueryFilter(
                QueryFilterNames.TreeScope,
                t => t.Id == CurrentTreeId || (CurrentTreeId == null && CurrentOwnerId != null && t.OwnerUserId == CurrentOwnerId));
            tree.HasQueryFilter(QueryFilterNames.SoftDelete, t => t.DeletedAt == null);
        });

        modelBuilder.Entity<AuditEntry>(audit =>
        {
            audit.Property(a => a.Id).ValueGeneratedNever();
            audit.Property(a => a.ClientName).HasMaxLength(AccessToken.ClientNameMaxLength);
            audit.Property(a => a.OperationType).HasConversion<string>();
            audit.HasIndex(a => a.BatchId);
            audit.HasQueryFilter(QueryFilterNames.TreeScope, a => a.TreeId == CurrentTreeId);
        });

        modelBuilder.Entity<IdempotencyRecord>(record =>
        {
            record.Property(r => r.Id).ValueGeneratedNever();
            record.Property(r => r.RequestHash).HasMaxLength(64);
            record.HasIndex(r => new { r.UserId, r.ClientId, r.Key }).IsUnique();
        });

        modelBuilder.Entity<AccessToken>(token =>
        {
            token.Property(t => t.Id).ValueGeneratedNever();
            token.Property(t => t.ClientName).HasMaxLength(AccessToken.ClientNameMaxLength);
            token.Property(t => t.Scope).HasConversion<string>();
            token.HasIndex(t => t.TokenHash).IsUnique();
            token.HasOne<User>().WithMany().HasForeignKey(t => t.UserId);
        });

        ConfigureTreeRecord<Source>(modelBuilder, source =>
        {
            source.Property(s => s.Title).HasMaxLength(TextLimits.Short);
            source.Property(s => s.TemplateKey).HasMaxLength(TextLimits.Short);
            source.Property(s => s.Fields).HasColumnType("jsonb");
            source.HasOne<Repository>().WithMany().HasForeignKey(s => s.RepositoryId).OnDelete(DeleteBehavior.Restrict);
            source.HasOne<Source>().WithMany().HasForeignKey(s => s.DerivedFromSourceId).OnDelete(DeleteBehavior.Restrict);
        });

        ConfigureTreeRecord<Citation>(modelBuilder, citation =>
        {
            citation.Property(c => c.Book).HasMaxLength(TextLimits.Short);
            citation.Property(c => c.Folio).HasMaxLength(TextLimits.Short);
            citation.Property(c => c.FolioSide).HasMaxLength(TextLimits.Short);
            citation.Property(c => c.EntryNumber).HasMaxLength(TextLimits.Short);
            citation.Property(c => c.Film).HasMaxLength(TextLimits.Short);
            citation.Property(c => c.ImageNumber).HasMaxLength(TextLimits.Short);
            citation.Property(c => c.Url).HasMaxLength(TextLimits.Short);
            citation.Property(c => c.TemplateKey).HasMaxLength(TextLimits.Short);
            citation.Property(c => c.Fields).HasColumnType("jsonb");
            citation.HasOne<Source>().WithMany().HasForeignKey(c => c.SourceId).OnDelete(DeleteBehavior.Restrict);
            citation
                .HasIndex(c => new { c.TreeId, c.SourceId, c.Film, c.ImageNumber, c.EntryNumber })
                .IsUnique()
                .HasFilter("\"DeletedAt\" IS NULL");
        });

        ConfigureTreeRecord<RecordPerson>(modelBuilder, recordPerson =>
        {
            recordPerson.Property(r => r.NameAsWritten).HasMaxLength(TextLimits.Short);
            recordPerson.HasOne<Citation>().WithMany().HasForeignKey(r => r.CitationId).OnDelete(DeleteBehavior.Restrict);
        });

        ConfigureTreeRecord<EntryName>(modelBuilder, entryName =>
        {
            entryName.Property(n => n.NameAsWritten).HasMaxLength(TextLimits.Short);
            entryName.Property(n => n.Description).HasMaxLength(TextLimits.Long);
            entryName.HasOne<Citation>().WithMany().HasForeignKey(n => n.CitationId).OnDelete(DeleteBehavior.Restrict);
            entryName.HasOne<Person>().WithMany().HasForeignKey(n => n.PersonId).OnDelete(DeleteBehavior.Restrict);
            entryName.HasIndex(n => n.PersonId);
        });

        ConfigureTreeRecord<CitationLink>(modelBuilder, link =>
        {
            link.Property(l => l.Quote).HasMaxLength(TextLimits.Long);
            link.Property(l => l.Note).HasMaxLength(TextLimits.Long);
            link.HasOne<Citation>().WithMany().HasForeignKey(l => l.CitationId).OnDelete(DeleteBehavior.Restrict);
            link.HasOne<Fact>().WithMany().HasForeignKey(l => l.FactId).OnDelete(DeleteBehavior.Restrict);
            link.HasOne<Relationship>().WithMany().HasForeignKey(l => l.RelationshipId).OnDelete(DeleteBehavior.Restrict);
            link.HasIndex(l => l.FactId);
            link.HasIndex(l => l.RelationshipId);
            link.ToTable(t => t.HasCheckConstraint("CK_CitationLinks_OneTarget", "(\"FactId\" IS NULL) <> (\"RelationshipId\" IS NULL)"));
        });

        ConfigureTreeRecord<Claim>(modelBuilder, claim =>
        {
            claim.Property(c => c.Type).HasMaxLength(TextLimits.Short);
            claim.Property(c => c.Value).HasMaxLength(TextLimits.Long);
            claim.Property(c => c.DateAsWritten).HasMaxLength(TextLimits.Short);
            claim.Property(c => c.PlaceAsWritten).HasMaxLength(TextLimits.Short);
            claim.Property(c => c.Informant).HasMaxLength(TextLimits.Long);
            claim.Property(c => c.Quality).HasMaxLength(TextLimits.Short);
            claim.Property(c => c.Date).HasMaxLength(TextLimits.Short);
            claim.Property(c => c.DateQualifier).HasMaxLength(TextLimits.Short);
            claim.Property(c => c.Calendar).HasMaxLength(TextLimits.Short).HasDefaultValue(Vocabulary.Gregorian);
            claim.HasOne<Citation>().WithMany().HasForeignKey(c => c.CitationId).OnDelete(DeleteBehavior.Restrict);
        });

        ConfigureTreeRecord<ClaimParticipant>(modelBuilder, participant =>
        {
            participant.Property(p => p.Role).HasMaxLength(TextLimits.Short);
            participant.Property(p => p.RoleAsWritten).HasMaxLength(TextLimits.Short);
            participant.HasOne<Claim>().WithMany().HasForeignKey(p => p.ClaimId).OnDelete(DeleteBehavior.Restrict);
            participant.HasOne<RecordPerson>().WithMany().HasForeignKey(p => p.RecordPersonId).OnDelete(DeleteBehavior.Restrict);
        });

        ConfigureTreeRecord<Person>(modelBuilder, person =>
        {
            person.Property(p => p.Sex).HasMaxLength(TextLimits.Short);
            person.Property(p => p.LivingStatus).HasMaxLength(TextLimits.Short);
        });

        ConfigureTreeRecord<PersonName>(modelBuilder, name =>
        {
            name.Property(n => n.NameAsWritten).HasMaxLength(TextLimits.Short);
            name.HasOne<Person>().WithMany().HasForeignKey(n => n.PersonId).OnDelete(DeleteBehavior.Restrict);
        });

        ConfigureTreeRecord<Fact>(modelBuilder, fact =>
        {
            fact.Property(f => f.Type).HasMaxLength(TextLimits.Short);
            fact.Property(f => f.Value).HasMaxLength(TextLimits.Long);
            fact.Property(f => f.DateAsWritten).HasMaxLength(TextLimits.Short);
            fact.Property(f => f.PlaceAsWritten).HasMaxLength(TextLimits.Short);
            fact.Property(f => f.Date).HasMaxLength(TextLimits.Short);
            fact.Property(f => f.DateQualifier).HasMaxLength(TextLimits.Short);
            fact.Property(f => f.Calendar).HasMaxLength(TextLimits.Short).HasDefaultValue(Vocabulary.Gregorian);
            fact.HasOne<Place>().WithMany().HasForeignKey(f => f.PlaceId).OnDelete(DeleteBehavior.Restrict);
        });

        ConfigureTreeRecord<FactParticipant>(modelBuilder, participant =>
        {
            participant.Property(p => p.Role).HasMaxLength(TextLimits.Short);
            participant.Property(p => p.RoleAsWritten).HasMaxLength(TextLimits.Short);
            participant.HasOne<Fact>().WithMany().HasForeignKey(p => p.FactId).OnDelete(DeleteBehavior.Restrict);
            participant.HasOne<Person>().WithMany().HasForeignKey(p => p.PersonId).OnDelete(DeleteBehavior.Restrict);
        });

        ConfigureTreeRecord<Relationship>(modelBuilder, relationship =>
        {
            relationship.Property(r => r.Kind).HasMaxLength(TextLimits.Short);
            relationship.Property(r => r.RelationshipType).HasMaxLength(TextLimits.Short);
            relationship.Property(r => r.Status).HasMaxLength(TextLimits.Short);
            relationship.HasOne<Person>().WithMany().HasForeignKey(r => r.FromPersonId).OnDelete(DeleteBehavior.Restrict);
            relationship.HasOne<Person>().WithMany().HasForeignKey(r => r.ToPersonId).OnDelete(DeleteBehavior.Restrict);
        });

        ConfigureTreeRecord<Repository>(modelBuilder, repository =>
        {
            repository.Property(r => r.Name).HasMaxLength(TextLimits.Short);
            repository.HasIndex(r => new { r.TreeId, r.Name })
                .IsUnique()
                .HasFilter("\"DeletedAt\" IS NULL");
        });

        ConfigureTreeRecord<Place>(modelBuilder, place =>
        {
            place.Property(p => p.Name).HasMaxLength(TextLimits.Short);
            place.HasOne<Place>().WithMany().HasForeignKey(p => p.ParentPlaceId).OnDelete(DeleteBehavior.Restrict);
        });

        ConfigureTreeRecord<NamePart>(modelBuilder, part =>
        {
            part.Property(p => p.Type).HasMaxLength(TextLimits.Short);
            part.Property(p => p.Value).HasMaxLength(TextLimits.Short);
            part.HasOne<PersonName>().WithMany().HasForeignKey(p => p.PersonNameId).OnDelete(DeleteBehavior.Restrict);
        });

        ConfigureTreeRecord<ExternalId>(modelBuilder, externalId =>
        {
            externalId.Property(e => e.RecordType).HasMaxLength(TextLimits.Short);
            externalId.Property(e => e.System).HasMaxLength(TextLimits.Short);
            externalId.Property(e => e.Value).HasMaxLength(TextLimits.Short);
            externalId.HasIndex(e => new { e.TreeId, e.System, e.Value })
                .IsUnique()
                .HasFilter("\"DeletedAt\" IS NULL");
        });

        ConfigureTreeRecord<MediaItem>(modelBuilder, media =>
        {
            media.Property(m => m.ContentType).HasMaxLength(TextLimits.Short);
            media.Property(m => m.Sha256).HasMaxLength(64);
            media.Property(m => m.Caption).HasMaxLength(TextLimits.Long);
            media.HasOne<Citation>().WithMany().HasForeignKey(m => m.CitationId).OnDelete(DeleteBehavior.Restrict);
            media.HasIndex(m => new { m.CitationId, m.Sha256 })
                .IsUnique()
                .HasFilter("\"DeletedAt\" IS NULL");
        });

        ConfigureTreeRecord<IdentityLink>(modelBuilder, link =>
        {
            link.Property(l => l.Confidence).HasMaxLength(TextLimits.Short);
            link.Property(l => l.Reasoning).HasMaxLength(TextLimits.Long);
            link.Property(l => l.Status).HasMaxLength(TextLimits.Short);
            link.HasOne<RecordPerson>().WithMany().HasForeignKey(l => l.RecordPersonId).OnDelete(DeleteBehavior.Restrict);
            link.HasOne<Person>().WithMany().HasForeignKey(l => l.PersonId).OnDelete(DeleteBehavior.Restrict);
            link.HasIndex(l => l.RecordPersonId)
                .IsUnique()
                .HasFilter("\"Status\" = 'asserted' AND \"DeletedAt\" IS NULL");
        });

        ConfigureTreeRecord<SupportLink>(modelBuilder, link =>
        {
            link.Property(l => l.TargetType).HasMaxLength(TextLimits.Short);
            link.Property(l => l.Stance).HasMaxLength(TextLimits.Short);
            link.Property(l => l.Note).HasMaxLength(TextLimits.Long);
            link.HasOne<Claim>().WithMany().HasForeignKey(l => l.ClaimId).OnDelete(DeleteBehavior.Restrict);
            link.HasIndex(l => new { l.ClaimId, l.TargetType, l.TargetId })
                .IsUnique()
                .HasFilter("\"DeletedAt\" IS NULL");
        });
    }

    private void ConfigureTreeRecord<T>(ModelBuilder modelBuilder, Action<EntityTypeBuilder<T>>? configure = null)
        where T : TreeRecord
    {
        modelBuilder.Entity<T>(entity =>
        {
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.Version).HasDefaultValue(1).IsConcurrencyToken();
            entity.HasOne<Tree>().WithMany().HasForeignKey(e => e.TreeId);
            entity.HasQueryFilter(QueryFilterNames.TreeScope, e => e.TreeId == CurrentTreeId);
            entity.HasQueryFilter(QueryFilterNames.SoftDelete, e => e.DeletedAt == null);
            configure?.Invoke(entity);
        });
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        GuardAuditEntries();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        GuardAuditEntries();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    private void GuardAuditEntries()
    {
        if (ChangeTracker.Entries<AuditEntry>().Any(e => e.State is EntityState.Modified or EntityState.Deleted))
        {
            throw new InvalidOperationException("Audit entries are append-only.");
        }
    }
}