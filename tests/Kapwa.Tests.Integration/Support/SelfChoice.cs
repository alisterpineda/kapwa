using System.Text.Json;

namespace Kapwa.Tests.Integration.Support;

public static class SelfChoice
{
    // Says who the signed-in user is, or with null that they are nobody, as the web app does.
    public static Task<HttpResponseMessage> ChooseAsync(HttpClient web, Guid? personId, CancellationToken ct) =>
        WebTestClient.SendJsonAsync(web, HttpMethod.Put, "/api/preferences/self", new { personId }, ct);

    // Says who the user with this ID is, or with null that they are nobody, as an admin does on the Users page.
    public static Task<HttpResponseMessage> SetPersonOfAsync(HttpClient web, Guid userId, Guid? personId, CancellationToken ct) =>
        WebTestClient.SendJsonAsync(web, HttpMethod.Put, $"/api/admin/users/{userId}/person", new { personId }, ct);

    public static async Task<Guid> UserIdAsync(HttpClient web, CancellationToken ct) =>
        (await WebTestClient.GetOkAsync(web, "/api/auth/me", ct)).GetProperty("userId").GetGuid();

    // The person the session says its user is, sending what a browser keeps of the choice.
    public static async Task<Guid?> SessionPersonIdAsync(HttpClient web, CancellationToken ct, string? sent = null)
    {
        JsonElement personId = (await WebTestClient.GetOkAsync(web, "/api/auth/me" + Sent(sent), ct)).GetProperty("personId");
        return personId.ValueKind == JsonValueKind.Null ? null : personId.GetGuid();
    }

    // What a browser sends of the choice it keeps.
    public static string Sent(string? personId) => personId is null ? "" : $"?personId={personId}";
}
