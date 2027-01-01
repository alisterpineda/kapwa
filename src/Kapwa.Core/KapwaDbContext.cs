using Kapwa.Core.Model;

using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kapwa.Core;

public class KapwaDbContext(DbContextOptions<KapwaDbContext> options) : IdentityUserContext<User, Guid>(options), IDataProtectionKeyContext
{
    // Whether this context's reads leave out private sources, citations and memos, which only viewers, editors
    // and admins read; ReadAudience sets it. A private source does not by itself hide the rows under it, so a read that reaches a
    // citation, a file or an image checks that its source is there too.
    public bool HidesPrivate { get; set; }

    // Whether this context's reads leave out every memo, for an audience that reads none; ReadAudience sets it.
    public bool HidesMemos { get; set; }

    public DbSet<AuditEntry> AuditEntries => Set<AuditEntry>();


    public DbSet<Source> Sources => Set<Source>();

    public DbSet<Citation> Citations => Set<Citation>();

    public DbSet<CitationHolding> CitationHoldings => Set<CitationHolding>();

    public DbSet<CitationTranslation> CitationTranslations => Set<CitationTranslation>();

    public DbSet<CitationName> CitationNames => Set<CitationName>();

    public DbSet<CitationLink> CitationLinks => Set<CitationLink>();

    public DbSet<Person> Persons => Set<Person>();

    public DbSet<PersonName> PersonNames => Set<PersonName>();

    public DbSet<Fact> Facts => Set<Fact>();

    public DbSet<FactParticipant> FactParticipants => Set<FactParticipant>();

    public DbSet<Relationship> Relationships => Set<Relationship>();

    public DbSet<Association> Associations => Set<Association>();

    public DbSet<PossibleMatch> PossibleMatches => Set<PossibleMatch>();

    public DbSet<Repository> Repositories => Set<Repository>();

    public DbSet<Holding> Holdings => Set<Holding>();

    public DbSet<Memo> Memos => Set<Memo>();

    public DbSet<MemoLink> MemoLinks => Set<MemoLink>();

    public DbSet<DismissedIssue> DismissedIssues => Set<DismissedIssue>();

    public DbSet<PersonLife> PersonLives => Set<PersonLife>();

    public DbSet<StoredIssue> StoredIssues => Set<StoredIssue>();

    public DbSet<Place> Places => Set<Place>();
    public DbSet<PlaceName> PlaceNames => Set<PlaceName>();

    public DbSet<NamePart> NameParts => Set<NamePart>();

    public DbSet<ExternalId> ExternalIds => Set<ExternalId>();

    public DbSet<MediaItem> Media => Set<MediaItem>();

    public DbSet<CitationImage> CitationImages => Set<CitationImage>();

    public DbSet<SourceFileHolding> SourceFileHoldings => Set<SourceFileHolding>();

    public DbSet<InstanceSetting> InstanceSettingRows => Set<InstanceSetting>();

    public DbSet<UserPreference> UserPreferenceRows => Set<UserPreference>();

    public DbSet<SharedPassword> SharedPasswords => Set<SharedPassword>();

    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<User>(user =>
        {
            user.ToTable("Users");
            user.Property(u => u.Id).ValueGeneratedNever();
            user.Property(u => u.UserName).HasMaxLength(User.UserNameMaxLength);
            user.HasIndex(u => u.UserName).IsUnique();
            user.Property(u => u.FullName).HasMaxLength(User.UserNameMaxLength);
            user.Property(u => u.Role).HasConversion<string>().HasMaxLength(16).HasDefaultValue(UserRole.None);
        });

        modelBuilder.Entity<AuditEntry>(audit =>
        {
            audit.Property(a => a.Id).ValueGeneratedNever();
            audit.Property(a => a.ClientId).HasMaxLength(Actor.ClientIdMaxLength);
            audit.Property(a => a.OperationType).HasConversion<string>();
            audit.HasIndex(a => a.BatchId);
            audit.HasIndex(a => new { a.RecordType, a.RecordId });
        });

