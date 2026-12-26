using System.Net.Http.Json;

namespace Kapwa.Tests.Integration.Support;

public static class SharedPasswords
{
    public const string AdminUrl = "/api/admin/shared-passwords";

    // Adds an entry as an admin and gives its ID.
    public static Task<Guid> AddAsync(HttpClient admin, string name, string password, string role, CancellationToken ct) =>
        WebTestClient.CreateAsync(admin, AdminUrl, new { name, password, role }, ct);

    // Sends the password as the sign-in page does. A client that keeps cookies holds the session when it is right.
    public static Task<HttpResponseMessage> SignInAsync(HttpClient client, string password, CancellationToken ct) =>
        client.PostAsJsonAsync("/api/auth/shared-password", new { password }, ct);
}
