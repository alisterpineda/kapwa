using System.Collections.Concurrent;
using System.Security.Cryptography;

using Kapwa.Core;

namespace Kapwa.Api.Auth;

// What an upload address stores its file as.
public abstract record MediaUploadTarget;

// An image on a citation, naming the copy at the repository given.
public sealed record CitationImageTarget(Guid CitationId, string? RepositoryName) : MediaUploadTarget;

// A file on a source, listing the holding given and none when it is null.
public sealed record SourceFileTarget(Guid SourceId, Guid? HoldingId) : MediaUploadTarget;

// What one upload address stores when a file arrives at it: what it is stored as, the file's details and who asked for the address.
public sealed record MediaUpload(Actor Actor, MediaUploadTarget Target, string? Name, string? FileName, DateTimeOffset ExpiresAt);

// The upload addresses handed out and not yet used. An MCP client holds its user's token where the agent cannot read it, so the
// agent cannot sign a request of its own: create_citation_image_upload and create_source_file_upload each give it a secret
// address that stores one file and then stops working.
// They are kept in memory only: Kapwa runs as one process, and a restart costs an agent no more than asking for a new address.
public sealed class MediaUploadTickets(TimeProvider clock)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

    private readonly ConcurrentDictionary<string, MediaUpload> open = new(StringComparer.Ordinal);

    public (string Token, MediaUpload Upload) Issue(Actor actor, MediaUploadTarget target, string? name, string? fileName)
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
        MediaUpload issued = new(actor, target, name, fileName, now + Lifetime);
        open[token] = issued;
        return (token, issued);
    }

    // Takes the upload out, so two requests to one address never both store a file; null when the address is unknown, used or expired.
    public MediaUpload? Take(string token) =>
        open.TryRemove(token, out MediaUpload? upload) && upload.ExpiresAt > clock.GetUtcNow() ? upload : null;

    // Puts back an upload whose request stored nothing, so a refused or broken request can be sent again to the same address.
    public void Return(string token, MediaUpload upload) => open.TryAdd(token, upload);
}
