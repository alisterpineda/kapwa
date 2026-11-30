using Kapwa.Core.Model;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core;

public class KapwaDbContext(DbContextOptions<KapwaDbContext> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();

    public DbSet<Tree> Trees => Set<Tree>();

    public DbSet<AccessToken> AccessTokens => Set<AccessToken>();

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
            tree.Property(t => t.Version).HasDefaultValue(1);
            tree.HasOne<User>().WithMany().HasForeignKey(t => t.OwnerUserId);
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
}