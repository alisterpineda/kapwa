namespace Kapwa.Core.Reads;

public record WhoAmIResult(Guid UserId, string UserName, string ClientId, string Role);