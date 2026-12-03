using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Kapwa.Core;
using Kapwa.Core.Model;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Kapwa.Tests;

public class RestPersonWriteTests(PostgresFixture postgres)
{
    [Fact]
    public async Task A_signed_in_user_creates_a_person_and_a_request_without_the_token_or_a_session_writes_nothing()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User user, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        var ana = new
        {
            nameAsWritten = "Ana Reyes",
            sex = "female",
            nameParts = new[] { new { type = "given", value = "Ana" }, new { type = "paternal_surname", value = "Reyes" } },
        };
        HttpResponseMessage created = await WebTestClient.SendJsonAsync(web, HttpMethod.Post, "/api/persons", ana, ct);
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        Guid id = (await created.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("id").GetGuid();

        JsonElement person = await WebTestClient.GetOkAsync(web, $"/api/persons/{id}", ct);
        Assert.Equal("female", person.GetProperty("sex").GetString());
        JsonElement name = Assert.Single(person.GetProperty("names").EnumerateArray());
        Assert.Equal("Ana Reyes", name.GetProperty("untrusted").GetProperty("nameAsWritten").GetString());
        JsonElement[] parts = name.GetProperty("parts").EnumerateArray().ToArray();
        Assert.Equal(["given", "paternal_surname"], parts.Select(p => p.GetProperty("type").GetString()));
        Assert.Equal(["Ana", "Reyes"], parts.Select(p => p.GetProperty("untrusted").GetProperty("value").GetString()));

        using (IServiceScope scope = factory.Services.CreateScope())
        {
            KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
            List<AuditEntry> rows = await db.AuditEntries.ToListAsync(ct);
            Assert.NotEmpty(rows);
            Assert.Single(rows.Select(r => r.BatchId).Distinct());
            Assert.All(rows, r => Assert.Equal("web", r.ClientName));
        }

        using HttpRequestMessage noToken = new(HttpMethod.Post, "/api/persons") { Content = JsonContent.Create(ana) };
        HttpResponseMessage withoutToken = await web.SendAsync(noToken, ct);
        Assert.Equal(HttpStatusCode.BadRequest, withoutToken.StatusCode);
        Assert.Equal("antiforgery_failed", (await withoutToken.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());

        using HttpClient anonymous = WebTestClient.Anonymous(factory);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsJsonAsync("/api/persons", ana, ct)).StatusCode);

        HttpResponseMessage robot = await WebTestClient.SendJsonAsync(web, HttpMethod.Post, "/api/persons", new { nameAsWritten = "Robot", sex = "robot" }, ct);
        Assert.Equal(HttpStatusCode.BadRequest, robot.StatusCode);
        Assert.False(string.IsNullOrEmpty((await robot.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString()));

        using (IServiceScope scope = factory.Services.CreateScope())
        {
            Assert.Equal(1, await scope.ServiceProvider.GetRequiredService<KapwaDbContext>().Persons.CountAsync(ct));
        }
    }
}
