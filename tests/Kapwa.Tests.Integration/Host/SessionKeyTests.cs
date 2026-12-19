using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Kapwa.Core.Model;
using Kapwa.Core.Services;

using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using Xunit;

namespace Kapwa.Tests.Integration.Host;

public class SessionKeyTests(PostgresFixture postgres)
{
    [Fact]
    public async Task A_session_opened_on_one_copy_of_the_api_is_accepted_by_a_second_copy_on_the_same_database()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        TestDb testDb = new(connectionString);
        await using KapwaApiFactory first = new(connectionString);

        User user;
        using (IServiceScope scope = first.Services.CreateScope())
        {
            user = await scope.ServiceProvider.GetRequiredService<UserService>().CreateAsync($"user-{Guid.NewGuid()}", ct);
        }

        using HttpClient firstClient = first.CreateClient(new() { AllowAutoRedirect = false, HandleCookies = false });
        HttpResponseMessage signIn = await firstClient.GetAsync($"/test/sign-in?userId={user.Id}", ct);
        signIn.EnsureSuccessStatusCode();
        string cookie = $".Kapwa.Session={WebTestClient.SetCookieValue(signIn, ".Kapwa.Session")}";

        Assert.True(await testDb.CountAsync("""SELECT count(*) FROM "DataProtectionKeys" """, ct) >= 1);
        Assert.Null(first.Services.GetRequiredService<IOptions<KeyManagementOptions>>().Value.XmlEncryptor);
        Assert.Equal("Kapwa", first.Services.GetRequiredService<IOptions<DataProtectionOptions>>().Value.ApplicationDiscriminator);

        await using KapwaApiFactory second = new(connectionString);
        using HttpClient secondClient = second.CreateClient(new() { AllowAutoRedirect = false, HandleCookies = false });

        using HttpRequestMessage withCookie = new(HttpMethod.Get, "/api/auth/me");
        withCookie.Headers.Add("Cookie", cookie);
        HttpResponseMessage accepted = await secondClient.SendAsync(withCookie, ct);
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        JsonElement body = await accepted.Content.ReadFromJsonAsync<JsonElement>(ct);
        Assert.Equal(user.Id, body.GetProperty("userId").GetGuid());

        Assert.Equal(HttpStatusCode.Unauthorized, (await secondClient.GetAsync("/api/auth/me", ct)).StatusCode);
    }
}