        ConfigureTreeRecord<Source>(modelBuilder, source =>
        {
            source.Property(s => s.Title).HasMaxLength(TextLimits.Short);
            source.Property(s => s.IsPrivate).HasDefaultValue(false);
            source.HasQueryFilter(QueryFilterNames.Private, s => !HidesPrivate || !s.IsPrivate);
            ConfigureDated(source);
        });

        ConfigureTreeRecord<Citation>(modelBuilder, citation =>
        {
            citation.Property(c => c.Locator).HasMaxLength(TextLimits.Short);
            citation.Property(c => c.IsPrivate).HasDefaultValue(false);
            citation.HasQueryFilter(QueryFilterNames.Private, c => !HidesPrivate || !c.IsPrivate);
            ConfigureDated(citation);
            citation.HasOne<Source>().WithMany().HasForeignKey(c => c.SourceId).OnDelete(DeleteBehavior.Restrict);
        });

        ConfigureTreeRecord<CitationHolding>(modelBuilder, copy =>
        {
            copy.Property(c => c.Locator).HasMaxLength(TextLimits.Short);
            copy.Property(c => c.Url).HasMaxLength(TextLimits.Short);
            copy.HasOne<Citation>().WithMany().HasForeignKey(c => c.CitationId).OnDelete(DeleteBehavior.Restrict);
            copy.HasOne<Holding>().WithMany().HasForeignKey(c => c.HoldingId).OnDelete(DeleteBehavior.Restrict);
            copy.HasIndex(c => new { c.CitationId, c.HoldingId })
                .IsUnique()
                .HasFilter("\"DeletedAt\" IS NULL");
            copy.HasIndex(c => c.HoldingId);
        });

        ConfigureTreeRecord<CitationTranslation>(modelBuilder, translation =>
        {
            translation.Property(t => t.Language).HasMaxLength(35);
            translation.HasOne<Citation>().WithMany().HasForeignKey(t => t.CitationId).OnDelete(DeleteBehavior.Restrict);
            translation.HasIndex(t => new { t.CitationId, t.Language })
                .IsUnique()
                .HasFilter("\"DeletedAt\" IS NULL");
        });

        ConfigureTreeRecord<CitationName>(modelBuilder, citationName =>
        {
            citationName.Property(n => n.NameAsWritten).HasMaxLength(TextLimits.Short);
            citationName.Property(n => n.Role).HasMaxLength(TextLimits.Short);
            citationName.HasOne<Citation>().WithMany().HasForeignKey(n => n.CitationId).OnDelete(DeleteBehavior.Restrict);
            citationName.HasOne<Person>().WithMany().HasForeignKey(n => n.PersonId).OnDelete(DeleteBehavior.Restrict);
            citationName.HasIndex(n => n.PersonId);
        });

        ConfigureTreeRecord<CitationLink>(modelBuilder, link =>
        {
            link.HasOne<Citation>().WithMany().HasForeignKey(l => l.CitationId).OnDelete(DeleteBehavior.Restrict);
            link.HasOne<Fact>().WithMany().HasForeignKey(l => l.FactId).OnDelete(DeleteBehavior.Restrict);
            link.HasOne<Relationship>().WithMany().HasForeignKey(l => l.RelationshipId).OnDelete(DeleteBehavior.Restrict);
            link.HasOne<Association>().WithMany().HasForeignKey(l => l.AssociationId).OnDelete(DeleteBehavior.Restrict);
            link.HasIndex(l => l.CitationId);
            link.HasIndex(l => l.FactId);
            link.HasIndex(l => l.RelationshipId);
            link.HasIndex(l => l.AssociationId);
            // A citation cites a fact, a relationship or an association once.
            link.HasIndex(l => new { l.CitationId, l.FactId }).IsUnique().HasFilter("\"DeletedAt\" IS NULL AND \"FactId\" IS NOT NULL");
            link.HasIndex(l => new { l.CitationId, l.RelationshipId }).IsUnique().HasFilter("\"DeletedAt\" IS NULL AND \"RelationshipId\" IS NOT NULL");
            link.HasIndex(l => new { l.CitationId, l.AssociationId }).IsUnique().HasFilter("\"DeletedAt\" IS NULL AND \"AssociationId\" IS NOT NULL");
            link.ToTable(t => t.HasCheckConstraint(
                "CK_CitationLinks_OneTarget",
                "(CASE WHEN \"FactId\" IS NULL THEN 0 ELSE 1 END) + (CASE WHEN \"RelationshipId\" IS NULL THEN 0 ELSE 1 END) + (CASE WHEN \"AssociationId\" IS NULL THEN 0 ELSE 1 END) = 1"));
        });

