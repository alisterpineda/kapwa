namespace Kapwa.Core.Reads;

public record WhoAmIResult(Guid UserId, string UserName, Guid ClientId, string ClientName, string[] Scopes);