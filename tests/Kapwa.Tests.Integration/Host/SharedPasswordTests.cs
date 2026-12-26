using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

using Kapwa.Api.Live;
using Kapwa.Core;
using Kapwa.Core.Model;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Kapwa.Tests.Integration.Host;

public class SharedPasswordTests(PostgresFixture postgres)
{
    private const string Url = SharedPasswords.AdminUrl;
    private const string SignInUrl = "/api/auth/shared-password";
    private const string CousinsPassword = "mango river lantern";
    private const string ArchivePassword = "quiet harbor stone";

    [Fact]
    public async Task Only_an_admin_keeps_the_list_and_a_password_that_is_short_or_taken_is_refused()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using TestInstance instance = await TestInstance.CreateAsync(postgres);
        using HttpClient anonymous = WebTestClient.Anonymous(instance.Factory);
        object intruder = new { name = "Intruder", password = "intruder password", role = "viewer" };
        int audited = await AuditEntriesAsync(instance, ct);

        Assert.Equal(HttpStatusCode.Forbidden, (await instance.Editor.GetAsync(Url, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await WebTestClient.SendJsonAsync(instance.Editor, HttpMethod.Post, Url, intruder, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(Url, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsJsonAsync(Url, intruder, ct)).StatusCode);

        Guid cousins = await WebTestClient.CreateAsync(instance.Admin, Url, new { name = "Cousins", password = CousinsPassword, role = "guest" }, ct);
        await WebTestClient.CreateAsync(instance.Admin, Url, new { name = "Archive friends", password = ArchivePassword, role = "viewer" }, ct);

        string entry = $"{Url}/{cousins}";
        Assert.Equal(HttpStatusCode.Forbidden, (await WebTestClient.SendJsonAsync(instance.Editor, HttpMethod.Put, entry, intruder, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await WebTestClient.SendJsonAsync(instance.Editor, HttpMethod.Delete, entry, null, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PutAsJsonAsync(entry, intruder, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.DeleteAsync(entry, ct)).StatusCode);

        HttpResponseMessage listed = await instance.Admin.GetAsync(Url, ct);
        Assert.Equal(HttpStatusCode.OK, listed.StatusCode);
        Assert.True(listed.Headers.CacheControl?.NoStore);
        Assert.Equal(
            [("Archive friends", "viewer", ArchivePassword), ("Cousins", "guest", CousinsPassword)],
            Rows(await listed.Content.ReadFromJsonAsync<JsonElement>(ct)));

        await AssertRefusedAsync(
            new { name = "Short", password = "elevenchars", role = "guest" },
            "invalid_password", "The password must have 12 to 128 characters and no control characters.");
        await AssertRefusedAsync(
            new { name = "   ", password = "a long enough password", role = "guest" }, "invalid_text", "Enter a name.");
        await AssertRefusedAsync(
            new { name = "Editors", password = "a long enough password", role = "editor" },
            "invalid_role", "The role must be guest or viewer.");
        await AssertRefusedAsync(
            new { name = "Twins", password = CousinsPassword + " ", role = "guest" },
            "password_taken", "Another shared password is the same. Choose a different one.");

        HttpResponseMessage renamed = await WebTestClient.SendJsonAsync(
            instance.Admin, HttpMethod.Put, entry, new { name = "All cousins", password = CousinsPassword, role = "guest" }, ct);
        Assert.Equal(HttpStatusCode.NoContent, renamed.StatusCode);

        await using (AsyncServiceScope scope = instance.Factory.Services.CreateAsyncScope())
        {
            string[] stored = await scope.ServiceProvider.GetRequiredService<KapwaDbContext>()
                .SharedPasswords.Select(s => s.ProtectedPassword).ToArrayAsync(ct);
            Assert.Equal(2, stored.Length);
            Assert.All(stored, value =>
            {
                Assert.DoesNotContain(CousinsPassword, value);
                Assert.DoesNotContain(ArchivePassword, value);
            });
        }

        Assert.Equal(audited, await AuditEntriesAsync(instance, ct));

        Assert.Equal(HttpStatusCode.NoContent, (await WebTestClient.SendJsonAsync(instance.Admin, HttpMethod.Delete, entry, null, ct)).StatusCode);
        Assert.Equal(
            [("Archive friends", "viewer", ArchivePassword)],
            Rows(await WebTestClient.GetOkAsync(instance.Admin, Url, ct)));
        Assert.Equal(HttpStatusCode.NotFound, (await WebTestClient.SendJsonAsync(instance.Admin, HttpMethod.Delete, entry, null, ct)).StatusCode);

        async Task AssertRefusedAsync(object body, string code, string message)
        {
            HttpResponseMessage response = await WebTestClient.SendJsonAsync(instance.Admin, HttpMethod.Post, Url, body, ct);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            JsonElement refusal = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
            Assert.Equal(code, refusal.GetProperty("code").GetString());
            Assert.Equal(message, refusal.GetProperty("message").GetString());
        }
    }

    [Fact]
    public async Task A_shared_password_opens_the_tree_with_its_role_and_no_user()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using TestInstance instance = await TestInstance.CreateAsync(postgres);
        Guid ana = await instance.PersonAsync("Ana Cruz", "female", ct);
        using HttpClient guest = WebTestClient.Anonymous(instance.Factory);
        using HttpClient viewer = WebTestClient.Anonymous(instance.Factory);

        Assert.False(await HasSharedPasswordsAsync(guest, ct));
        await SharedPasswords.AddAsync(instance.Admin, "Cousins", CousinsPassword, "guest", ct);
        await SharedPasswords.AddAsync(instance.Admin, "Archive friends", ArchivePassword, "viewer", ct);
        Assert.True(await HasSharedPasswordsAsync(guest, ct));

        foreach (object wrong in new object[] { new { password = "not the password" }, new { } })
        {
            HttpResponseMessage refused = await guest.PostAsJsonAsync(SignInUrl, wrong, ct);
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            JsonElement refusal = await refused.Content.ReadFromJsonAsync<JsonElement>(ct);
            Assert.Equal("wrong_password", refusal.GetProperty("code").GetString());
            Assert.Equal("That password is not right.", refusal.GetProperty("message").GetString());
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await guest.GetAsync("/api/auth/me", ct)).StatusCode);

        HttpResponseMessage signedIn = await SharedPasswords.SignInAsync(guest, $" {CousinsPassword} ", ct);
        Assert.Equal(HttpStatusCode.NoContent, signedIn.StatusCode);
        string cookie = $".Kapwa.Session={WebTestClient.SetCookieValue(signedIn, ".Kapwa.Session")}";
        Assert.Equal(HttpStatusCode.NoContent, (await SharedPasswords.SignInAsync(viewer, ArchivePassword, ct)).StatusCode);

        JsonElement me = await WebTestClient.GetOkAsync(guest, "/api/auth/me", ct);
        Assert.Equal(JsonValueKind.Null, me.GetProperty("userId").ValueKind);
        Assert.Equal(JsonValueKind.Null, me.GetProperty("userName").ValueKind);
        Assert.Equal(JsonValueKind.Null, me.GetProperty("personId").ValueKind);
        Assert.Equal("guest", me.GetProperty("role").GetString());
        Assert.True(me.GetProperty("sharedPassword").GetBoolean());
        Assert.False((await WebTestClient.GetOkAsync(instance.Guest, "/api/auth/me", ct)).GetProperty("sharedPassword").GetBoolean());

        Assert.Empty(await FoundAsync(guest, ct));
        Assert.Equal([ana], await FoundAsync(viewer, ct));
        Assert.Equal(HttpStatusCode.Forbidden, (await guest.GetAsync("/api/issues", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await viewer.GetAsync("/api/issues", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await viewer.GetAsync("/api/preferences", ct)).StatusCode);
        Assert.Equal(
            HttpStatusCode.OK,
            (await viewer.PostAsync($"{LiveHub.Path}/negotiate?negotiateVersion=1", null, ct)).StatusCode);

        foreach (HttpClient client in new[] { guest, viewer })
        {
            HttpResponseMessage write = await WebTestClient.SendJsonAsync(
                client, HttpMethod.Post, "/api/persons", new { nameAsWritten = "Eve" }, ct);
            Assert.Equal(HttpStatusCode.Forbidden, write.StatusCode);
        }

        // MCP takes an identity provider's token, so a session cookie opens nothing there.
        using HttpClient bare = instance.Factory.CreateClient(new() { HandleCookies = false });
        using HttpRequestMessage mcp = new(HttpMethod.Post, "/mcp") { Content = JsonContent.Create(new { }) };
        mcp.Headers.Add("Cookie", cookie);
        Assert.Equal(HttpStatusCode.Unauthorized, (await bare.SendAsync(mcp, ct)).StatusCode);

        Assert.Equal(3, (await WebTestClient.GetOkAsync(instance.Admin, "/api/admin/users", ct)).GetProperty("total").GetInt32());

        HttpResponseMessage logout = await WebTestClient.SendJsonAsync(guest, HttpMethod.Post, "/api/auth/logout", null, ct);
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await guest.GetAsync("/api/auth/me", ct)).StatusCode);
    }

    [Fact]
    public async Task Changing_or_deleting_a_shared_password_signs_out_only_those_who_used_it()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using TestInstance instance = await TestInstance.CreateAsync(postgres);
        Guid cousins = await SharedPasswords.AddAsync(instance.Admin, "Cousins", CousinsPassword, "guest", ct);
        Guid friends = await SharedPasswords.AddAsync(instance.Admin, "Friends", ArchivePassword, "guest", ct);
        using HttpClient cousin = await SignedInWithAsync(instance.Factory, CousinsPassword, ct);
        using HttpClient otherCousin = await SignedInWithAsync(instance.Factory, CousinsPassword, ct);
        using HttpClient friend = await SignedInWithAsync(instance.Factory, ArchivePassword, ct);

        HttpResponseMessage me = await otherCousin.GetAsync("/api/auth/me", ct);
        string token = Uri.UnescapeDataString(WebTestClient.SetCookieValue(me, "XSRF-TOKEN"));
        Assert.Equal(HttpStatusCode.Forbidden, (await cousin.GetAsync("/api/issues", ct)).StatusCode);

        await ChangeAsync(cousins, "All cousins", CousinsPassword, "viewer");

        Assert.Equal(HttpStatusCode.OK, (await cousin.GetAsync("/api/issues", ct)).StatusCode);
        using (HttpRequestMessage logout = new(HttpMethod.Post, "/api/auth/logout"))
        {
            logout.Headers.Add("X-XSRF-TOKEN", token);
            Assert.Equal(HttpStatusCode.NoContent, (await otherCousin.SendAsync(logout, ct)).StatusCode);
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await otherCousin.GetAsync("/api/auth/me", ct)).StatusCode);

        const string newPassword = "orchard window kettle";
        await ChangeAsync(cousins, "All cousins", newPassword, "viewer");

        Assert.Equal(HttpStatusCode.Unauthorized, (await cousin.GetAsync("/api/auth/me", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await friend.GetAsync("/api/auth/me", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await instance.Admin.GetAsync("/api/auth/me", ct)).StatusCode);

        Assert.Equal(HttpStatusCode.BadRequest, (await SharedPasswords.SignInAsync(cousin, CousinsPassword, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await SharedPasswords.SignInAsync(cousin, newPassword, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await cousin.GetAsync("/api/auth/me", ct)).StatusCode);

        Assert.Equal(
            HttpStatusCode.NoContent,
            (await WebTestClient.SendJsonAsync(instance.Admin, HttpMethod.Delete, $"{Url}/{friends}", null, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await friend.GetAsync("/api/auth/me", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await cousin.GetAsync("/api/auth/me", ct)).StatusCode);

        async Task ChangeAsync(Guid id, string name, string password, string role)
        {
            HttpResponseMessage changed = await WebTestClient.SendJsonAsync(
                instance.Admin, HttpMethod.Put, $"{Url}/{id}", new { name, password, role }, ct);
            Assert.Equal(HttpStatusCode.NoContent, changed.StatusCode);
        }
    }

    [Fact]
    public async Task A_shared_password_session_lasts_90_days_after_the_last_visit()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        TestClock clock = new();
        await using KapwaApiFactory factory = new(connectionString) { Clock = clock };
        (_, User admin) = await TestTokens.MintAsync(factory, role: UserRole.Admin);
        using HttpClient adminWeb = await WebTestClient.SignedInAsync(factory, admin.Id);
        await SharedPasswords.AddAsync(adminWeb, "Cousins", CousinsPassword, "guest", ct);
        using HttpClient cousin = await SignedInWithAsync(factory, CousinsPassword, ct);

        clock.UtcNow += TimeSpan.FromDays(40);
        Assert.Equal(HttpStatusCode.OK, (await cousin.GetAsync("/api/auth/me", ct)).StatusCode);

        clock.UtcNow += TimeSpan.FromDays(85);
        Assert.Equal(HttpStatusCode.OK, (await cousin.GetAsync("/api/auth/me", ct)).StatusCode);

        clock.UtcNow += TimeSpan.FromDays(91);
        Assert.Equal(HttpStatusCode.Unauthorized, (await cousin.GetAsync("/api/auth/me", ct)).StatusCode);
    }

    [Fact]
    public async Task Ten_wrong_passwords_from_one_address_make_it_wait_and_right_ones_do_not_count()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        TestClock clock = new();
        await using KapwaApiFactory factory = new(connectionString) { Clock = clock };
        (_, User admin) = await TestTokens.MintAsync(factory, role: UserRole.Admin);
        using HttpClient adminWeb = await WebTestClient.SignedInAsync(factory, admin.Id);
        await SharedPasswords.AddAsync(adminWeb, "Cousins", CousinsPassword, "guest", ct);
        using HttpClient house = WebTestClient.FromPeer(factory, "203.0.113.7");
        using HttpClient elsewhere = WebTestClient.FromPeer(factory, "203.0.113.8");

        await AssertWrongAsync(1);
        clock.UtcNow += TimeSpan.FromMinutes(10);
        await AssertWrongAsync(8);
        for (int i = 0; i < 12; i++)
        {
            await AssertRightAsync(house);
        }

        await AssertWrongAsync(1);

        HttpResponseMessage refused = await SharedPasswords.SignInAsync(house, CousinsPassword, ct);
        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
        Assert.InRange(refused.Headers.RetryAfter!.Delta!.Value.TotalSeconds, 1, 300);
        JsonElement body = await refused.Content.ReadFromJsonAsync<JsonElement>(ct);
        Assert.Equal("too_many_attempts", body.GetProperty("code").GetString());
        Assert.Equal("Too many wrong passwords. Try again in 5 minutes.", body.GetProperty("message").GetString());
        await AssertRightAsync(elsewhere);

        clock.UtcNow += TimeSpan.FromMinutes(5) + TimeSpan.FromSeconds(1);
        await AssertRightAsync(house);
        await AssertWrongAsync(1);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await SharedPasswords.SignInAsync(house, CousinsPassword, ct)).StatusCode);

        clock.UtcNow += TimeSpan.FromMinutes(10);
        await AssertRightAsync(house);

        async Task AssertWrongAsync(int times)
        {
            for (int i = 0; i < times; i++)
            {
                Assert.Equal(HttpStatusCode.BadRequest, (await SharedPasswords.SignInAsync(house, "not the password", ct)).StatusCode);
            }
        }

        async Task AssertRightAsync(HttpClient client) =>
            Assert.Equal(HttpStatusCode.NoContent, (await SharedPasswords.SignInAsync(client, CousinsPassword, ct)).StatusCode);
    }

    [Fact]
    public async Task Wrong_passwords_from_one_ipv6_network_count_together()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using TestInstance instance = await TestInstance.CreateAsync(postgres);
        await SharedPasswords.AddAsync(instance.Admin, "Cousins", CousinsPassword, "guest", ct);

        for (int i = 1; i <= 10; i++)
        {
            using HttpClient guesser = WebTestClient.FromPeer(instance.Factory, $"2001:db8:0:7:{i}::{i}");
            Assert.Equal(HttpStatusCode.BadRequest, (await SharedPasswords.SignInAsync(guesser, "not the password", ct)).StatusCode);
        }

        using HttpClient sameNetwork = WebTestClient.FromPeer(instance.Factory, "2001:db8:0:7:ffff::1");
        using HttpClient nextNetwork = WebTestClient.FromPeer(instance.Factory, "2001:db8:0:8::1");
        Assert.Equal(HttpStatusCode.TooManyRequests, (await SharedPasswords.SignInAsync(sameNetwork, CousinsPassword, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await SharedPasswords.SignInAsync(nextNetwork, CousinsPassword, ct)).StatusCode);
    }

    // The endpoint has no antiforgery token, so it must refuse every type of body a page on another site can send without
    // the browser asking first, and give no answer that lets the browser send JSON.
    [Fact]
    public async Task Another_site_cannot_sign_someone_in_with_a_shared_password()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using TestInstance instance = await TestInstance.CreateAsync(postgres);
        await SharedPasswords.AddAsync(instance.Admin, "Cousins", CousinsPassword, "guest", ct);
        using HttpClient client = WebTestClient.Anonymous(instance.Factory);

        foreach (string? type in new[] { "text/plain", "application/x-www-form-urlencoded", "multipart/form-data; boundary=x", null })
        {
            using StringContent body = new($$"""{"password":"{{CousinsPassword}}"}""");
            body.Headers.ContentType = type is null ? null : MediaTypeHeaderValue.Parse(type);
            HttpResponseMessage refused = await client.PostAsync(SignInUrl, body, ct);
            // Routing answers a type the endpoint does not take, and that answer needs a session, so it is 401 without one.
            Assert.Contains(refused.StatusCode, new[] { HttpStatusCode.UnsupportedMediaType, HttpStatusCode.Unauthorized });
            Assert.False(refused.Headers.Contains("Set-Cookie"));
        }

        using HttpRequestMessage preflight = new(HttpMethod.Options, SignInUrl);
        preflight.Headers.Add("Origin", "https://elsewhere.example");
        preflight.Headers.Add("Access-Control-Request-Method", "POST");
        preflight.Headers.Add("Access-Control-Request-Headers", "content-type");
        HttpResponseMessage answer = await client.SendAsync(preflight, ct);
        Assert.False(answer.Headers.Contains("Access-Control-Allow-Origin"));
    }

    private static async Task<HttpClient> SignedInWithAsync(KapwaApiFactory factory, string password, CancellationToken ct)
    {
        HttpClient client = WebTestClient.Anonymous(factory);
        Assert.Equal(HttpStatusCode.NoContent, (await SharedPasswords.SignInAsync(client, password, ct)).StatusCode);
        return client;
    }

    private static async Task<bool> HasSharedPasswordsAsync(HttpClient client, CancellationToken ct) =>
        (await WebTestClient.GetOkAsync(client, "/api/access", ct)).GetProperty("sharedPasswords").GetBoolean();

    private static async Task<Guid[]> FoundAsync(HttpClient client, CancellationToken ct) =>
        [.. (await WebTestClient.GetOkAsync(client, "/api/search?q=ana", ct)).GetProperty("results").EnumerateArray()
            .Select(h => h.GetProperty("id").GetGuid())];

    private static (string?, string?, string?)[] Rows(JsonElement list) =>
        [.. list.EnumerateArray().Select(r => (
            r.GetProperty("name").GetString(), r.GetProperty("role").GetString(), r.GetProperty("password").GetString()))];

    private static async Task<int> AuditEntriesAsync(TestInstance instance, CancellationToken ct)
    {
        await using AsyncServiceScope scope = instance.Factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<KapwaDbContext>().AuditEntries.CountAsync(ct);
    }
}
