using Kapwa.Core.Model;

namespace Kapwa.Core;

public record Actor(Guid UserId, string UserName, Guid ClientId, string ClientName, TokenScope Scope);