namespace Kapwa.Core.Reads;

// PersonId is the person in the tree the user says they are, or null.
public record WhoAmIResult(Guid UserId, string UserName, string ClientId, string Role, Guid? PersonId);