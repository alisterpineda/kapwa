using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Kapwa.Core;
using Kapwa.Core.Model;
using Kapwa.Tests.Integration.Support;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Kapwa.Tests.Integration.Host;

public class AccessSettingsTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Living_people_settings_default_per_audience_and_each_put_keeps_the_other_part()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User editor) = await TestTokens.MintAsync(factory, role: UserRole.Editor);
        (_, User admin) = await TestTokens.MintAsync(factory, role: UserRole.Admin);
        using HttpClient editorWeb = await WebTestClient.SignedInAsync(factory, editor.Id);
        using HttpClient adminWeb = await WebTestClient.SignedInAsync(factory, admin.Id);
        using HttpClient anonymous = WebTestClient.Anonymous(factory);

        object hiddenVisitors = Audience("hidden", "hidden", "hidden", sourceFiles: false);
        object maskedVisitors = Audience("masked", "initial", "full", sourceFiles: true);
        object viewers = Audience("visible", "hidden", "full", sourceFiles: true);

        // Nothing stored yet: the defaults.
        JsonElement defaults = await adminWeb.GetFromJsonAsync<JsonElement>("/api/admin/access", ct);
        Assert.False(defaults.GetProperty("publicAccess").GetBoolean());
        AssertAudience(defaults.GetProperty("viewers"), "visible", "hidden", "full", relationships: true, sourceFiles: true);
        AssertAudience(defaults.GetProperty("visitors"), "masked", "hidden", "full", relationships: true, sourceFiles: false);
        JsonElement visitorDefaults = defaults.GetProperty("visitors");
        foreach (string box in new[] { "facts", "photo", "notes", "externalIds", "citationsInFull" })
        {
            Assert.False(visitorDefaults.GetProperty(box).GetBoolean());
        }

        // Hidden visitors, then public access on: the visitors stay hidden.
        Assert.Equal(HttpStatusCode.NoContent, (await Put(adminWeb, "/api/admin/access/living", new { visitors = hiddenVisitors, viewers }, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Put(adminWeb, "/api/admin/access", new { publicAccess = true }, ct)).StatusCode);
        JsonElement afterPublic = await adminWeb.GetFromJsonAsync<JsonElement>("/api/admin/access", ct);
        Assert.True(afterPublic.GetProperty("publicAccess").GetBoolean());
        AssertAudience(afterPublic.GetProperty("visitors"), "hidden", "hidden", "hidden", relationships: true, sourceFiles: false);

        // Public access off, then masked visitors: public access stays off, and defaults stay unchanged.
        Assert.Equal(HttpStatusCode.NoContent, (await Put(adminWeb, "/api/admin/access", new { publicAccess = false }, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Put(adminWeb, "/api/admin/access/living", new { visitors = maskedVisitors, viewers }, ct)).StatusCode);
        JsonElement afterLiving = await adminWeb.GetFromJsonAsync<JsonElement>("/api/admin/access", ct);
        Assert.False(afterLiving.GetProperty("publicAccess").GetBoolean());
        AssertAudience(afterLiving.GetProperty("visitors"), "masked", "initial", "full", relationships: true, sourceFiles: true);
        AssertAudience(afterLiving.GetProperty("defaults").GetProperty("visitors"), "masked", "hidden", "full", relationships: true, sourceFiles: false);
        AssertAudience(afterLiving.GetProperty("defaults").GetProperty("viewers"), "visible", "hidden", "full", relationships: true, sourceFiles: true);

        // Anyone still reads only whether public access is on.
        JsonElement open = await anonymous.GetFromJsonAsync<JsonElement>("/api/access", ct);
        Assert.Equal(["publicAccess"], open.EnumerateObject().Select(p => p.Name));

        // A term the settings do not have, or a missing audience, is refused and stores nothing.
        foreach (object body in new object[]
        {
            new { visitors = Audience("secret", "hidden", "full", true), viewers },
            new { visitors = maskedVisitors, viewers = Audience("visible", "middle", "full", true) },
            new { visitors = maskedVisitors, viewers = Audience("visible", "hidden", "everything", true) },
            new { visitors = maskedVisitors },
        })
        {
            HttpResponseMessage refused = await Put(adminWeb, "/api/admin/access/living", body, ct);
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.Equal("invalid_value", (await refused.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
        }

        Assert.Equal("masked", (await adminWeb.GetFromJsonAsync<JsonElement>("/api/admin/access", ct)).GetProperty("visitors").GetProperty("level").GetString());

        // An editor is forbidden and a visitor is unauthorised.
        Assert.Equal(HttpStatusCode.Forbidden, (await editorWeb.GetAsync("/api/admin/access", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/admin/access", ct)).StatusCode);
        foreach (string url in new[] { "/api/admin/access", "/api/admin/access/living" })
        {
            object body = url.EndsWith("living", StringComparison.Ordinal) ? new { visitors = maskedVisitors, viewers } : new { publicAccess = true };
            Assert.Equal(HttpStatusCode.Forbidden, (await Put(editorWeb, url, body, ct)).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PutAsJsonAsync(url, body, ct)).StatusCode);
        }

        // Four PUTs changed something; each wrote one entry.
        await using AsyncServiceScope scope = factory.Services.CreateAsyncScope();
        Assert.Equal(4, await scope.ServiceProvider.GetRequiredService<KapwaDbContext>().AuditEntries
            .CountAsync(a => a.RecordType == "instance_setting", ct));
    }

    [Fact]
    public async Task The_recent_deaths_number_is_unset_until_saved_and_is_refused_outside_1_to_110()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User admin) = await TestTokens.MintAsync(factory, role: UserRole.Admin);
        using HttpClient adminWeb = await WebTestClient.SignedInAsync(factory, admin.Id);
        object visitors = LivingSettings.Audience("masked");
        object viewers = LivingSettings.Audience("visible");

        async Task<JsonElement> RecentDeathYearsAsync() =>
            (await adminWeb.GetFromJsonAsync<JsonElement>("/api/admin/access", ct)).GetProperty("recentDeathYears");

        Assert.Equal(JsonValueKind.Null, (await RecentDeathYearsAsync()).ValueKind);

        Assert.Equal(HttpStatusCode.NoContent, (await LivingSettings.PutLivingAsync(adminWeb, visitors, viewers, ct, recentDeathYears: 25)).StatusCode);
        Assert.Equal(25, (await RecentDeathYearsAsync()).GetInt32());

        Assert.Equal(HttpStatusCode.NoContent, (await Put(adminWeb, "/api/admin/access", new { publicAccess = true }, ct)).StatusCode);
        Assert.Equal(25, (await RecentDeathYearsAsync()).GetInt32());

        foreach (int refused in new[] { 0, 111, -5 })
        {
            HttpResponseMessage response = await LivingSettings.PutLivingAsync(adminWeb, visitors, viewers, ct, recentDeathYears: refused);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal("invalid_value", (await response.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
            Assert.Equal(25, (await RecentDeathYearsAsync()).GetInt32());
        }

        // A body without the key unsets it, as does a null.
        Assert.Equal(HttpStatusCode.NoContent, (await LivingSettings.PutLivingAsync(adminWeb, visitors, viewers, ct, recentDeathYears: 25)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Put(adminWeb, "/api/admin/access/living", new { visitors, viewers }, ct)).StatusCode);
        Assert.Equal(JsonValueKind.Null, (await RecentDeathYearsAsync()).ValueKind);

        Assert.Equal(HttpStatusCode.NoContent, (await LivingSettings.PutLivingAsync(adminWeb, visitors, viewers, ct, recentDeathYears: 25)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await LivingSettings.PutLivingAsync(adminWeb, visitors, viewers, ct, recentDeathYears: null)).StatusCode);
        Assert.Equal(JsonValueKind.Null, (await RecentDeathYearsAsync()).ValueKind);
    }

    private static Task<HttpResponseMessage> Put(HttpClient web, string url, object body, CancellationToken ct) =>
        WebTestClient.SendJsonAsync(web, HttpMethod.Put, url, body, ct);

    private static object Audience(string level, string givenName, string surname, bool sourceFiles) => new
    {
        level,
        givenName,
        surname,
        facts = false,
        relationships = true,
        photo = false,
        notes = false,
        externalIds = false,
        citationsInFull = false,
        sourceFiles,
    };

    private static void AssertAudience(JsonElement audience, string level, string givenName, string surname, bool relationships, bool sourceFiles)
    {
        Assert.Equal(level, audience.GetProperty("level").GetString());
        Assert.Equal(givenName, audience.GetProperty("givenName").GetString());
        Assert.Equal(surname, audience.GetProperty("surname").GetString());
        Assert.Equal(relationships, audience.GetProperty("relationships").GetBoolean());
        Assert.Equal(sourceFiles, audience.GetProperty("sourceFiles").GetBoolean());
    }
}