        ConfigureTreeRecord<Person>(modelBuilder, person =>
        {
            person.Property(p => p.Sex).HasMaxLength(TextLimits.Short);
            person.Property(p => p.PhotoKey).HasMaxLength(64);
            person.HasOne<MediaItem>().WithMany().HasForeignKey(p => p.PhotoFromMediaId).OnDelete(DeleteBehavior.Restrict);
            person.HasOne<CitationImage>().WithMany().HasForeignKey(p => p.PhotoFromCitationImageId).OnDelete(DeleteBehavior.Restrict);
            person.HasOne<Person>().WithMany().HasForeignKey(p => p.MergedIntoPersonId).OnDelete(DeleteBehavior.Restrict);
            person.HasIndex(p => p.PhotoFromMediaId);
            person.HasIndex(p => p.PhotoFromCitationImageId);
            person.ToTable(t =>
            {
                t.HasCheckConstraint("CK_Persons_PhotoFromOne", "\"PhotoFromMediaId\" IS NULL OR \"PhotoFromCitationImageId\" IS NULL");
                t.HasCheckConstraint(
                    "CK_Persons_PhotoWhole",
                    "(\"PhotoKey\" IS NULL AND \"PhotoFrameLeft\" IS NULL AND \"PhotoFrameTop\" IS NULL AND \"PhotoFrameWidth\" IS NULL AND \"PhotoFrameHeight\" IS NULL)"
                    + " OR (\"PhotoKey\" IS NOT NULL AND \"PhotoFrameLeft\" IS NOT NULL AND \"PhotoFrameTop\" IS NOT NULL AND \"PhotoFrameWidth\" IS NOT NULL AND \"PhotoFrameHeight\" IS NOT NULL)");
            });
        });

        ConfigureTreeRecord<PersonName>(modelBuilder, name =>
        {
            name.Property(n => n.NameAsWritten).HasMaxLength(TextLimits.Short);
            name.Property(n => n.Type).HasMaxLength(TextLimits.Short);
            name.HasOne<Person>().WithMany().HasForeignKey(n => n.PersonId).OnDelete(DeleteBehavior.Restrict);
        });

        ConfigureTreeRecord<Fact>(modelBuilder, fact =>
        {
            fact.Property(f => f.Type).HasMaxLength(TextLimits.Short);
            fact.Property(f => f.Value).HasMaxLength(TextLimits.Long);
            fact.Property(f => f.Fields)
                .HasColumnType("jsonb")
                .HasConversion(f => FactTypeFields.ToJson(f!), t => FactTypeFields.FromJson(t));
            ConfigureDated(fact);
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
            relationship.Property(r => r.RelationshipType).HasMaxLength(TextLimits.Short);
            relationship.Property(r => r.Status).HasMaxLength(TextLimits.Short);
            relationship.HasOne<Person>().WithMany().HasForeignKey(r => r.FromPersonId).OnDelete(DeleteBehavior.Restrict);
            relationship.HasOne<Person>().WithMany().HasForeignKey(r => r.ToPersonId).OnDelete(DeleteBehavior.Restrict);
        });

        ConfigureTreeRecord<Association>(modelBuilder, association =>
        {
            association.Property(a => a.Role).HasMaxLength(TextLimits.Short);
            association.HasOne<Person>().WithMany().HasForeignKey(a => a.FromPersonId).OnDelete(DeleteBehavior.Restrict);
            association.HasOne<Person>().WithMany().HasForeignKey(a => a.ToPersonId).OnDelete(DeleteBehavior.Restrict);
            association.HasIndex(a => a.FromPersonId);
            association.HasIndex(a => a.ToPersonId);
        });

