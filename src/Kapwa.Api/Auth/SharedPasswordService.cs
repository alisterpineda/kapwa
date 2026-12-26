using System.Security.Cryptography;
using System.Text;

using Kapwa.Core;
using Kapwa.Core.Model;
using Kapwa.Core.Writes;

using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Kapwa.Api.Auth;

// An entry as an admin sees it, its password readable.
public sealed record SharedPasswordItem(Guid Id, string Name, string Role, string Password);

// Keeps the shared passwords. Each is stored encrypted and not hashed, so that an admin can read it again.
public sealed class SharedPasswordService(KapwaDbContext db, IDataProtectionProvider protection, TimeProvider clock)
{
    private const int PasswordMinLength = 12;
    private const int PasswordMaxLength = 128;

    private readonly IDataProtector _protector = protection.CreateProtector("Kapwa.SharedPassword");

    public async Task<IReadOnlyList<SharedPasswordItem>> ListAsync(CancellationToken ct)
    {
        List<SharedPassword> entries = await db.SharedPasswords.AsNoTracking().OrderBy(s => s.Name).ThenBy(s => s.Id).ToListAsync(ct);
        return [.. entries.Select(s => new SharedPasswordItem(s.Id, s.Name, UserRoles.Wire(s.Role), _protector.Unprotect(s.ProtectedPassword)))];
    }

    public async Task<Guid> CreateAsync(string? name, string? password, string? role, CancellationToken ct)
    {
        (string checkedName, string checkedPassword, UserRole checkedRole) = Check(name, password, role);

        await using IDbContextTransaction transaction = await BeginChangeAsync(ct);
        await CheckNotTakenAsync(checkedPassword, null, ct);
        SharedPassword entry = new()
        {
            Name = checkedName,
            Role = checkedRole,
            ProtectedPassword = _protector.Protect(checkedPassword),
            Stamp = Guid.NewGuid(),
            CreatedAt = clock.GetUtcNow(),
        };
        db.SharedPasswords.Add(entry);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return entry.Id;
    }

    public async Task UpdateAsync(Guid id, string? name, string? password, string? role, CancellationToken ct)
    {
        (string checkedName, string checkedPassword, UserRole checkedRole) = Check(name, password, role);

        await using IDbContextTransaction transaction = await BeginChangeAsync(ct);
        SharedPassword entry = await RequireAsync(id, ct);
        await CheckNotTakenAsync(checkedPassword, id, ct);
        entry.Name = checkedName;
        entry.Role = checkedRole;
        // Only a new password ends the sessions opened with the entry, which is what a new stamp does.
        if (_protector.Unprotect(entry.ProtectedPassword) != checkedPassword)
        {
            entry.ProtectedPassword = _protector.Protect(checkedPassword);
            entry.Stamp = Guid.NewGuid();
        }

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct)
    {
        await using IDbContextTransaction transaction = await BeginChangeAsync(ct);
        db.SharedPasswords.Remove(await RequireAsync(id, ct));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    // The entry this password opens, or null. Every entry is compared whatever is found, each in fixed time, so how
    // long the answer takes says nothing about the passwords.
    public async Task<SharedPassword?> FindAsync(string password, CancellationToken ct)
    {
        byte[] typed = Hash(password.Trim());
        SharedPassword? found = null;
        foreach (SharedPassword entry in await db.SharedPasswords.AsNoTracking().ToListAsync(ct))
        {
            if (CryptographicOperations.FixedTimeEquals(typed, Hash(_protector.Unprotect(entry.ProtectedPassword))))
            {
                found = entry;
            }
        }

        return found;
    }

    private static byte[] Hash(string password) => SHA256.HashData(Encoding.UTF8.GetBytes(password));

    private static (string Name, string Password, UserRole Role) Check(string? name, string? password, string? role)
    {
        string trimmedName = name?.Trim() ?? "";
        if (trimmedName.Length == 0)
        {
            throw new WriteRejectedException("invalid_text", "Enter a name.");
        }

        if (trimmedName.Length > SharedPassword.NameMaxLength || trimmedName.Any(char.IsControl))
        {
            throw new WriteRejectedException(
                "invalid_text", $"The name holds at most {SharedPassword.NameMaxLength} characters and no control characters.");
        }

        string trimmedPassword = password?.Trim() ?? "";
        if (trimmedPassword.Length is < PasswordMinLength or > PasswordMaxLength || trimmedPassword.Any(char.IsControl))
        {
            throw new WriteRejectedException(
                "invalid_password",
                $"The password must have {PasswordMinLength} to {PasswordMaxLength} characters and no control characters.");
        }

        UserRole? parsed = UserRoles.Parse(role);
        if (parsed is not (UserRole.Guest or UserRole.Viewer))
        {
            throw new WriteRejectedException("invalid_role", "The role must be guest or viewer.");
        }

        return (trimmedName, trimmedPassword, parsed.Value);
    }

    // Changes run one at a time, so two entries never get the same password.
    private async Task<IDbContextTransaction> BeginChangeAsync(CancellationToken ct)
    {
        IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(ct);
        await RecordLocks.LockSharedPasswordsAsync(db, ct);
        return transaction;
    }

    private async Task<SharedPassword> RequireAsync(Guid id, CancellationToken ct) =>
        await db.SharedPasswords.FirstOrDefaultAsync(s => s.Id == id, ct)
            ?? throw new WriteRejectedException("record_not_found", "That shared password does not exist.");

    // The sign-in page finds the entry by the password alone, so no two entries can have the same one.
    private async Task CheckNotTakenAsync(string password, Guid? except, CancellationToken ct)
    {
        if (await FindAsync(password, ct) is { } holder && holder.Id != except)
        {
            throw new WriteRejectedException("password_taken", "Another shared password is the same. Choose a different one.");
        }
    }
}
