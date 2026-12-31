using System.Net;
using System.Net.Http.Json;

using Xunit;

namespace Kapwa.Tests.Integration.Support;

public static class SharedPasswords
{
    public const string AdminUrl = "/api/admin/shared-passwords";

    // Adds an entry as an admin and gives its ID.
    public static Task<Guid> AddAsync(HttpClient admin, string name, string password, string role, CancellationToken ct) =>
        WebTestClient.CreateAsync(admin, AdminUrl, new { name, password, role }, ct);

    // Adds a shared password for the role and gives a client signed in with it.
    public static async Task<HttpClient> SignedInAsync(TestInstance instance, string role, CancellationToken ct)
    {
        const string Password = "quiet harbor stone";
        await AddAsync(instance.Admin, "Archive friends", Password, role, ct);
        HttpClient client = WebTestClient.Anonymous(instance.Factory);
        Assert.Equal(HttpStatusCode.NoContent, (await SignInAsync(client, Password, ct)).StatusCode);
        return client;
    }

    // Sends the password as the sign-in page does. A client that keeps cookies holds the session when it is right.
    public static Task<HttpResponseMessage> SignInAsync(HttpClient client, string password, CancellationToken ct) =>
        client.PostAsJsonAsync("/api/auth/shared-password", new { password }, ct);
}
