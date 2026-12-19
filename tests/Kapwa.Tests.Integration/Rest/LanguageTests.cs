using System.Net;
using System.Text.Json;

using Kapwa.Core.Model;

using Xunit;

namespace Kapwa.Tests.Integration.Rest;

public class LanguageTests(PostgresFixture postgres)
{
    [Fact]
    public async Task The_languages_a_translation_may_be_in_are_listed_for_readers()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User viewer) = await TestTokens.MintAsync(factory, role: UserRole.Viewer);
        (_, User none) = await TestTokens.MintAsync(factory, role: UserRole.None);
        using HttpClient viewerWeb = await WebTestClient.SignedInAsync(factory, viewer.Id);
        using HttpClient noneWeb = await WebTestClient.SignedInAsync(factory, none.Id);
        using HttpClient anonymous = WebTestClient.Anonymous(factory);

        JsonElement[] languages = [.. (await WebTestClient.GetOkAsync(viewerWeb, "/api/languages", ct)).EnumerateArray()];
        string[] tags = [.. languages.Select(l => l.GetProperty("tag").GetString()!)];
        string[] names = [.. languages.Select(l => l.GetProperty("name").GetString()!)];
        Assert.Contains(languages, l => l.GetProperty("tag").GetString() == "la" && l.GetProperty("name").GetString() == "Latin");
        Assert.Contains(languages, l => l.GetProperty("tag").GetString() == "tl" && l.GetProperty("name").GetString() == "Tagalog");
        Assert.DoesNotContain("iw", tags);
        Assert.DoesNotContain("phi", tags);
        Assert.Equal(names.Order(StringComparer.Ordinal), names);

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/languages", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await noneWeb.GetAsync("/api/languages", ct)).StatusCode);
    }
}
