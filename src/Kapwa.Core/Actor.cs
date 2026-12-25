namespace Kapwa.Core;

public record Actor(Guid UserId, string UserName, string ClientId)
{
    public const string WebClientId = "web";

    public const string MigrationClientId = "migration";

    public const string IssueCheckClientId = "issue_check";

    public static readonly Actor Public = new(Guid.Empty, "public", WebClientId) { Audience = Audience.Public };

    // The background check for issues, which is no user.
    public static readonly Actor IssueCheck = new(Guid.Empty, "issue check", IssueCheckClientId);

    // Only reads look at this; a write is the same whoever the audience is.
    public Audience Audience { get; init; } = Audience.Full;

    public const int ClientIdMaxLength = 256;

    public static bool IsReservedClientId(string clientId) =>
        string.Equals(clientId, WebClientId, StringComparison.OrdinalIgnoreCase)
        || string.Equals(clientId, MigrationClientId, StringComparison.OrdinalIgnoreCase)
        || string.Equals(clientId, IssueCheckClientId, StringComparison.OrdinalIgnoreCase);
}