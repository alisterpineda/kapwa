using Kapwa.Core.Model;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core;

public class KapwaDbContext(DbContextOptions<KapwaDbContext> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();

    public DbSet<Tree> Trees => Set<Tree>();

    public DbSet<AccessToken> AccessTokens => Set<AccessToken>();

    public DbSet<AuditEntry> AuditEntries => Set<AuditEntry>();

    public DbSet<IdempotencyRecord> IdempotencyRecords => Set<IdempotencyRecord>();

    public Guid? CurrentTreeId { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<User>(user =>
        {
            user.Property(u => u.Id).ValueGeneratedNever();
            user.Property(u => u.UserName).HasMaxLength(User.UserNameMaxLength);
            user.HasIndex(u => u.UserName).IsUnique();
        });

        modelBuilder.Entity<Tree>(tree =>
        {
            tree.Property(t => t.Id).ValueGeneratedNever();
            tree.Property(t => t.Version).HasDefaultValue(1).IsConcurrencyToken();
            tree.HasOne<User>().WithMany().HasForeignKey(t => t.OwnerUserId);
            tree.HasQueryFilter(QueryFilterNames.TreeScope, t => t.Id == CurrentTreeId);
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