        ConfigureTreeRecord<PossibleMatch>(modelBuilder, match =>
        {
            match.Property(m => m.Status).HasMaxLength(TextLimits.Short);
            match.HasOne<Person>().WithMany().HasForeignKey(m => m.FirstPersonId).OnDelete(DeleteBehavior.Restrict);
            match.HasOne<Person>().WithMany().HasForeignKey(m => m.SecondPersonId).OnDelete(DeleteBehavior.Restrict);
            // Two people have one match between them.
            match.HasIndex(m => new { m.FirstPersonId, m.SecondPersonId }).IsUnique().HasFilter("\"DeletedAt\" IS NULL");
            match.HasIndex(m => m.SecondPersonId);
        });

        ConfigureTreeRecord<Repository>(modelBuilder, repository =>
        {
            repository.Property(r => r.Name).HasMaxLength(TextLimits.Short);
            repository.Property(r => r.Url).HasMaxLength(TextLimits.Short);
            repository.HasIndex(r => r.Name)
                .IsUnique()
                .HasFilter("\"DeletedAt\" IS NULL");
        });

        ConfigureTreeRecord<Memo>(modelBuilder, memo =>
        {
            memo.Property(m => m.Title).HasMaxLength(TextLimits.Short);
            memo.Property(m => m.State).HasMaxLength(16);
            memo.Property(m => m.IsPrivate).HasDefaultValue(false);
            memo.HasQueryFilter(QueryFilterNames.Private, m => !HidesPrivate || !m.IsPrivate);
            memo.HasQueryFilter(QueryFilterNames.Memos, m => !HidesMemos);
            ConfigureDated(memo);
        });

        ConfigureTreeRecord<MemoLink>(modelBuilder, link =>
        {
            link.HasOne<Memo>().WithMany().HasForeignKey(l => l.MemoId).OnDelete(DeleteBehavior.Restrict);
            link.HasOne<Person>().WithMany().HasForeignKey(l => l.PersonId).OnDelete(DeleteBehavior.Restrict);
            link.HasOne<Fact>().WithMany().HasForeignKey(l => l.FactId).OnDelete(DeleteBehavior.Restrict);
            link.HasOne<Relationship>().WithMany().HasForeignKey(l => l.RelationshipId).OnDelete(DeleteBehavior.Restrict);
            link.HasOne<Citation>().WithMany().HasForeignKey(l => l.CitationId).OnDelete(DeleteBehavior.Restrict);
            link.HasOne<Source>().WithMany().HasForeignKey(l => l.SourceId).OnDelete(DeleteBehavior.Restrict);
            link.HasOne<Repository>().WithMany().HasForeignKey(l => l.RepositoryId).OnDelete(DeleteBehavior.Restrict);
            link.HasOne<Memo>().WithMany().HasForeignKey(l => l.LinkedMemoId).OnDelete(DeleteBehavior.Restrict);
            link.HasIndex(l => l.MemoId);
            link.HasIndex(l => l.PersonId);
            link.HasIndex(l => l.FactId);
            link.HasIndex(l => l.RelationshipId);
            link.HasIndex(l => l.CitationId);
            link.HasIndex(l => l.SourceId);
            link.HasIndex(l => l.RepositoryId);
            link.HasIndex(l => l.LinkedMemoId);
            // A memo links a record once.
            link.HasIndex(l => new { l.MemoId, l.PersonId }).IsUnique().HasFilter("\"DeletedAt\" IS NULL AND \"PersonId\" IS NOT NULL");
            link.HasIndex(l => new { l.MemoId, l.FactId }).IsUnique().HasFilter("\"DeletedAt\" IS NULL AND \"FactId\" IS NOT NULL");
            link.HasIndex(l => new { l.MemoId, l.RelationshipId }).IsUnique().HasFilter("\"DeletedAt\" IS NULL AND \"RelationshipId\" IS NOT NULL");
            link.HasIndex(l => new { l.MemoId, l.CitationId }).IsUnique().HasFilter("\"DeletedAt\" IS NULL AND \"CitationId\" IS NOT NULL");
            link.HasIndex(l => new { l.MemoId, l.SourceId }).IsUnique().HasFilter("\"DeletedAt\" IS NULL AND \"SourceId\" IS NOT NULL");
            link.HasIndex(l => new { l.MemoId, l.RepositoryId }).IsUnique().HasFilter("\"DeletedAt\" IS NULL AND \"RepositoryId\" IS NOT NULL");
            link.HasIndex(l => new { l.MemoId, l.LinkedMemoId }).IsUnique().HasFilter("\"DeletedAt\" IS NULL AND \"LinkedMemoId\" IS NOT NULL");
            // Over deleted links too, so a removed citation's number is never given again.
            link.HasIndex(l => new { l.MemoId, l.Number }).IsUnique().HasFilter("\"Number\" IS NOT NULL");
            link.ToTable(t =>
            {
                t.HasCheckConstraint(
                    "CK_MemoLinks_OneTarget",
                    "(CASE WHEN \"PersonId\" IS NULL THEN 0 ELSE 1 END) + (CASE WHEN \"FactId\" IS NULL THEN 0 ELSE 1 END) + (CASE WHEN \"RelationshipId\" IS NULL THEN 0 ELSE 1 END) + (CASE WHEN \"CitationId\" IS NULL THEN 0 ELSE 1 END) + (CASE WHEN \"SourceId\" IS NULL THEN 0 ELSE 1 END) + (CASE WHEN \"RepositoryId\" IS NULL THEN 0 ELSE 1 END) + (CASE WHEN \"LinkedMemoId\" IS NULL THEN 0 ELSE 1 END) = 1");
                t.HasCheckConstraint("CK_MemoLinks_NumberedCitation", "(\"Number\" IS NULL) = (\"CitationId\" IS NULL)");
                t.HasCheckConstraint("CK_MemoLinks_NotItself", "\"LinkedMemoId\" <> \"MemoId\"");
            });
        });

