namespace Kapwa.Core.Reads;

// PersonId is the person in the tree the user is, as they or an admin chose, or null.
public record WhoAmIResult(Guid UserId, string UserName, string ClientId, string Role, Guid? PersonId);