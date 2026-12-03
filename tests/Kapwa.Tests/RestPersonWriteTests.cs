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

    [Fact]
    public async Task A_persons_details_and_names_are_edited_and_the_only_name_cannot_be_removed()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User user, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        async Task<JsonElement> BodyAsync(HttpResponseMessage response) => await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        async Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, object? body) => await WebTestClient.SendJsonAsync(web, method, url, body, ct);
        async Task<long> AuditCountAsync()
        {
            using IServiceScope scope = factory.Services.CreateScope();
            return await scope.ServiceProvider.GetRequiredService<KapwaDbContext>().AuditEntries.LongCountAsync(ct);
        }

        HttpResponseMessage created = await SendAsync(HttpMethod.Post, "/api/persons", new { nameAsWritten = "Ana Reyes", sex = "male" });
        Guid id = (await BodyAsync(created)).GetProperty("id").GetGuid();

        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(HttpMethod.Put, $"/api/persons/{id}", new { sex = "female", livingStatus = "deceased" })).StatusCode);
        JsonElement person = await WebTestClient.GetOkAsync(web, $"/api/persons/{id}", ct);
        Assert.Equal("female", person.GetProperty("sex").GetString());
        Assert.Equal("deceased", person.GetProperty("livingStatus").GetString());
        Guid first = person.GetProperty("names")[0].GetProperty("id").GetGuid();

        HttpResponseMessage added = await SendAsync(HttpMethod.Post, $"/api/persons/{id}/names",
            new { nameAsWritten = "Anita Cruz", nameParts = new[] { new { type = "nickname", value = "Anita" } } });
        Assert.Equal(HttpStatusCode.OK, added.StatusCode);
        Guid second = (await BodyAsync(added)).GetProperty("id").GetGuid();
        person = await WebTestClient.GetOkAsync(web, $"/api/persons/{id}", ct);
        JsonElement[] names = person.GetProperty("names").EnumerateArray().ToArray();
        Assert.Equal([first, second], names.Select(n => n.GetProperty("id").GetGuid()));
        Assert.Equal(1, names[1].GetProperty("order").GetInt32());
        string[] sortKeys = names.Select(n => n.GetProperty("sortKey").GetString()!).ToArray();

        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(HttpMethod.Put, $"/api/persons/{id}/name-order", new { nameIds = new[] { second, first } })).StatusCode);
        person = await WebTestClient.GetOkAsync(web, $"/api/persons/{id}", ct);
        names = person.GetProperty("names").EnumerateArray().ToArray();
        Assert.Equal([second, first], names.Select(n => n.GetProperty("id").GetGuid()));
        Assert.Equal([sortKeys[1], sortKeys[0]], names.Select(n => n.GetProperty("sortKey").GetString()));

        long audits = await AuditCountAsync();
        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(HttpMethod.Put, $"/api/persons/{id}/name-order", new { nameIds = new[] { second, first } })).StatusCode);
        Assert.Equal(audits, await AuditCountAsync());

        HttpResponseMessage foreign = await SendAsync(HttpMethod.Post, "/api/persons", new { nameAsWritten = "Other Person" });
        Guid otherId = (await BodyAsync(foreign)).GetProperty("id").GetGuid();
        Guid otherName = (await WebTestClient.GetOkAsync(web, $"/api/persons/{otherId}", ct)).GetProperty("names")[0].GetProperty("id").GetGuid();
        HttpResponseMessage crossed = await SendAsync(HttpMethod.Put, $"/api/persons/{id}/name-order", new { nameIds = new[] { second, otherName } });
        Assert.Equal(HttpStatusCode.BadRequest, crossed.StatusCode);
        Assert.Equal("invalid_value", (await BodyAsync(crossed)).GetProperty("code").GetString());

        var parts = new[]
        {
            new { type = "given", value = "Ana" },
            new { type = "paternal_surname", value = "Reyes" },
            new { type = "maternal_surname", value = "Cruz" },
        };
        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(HttpMethod.Put, $"/api/person-names/{first}", new { nameAsWritten = "Ana Reyes Cruz", nameParts = parts })).StatusCode);
        person = await WebTestClient.GetOkAsync(web, $"/api/persons/{id}", ct);
        JsonElement edited = person.GetProperty("names").EnumerateArray().Single(n => n.GetProperty("id").GetGuid() == first);
        Assert.Equal(["given", "paternal_surname", "maternal_surname"], edited.GetProperty("parts").EnumerateArray().Select(p => p.GetProperty("type").GetString()));
        Assert.StartsWith("reyes cruz", edited.GetProperty("sortKey").GetString());

        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(HttpMethod.Delete, $"/api/person-names/{second}", null)).StatusCode);
        person = await WebTestClient.GetOkAsync(web, $"/api/persons/{id}", ct);
        Assert.Single(person.GetProperty("names").EnumerateArray());

        HttpResponseMessage last = await SendAsync(HttpMethod.Delete, $"/api/person-names/{first}", null);
        Assert.Equal(HttpStatusCode.BadRequest, last.StatusCode);
        Assert.Equal("name_required", (await BodyAsync(last)).GetProperty("code").GetString());

        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(HttpMethod.Put, $"/api/persons/{Guid.NewGuid()}", new { sex = "male", livingStatus = "living" })).StatusCode);
    }
}
