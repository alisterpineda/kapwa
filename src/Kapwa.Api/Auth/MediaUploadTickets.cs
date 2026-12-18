using System.Collections.Concurrent;
using System.Security.Cryptography;

using Kapwa.Core;

namespace Kapwa.Api.Auth;

// What one upload address stores when an image arrives at it: the citation, the image's details and who asked for the address.
public sealed record MediaUpload(
    Actor Actor, Guid CitationId, string? Name, string? FileName, string? RepositoryName, DateTimeOffset ExpiresAt);

// The upload addresses handed out and not yet used. An MCP client holds its user's token where the agent cannot read it, so the
// agent cannot sign a request of its own: create_media_upload gives it a secret address that stores one image and then stops working.
// They are kept in memory only: Kapwa runs as one process, and a restart costs an agent no more than asking for a new address.
public sealed class MediaUploadTickets(TimeProvider clock)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

    private readonly ConcurrentDictionary<string, MediaUpload> open = new(StringComparer.Ordinal);

    public (string Token, MediaUpload Upload) Issue(Actor actor, Guid citationId, string? name, string? fileName, string? repositoryName)
    {
        DateTimeOffset now = clock.GetUtcNow();
        foreach ((string spent, MediaUpload upload) in open)
        {
            if (upload.ExpiresAt <= now)
            {
                open.TryRemove(spent, out _);
            }
        }

        string token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        MediaUpload issued = new(actor, citationId, name, fileName, repositoryName, now + Lifetime);
        open[token] = issued;
        return (token, issued);
    }

    // Takes the upload out, so two requests to one address never both store an image; null when the address is unknown, used or expired.
    public MediaUpload? Take(string token) =>
        open.TryRemove(token, out MediaUpload? upload) && upload.ExpiresAt > clock.GetUtcNow() ? upload : null;

    // Puts back an upload whose request stored nothing, so a refused or broken request can be sent again to the same address.
    public void Return(string token, MediaUpload upload) => open.TryAdd(token, upload);
}
