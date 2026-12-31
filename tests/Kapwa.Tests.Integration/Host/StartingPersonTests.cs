using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Kapwa.Tests.Integration.Support;

using Xunit;

namespace Kapwa.Tests.Integration.Host;

public class StartingPersonTests(PostgresFixture postgres)
{
    [Fact]
    public async Task An_admin_sets_the_starting_person_who_is_followed_through_a_merge()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using TestInstance instance = await TestInstance.CreateAsync(postgres);
        Guid duplicate = await instance.PersonAsync("Henry Venthorpe", "male", ct);
        Guid kept = await instance.PersonAsync("Henry James Venthorpe", "male", ct);

        Assert.Equal(JsonValueKind.Null, (await StartingAsync(instance.Admin, ct)).ValueKind);

        Assert.Equal(HttpStatusCode.NoContent, (await PutAsync(instance.Admin, duplicate, ct)).StatusCode);
        JsonElement chosen = await StartingAsync(instance.Admin, ct);
        Assert.Equal(duplicate, chosen.GetProperty("personId").GetGuid());
        Assert.Equal("Henry Venthorpe", chosen.GetProperty("untrusted").GetProperty("nameAsWritten").GetString());

        HttpResponseMessage unknown = await PutAsync(instance.Admin, Guid.NewGuid(), ct);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal("record_not_found", (await unknown.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
        Assert.Equal(duplicate, (await StartingAsync(instance.Admin, ct)).GetProperty("personId").GetGuid());

        await WebTestClient.MergePersonAsync(instance.Editor, duplicate, kept, ct);
        Assert.Equal(kept, (await StartingAsync(instance.Admin, ct)).GetProperty("personId").GetGuid());

        Assert.Equal(HttpStatusCode.Forbidden, (await instance.Editor.GetAsync("/api/admin/home", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await PutAsync(instance.Editor, null, ct)).StatusCode);
        Assert.Equal(kept, (await StartingAsync(instance.Admin, ct)).GetProperty("personId").GetGuid());

        Assert.Equal(
            HttpStatusCode.NoContent,
            (await WebTestClient.SendJsonAsync(instance.Editor, HttpMethod.Delete, $"/api/persons/{kept}", null, ct)).StatusCode);
        Assert.Equal(JsonValueKind.Null, (await StartingAsync(instance.Admin, ct)).ValueKind);

        // Null chooses nobody.
        Guid other = await instance.PersonAsync("Edith Pell", "female", ct);
        Assert.Equal(HttpStatusCode.NoContent, (await PutAsync(instance.Admin, other, ct)).StatusCode);
        Assert.Equal(other, (await StartingAsync(instance.Admin, ct)).GetProperty("personId").GetGuid());
        Assert.Equal(HttpStatusCode.NoContent, (await PutAsync(instance.Admin, null, ct)).StatusCode);
        Assert.Equal(JsonValueKind.Null, (await StartingAsync(instance.Admin, ct)).ValueKind);
    }

    private static async Task<JsonElement> StartingAsync(HttpClient web, CancellationToken ct) =>
        (await WebTestClient.GetOkAsync(web, "/api/admin/home", ct)).GetProperty("startingPerson");

    private static Task<HttpResponseMessage> PutAsync(HttpClient web, Guid? personId, CancellationToken ct) =>
        WebTestClient.SendJsonAsync(web, HttpMethod.Put, "/api/admin/home", new { personId }, ct);
}
