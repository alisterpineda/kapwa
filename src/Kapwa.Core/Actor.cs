using Kapwa.Core.Model;

namespace Kapwa.Core;

public record Actor(Guid UserId, string UserName, Guid ClientId, string ClientName, TokenScope Scope)
{
    public static readonly Guid WebClientId = Guid.Empty;

    public const string WebClientName = "web";
}