        ConfigureTreeRecord<DismissedIssue>(modelBuilder, dismissed =>
        {
            dismissed.Property(d => d.Kind).HasMaxLength(TextLimits.Short);
            dismissed.Property(d => d.Key).HasMaxLength(TextLimits.Short);
            dismissed.Property(d => d.Fingerprint).HasMaxLength(64);
            dismissed.HasIndex(d => d.Key)
                .IsUnique()
                .HasFilter("\"DeletedAt\" IS NULL");
        });

        // Derived from the tree by each write that changes it, so it is no tree record.
        modelBuilder.Entity<PersonLife>(life =>
        {
            life.HasKey(l => l.PersonId);
            life.Property(l => l.PersonId).ValueGeneratedNever();
            life.Property(l => l.DeathReason).HasMaxLength(TextLimits.Short);
            life.Property(l => l.BornByReason).HasMaxLength(TextLimits.Short);
            life.HasOne<Person>().WithOne().HasForeignKey<PersonLife>(l => l.PersonId).OnDelete(DeleteBehavior.Cascade);
        });

        // What a check derives from the tree, so it is no tree record and points at none.
        modelBuilder.Entity<StoredIssue>(issue =>
        {
            issue.ToTable("Issues");
            issue.Property(i => i.Id).ValueGeneratedNever();
            issue.Property(i => i.Key).HasMaxLength(TextLimits.Short);
            issue.Property(i => i.Kind).HasMaxLength(TextLimits.Short);
            issue.Property(i => i.Fingerprint).HasMaxLength(64);
            issue.Property(i => i.RecordType).HasMaxLength(TextLimits.Short);
            issue.Property(i => i.Detail).HasMaxLength(TextLimits.Short);
            issue.Property(i => i.FactType).HasMaxLength(TextLimits.Short);
            issue.Property(i => i.Date).HasMaxLength(TextLimits.Short);
            issue.Property(i => i.OtherDate).HasMaxLength(TextLimits.Short);
            issue.HasIndex(i => i.Key).IsUnique();
            issue.HasMany(i => i.Records).WithOne().HasForeignKey(r => r.IssueId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<StoredIssueRecord>(record =>
        {
            record.ToTable("IssueRecords");
            record.Property(r => r.Id).ValueGeneratedNever();
            record.Property(r => r.Type).HasMaxLength(TextLimits.Short);
            record.HasIndex(r => r.RecordId);
        });

        ConfigureTreeRecord<InstanceSetting>(modelBuilder, setting =>
        {
            setting.ToTable("InstanceSettings");
            setting.Property(s => s.Key).HasMaxLength(64);
            setting.Property(s => s.Value).HasColumnType("jsonb");
            setting.HasIndex(s => s.Key).IsUnique();
        });

        modelBuilder.Entity<UserPreference>(preference =>
        {
            preference.ToTable("UserPreferences");
            preference.HasKey(p => new { p.UserId, p.Key });
            preference.Property(p => p.Key).HasMaxLength(64);
            preference.Property(p => p.Value).HasColumnType("jsonb");
            preference.HasOne<User>().WithMany().HasForeignKey(p => p.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<SharedPassword>(password =>
        {
            password.ToTable("SharedPasswords");
            password.Property(p => p.Id).ValueGeneratedNever();
            password.Property(p => p.Name).HasMaxLength(SharedPassword.NameMaxLength);
            password.Property(p => p.Role).HasConversion<string>().HasMaxLength(16);
        });

        ConfigureTreeRecord<Holding>(modelBuilder, holding =>
        {
            holding.HasOne<Source>().WithMany().HasForeignKey(h => h.SourceId).OnDelete(DeleteBehavior.Restrict);
            holding.HasOne<Repository>().WithMany().HasForeignKey(h => h.RepositoryId).OnDelete(DeleteBehavior.Restrict);
            holding.HasIndex(h => new { h.SourceId, h.RepositoryId })
                .IsUnique()
                .HasFilter("\"DeletedAt\" IS NULL");
            holding.Property(h => h.Url).HasMaxLength(TextLimits.Short);
            holding.HasIndex(h => h.RepositoryId);
        });

        ConfigureTreeRecord<Place>(modelBuilder, place =>
        {
            place.Property(p => p.Name).HasMaxLength(TextLimits.Short);
            place.HasOne<Place>().WithMany().HasForeignKey(p => p.ParentPlaceId).OnDelete(DeleteBehavior.Restrict);
            place.HasOne<Place>().WithMany().HasForeignKey(p => p.MergedIntoPlaceId).OnDelete(DeleteBehavior.Restrict);
            place.Property(p => p.Latitude).HasPrecision(9, 6);
            place.Property(p => p.Longitude).HasPrecision(9, 6);
            place.ToTable(t =>
            {
                t.HasCheckConstraint("CK_Places_CoordinatesWhole", "(\"Latitude\" IS NULL) = (\"Longitude\" IS NULL)");
                t.HasCheckConstraint("CK_Places_LatitudeRange", "\"Latitude\" IS NULL OR (\"Latitude\" >= -90 AND \"Latitude\" <= 90)");
                t.HasCheckConstraint("CK_Places_LongitudeRange", "\"Longitude\" IS NULL OR (\"Longitude\" >= -180 AND \"Longitude\" <= 180)");
            });
        });

        ConfigureTreeRecord<PlaceName>(modelBuilder, name =>
        {
            name.Property(n => n.Name).HasMaxLength(TextLimits.Short);
            name.HasOne<Place>().WithMany().HasForeignKey(n => n.PlaceId).OnDelete(DeleteBehavior.Restrict);
            name.HasIndex(n => new { n.PlaceId, n.SearchText })
                .IsUnique()
                .HasFilter("\"DeletedAt\" IS NULL");
            name.HasIndex(n => n.SearchText);
        });

        ConfigureTreeRecord<NamePart>(modelBuilder, part =>
        {
            part.Property(p => p.Type).HasMaxLength(TextLimits.Short);
            part.Property(p => p.Value).HasMaxLength(TextLimits.Short);
            part.Property(p => p.SearchText).HasMaxLength(TextLimits.Short);
            part.HasIndex(p => p.SearchText);
            part.HasOne<PersonName>().WithMany().HasForeignKey(p => p.PersonNameId).OnDelete(DeleteBehavior.Restrict);
        });

        ConfigureTreeRecord<ExternalId>(modelBuilder, externalId =>
        {
            externalId.Property(e => e.System).HasMaxLength(TextLimits.Short);
            externalId.Property(e => e.Value).HasMaxLength(TextLimits.Short);
            externalId.HasIndex(e => new { e.System, e.Value })
                .HasFilter("\"DeletedAt\" IS NULL");
            externalId.HasIndex(e => new { e.PersonId, e.System, e.Value })
                .IsUnique()
                .HasFilter("\"DeletedAt\" IS NULL");
            externalId.HasOne<Person>().WithMany().HasForeignKey(e => e.PersonId).OnDelete(DeleteBehavior.Restrict);
        });

        ConfigureTreeRecord<MediaItem>(modelBuilder, media =>
        {
            media.Property(m => m.ContentType).HasMaxLength(TextLimits.Short);
            media.Property(m => m.Sha256).HasMaxLength(64);
            media.Property(m => m.Name).HasMaxLength(TextLimits.Short);
            media.Property(m => m.OriginalFileName).HasMaxLength(TextLimits.Short);
            media.Property(m => m.Notes).HasMaxLength(TextLimits.Notes);
            media.HasOne<Source>().WithMany().HasForeignKey(m => m.SourceId).OnDelete(DeleteBehavior.Restrict);
            media.HasIndex(m => m.SourceId);
            media.HasIndex(m => new { m.SourceId, m.Sha256 })
                .IsUnique()
                .HasDatabaseName("IX_Media_SourceId_Sha256")
                .HasFilter("\"DeletedAt\" IS NULL AND \"SourceId\" IS NOT NULL");
        });

        ConfigureTreeRecord<CitationImage>(modelBuilder, image =>
        {
            image.Property(i => i.ContentType).HasMaxLength(TextLimits.Short);
            image.Property(i => i.Sha256).HasMaxLength(64);
            image.Property(i => i.Name).HasMaxLength(TextLimits.Short);
            image.Property(i => i.OriginalFileName).HasMaxLength(TextLimits.Short);
            image.HasOne<Citation>().WithMany().HasForeignKey(i => i.CitationId).OnDelete(DeleteBehavior.Restrict);
            image.HasIndex(i => i.CitationId);
            image.HasOne<CitationHolding>().WithMany().HasForeignKey(i => i.CitationHoldingId).OnDelete(DeleteBehavior.Restrict);
            image.HasIndex(i => i.CitationHoldingId);
            image.HasIndex(i => new { i.CitationId, i.Sha256 })
                .IsUnique()
                .HasFilter("\"DeletedAt\" IS NULL");
        });

        ConfigureTreeRecord<SourceFileHolding>(modelBuilder, link =>
        {
            link.HasOne<MediaItem>().WithMany().HasForeignKey(l => l.MediaId).OnDelete(DeleteBehavior.Restrict);
            link.HasOne<Holding>().WithMany().HasForeignKey(l => l.HoldingId).OnDelete(DeleteBehavior.Restrict);
            link.HasIndex(l => new { l.MediaId, l.HoldingId })
                .IsUnique()
                .HasFilter("\"DeletedAt\" IS NULL");
            link.HasIndex(l => l.HoldingId);
        });
    }

    // The columns of a date, the same on every row that carries one.
    private static void ConfigureDated<T>(EntityTypeBuilder<T> entity)
        where T : class, IDated
    {
        entity.Property(e => e.Date).HasMaxLength(TextLimits.Short);
        entity.Property(e => e.DateQualifier).HasMaxLength(TextLimits.Short);
        entity.Property(e => e.Calendar).HasMaxLength(TextLimits.Short).HasDefaultValue(Vocabulary.Gregorian);
    }

    private void ConfigureTreeRecord<T>(ModelBuilder modelBuilder, Action<EntityTypeBuilder<T>>? configure = null)
        where T : TreeRecord
    {
        modelBuilder.Entity<T>(entity =>
        {
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.Version).HasDefaultValue(1).IsConcurrencyToken();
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