using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Kapwa.Core;
using Kapwa.Core.Model;
using Kapwa.Core.Services;
using Kapwa.Core.Writes;
using Kapwa.Tests.Integration.Support;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using ModelContextProtocol.Client;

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

        object hiddenVisitors = new { level = "hidden", sourceFiles = false, givenName = "initial", facts = true };
        object maskedVisitors = LivingSettings.Audience("masked");
        object viewers = LivingSettings.Audience("visible");

        // Nothing stored yet: the defaults.
        JsonElement defaults = await adminWeb.GetFromJsonAsync<JsonElement>("/api/admin/access", ct);
        Assert.False(defaults.GetProperty("publicAccess").GetBoolean());
        AssertAudience(defaults.GetProperty("viewers"), "visible", sourceFiles: true, memos: true);
        AssertAudience(defaults.GetProperty("visitors"), "masked", sourceFiles: false, memos: false);

        // Visitors sent as hidden are saved masked, a field the settings do not have is ignored, and public access on keeps them.
        Assert.Equal(HttpStatusCode.NoContent, (await Put(adminWeb, "/api/admin/access/living", new { visitors = hiddenVisitors, viewers }, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Put(adminWeb, "/api/admin/access", new { publicAccess = true }, ct)).StatusCode);
        JsonElement afterPublic = await adminWeb.GetFromJsonAsync<JsonElement>("/api/admin/access", ct);
        Assert.True(afterPublic.GetProperty("publicAccess").GetBoolean());
        AssertAudience(afterPublic.GetProperty("visitors"), "masked", sourceFiles: false, memos: false);

        // Public access off, then masked visitors: public access stays off, and defaults stay unchanged.
        Assert.Equal(HttpStatusCode.NoContent, (await Put(adminWeb, "/api/admin/access", new { publicAccess = false }, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Put(adminWeb, "/api/admin/access/living", new { visitors = maskedVisitors, viewers }, ct)).StatusCode);
        JsonElement afterLiving = await adminWeb.GetFromJsonAsync<JsonElement>("/api/admin/access", ct);
        Assert.False(afterLiving.GetProperty("publicAccess").GetBoolean());
        AssertAudience(afterLiving.GetProperty("visitors"), "masked", sourceFiles: true, memos: true);
        AssertAudience(afterLiving.GetProperty("defaults").GetProperty("visitors"), "masked", sourceFiles: false, memos: false);
        AssertAudience(afterLiving.GetProperty("defaults").GetProperty("viewers"), "visible", sourceFiles: true, memos: true);

        // Anyone still reads only whether public access is on and what it gives visitors.
        JsonElement open = await anonymous.GetFromJsonAsync<JsonElement>("/api/access", ct);
        Assert.Equal(["publicAccess", "sourceFiles", "memos"], open.EnumerateObject().Select(p => p.Name));

        // A level the settings do not have, or a missing audience, is refused and stores nothing.
        foreach (object body in new object[]
        {
            new { visitors = LivingSettings.Audience("secret"), viewers },
            new { visitors = maskedVisitors, viewers = LivingSettings.Audience("full") },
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
    public async Task Each_reader_is_told_whether_they_are_given_source_files_and_memos()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using KapwaApiFactory factory = new(await postgres.CreateEmptyDatabaseAsync());
        (_, User admin) = await TestTokens.MintAsync(factory, role: UserRole.Admin);
        (_, User editor) = await TestTokens.MintAsync(factory, role: UserRole.Editor);
        (_, User viewer) = await TestTokens.MintAsync(factory, role: UserRole.Viewer);
        (_, User none) = await TestTokens.MintAsync(factory, role: UserRole.None);
        using HttpClient adminWeb = await WebTestClient.SignedInAsync(factory, admin.Id);
        using HttpClient editorWeb = await WebTestClient.SignedInAsync(factory, editor.Id);
        using HttpClient viewerWeb = await WebTestClient.SignedInAsync(factory, viewer.Id);
        using HttpClient noneWeb = await WebTestClient.SignedInAsync(factory, none.Id);
        using HttpClient anonymous = WebTestClient.Anonymous(factory);

        async Task AssertReadsAsync(HttpClient web, string url, bool sourceFiles, bool memos)
        {
            JsonElement told = await WebTestClient.GetOkAsync(web, url, ct);
            Assert.Equal((sourceFiles, memos), (told.GetProperty("sourceFiles").GetBoolean(), told.GetProperty("memos").GetBoolean()));
        }

        // Visitors have both switched on and viewers one each way round, while public access is still off.
        Assert.Equal(
            HttpStatusCode.NoContent,
            (await LivingSettings.PutLivingAsync(
                adminWeb, LivingSettings.Audience("masked"), LivingSettings.Audience("visible", sourceFiles: true, memos: false), ct)).StatusCode);
        await AssertReadsAsync(anonymous, "/api/access", false, false);
        await AssertReadsAsync(noneWeb, "/api/auth/me", false, false);
        await AssertReadsAsync(viewerWeb, "/api/auth/me", true, false);
        await AssertReadsAsync(editorWeb, "/api/auth/me", true, true);

        Assert.Equal(HttpStatusCode.NoContent, (await Put(adminWeb, "/api/admin/access", new { publicAccess = true }, ct)).StatusCode);
        await AssertReadsAsync(anonymous, "/api/access", true, true);
        await AssertReadsAsync(noneWeb, "/api/auth/me", true, true);

        Assert.Equal(
            HttpStatusCode.NoContent,
            (await LivingSettings.PutLivingAsync(
                adminWeb, LivingSettings.Audience("masked", sourceFiles: false), LivingSettings.Audience("visible", sourceFiles: false), ct)).StatusCode);
        await AssertReadsAsync(anonymous, "/api/access", false, true);
        await AssertReadsAsync(viewerWeb, "/api/auth/me", false, true);
        await AssertReadsAsync(adminWeb, "/api/auth/me", true, true);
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

    [Fact]
    public async Task Inferring_deaths_is_off_until_saved_and_off_again_when_left_out()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using KapwaApiFactory factory = new(await postgres.CreateEmptyDatabaseAsync());
        (_, User admin) = await TestTokens.MintAsync(factory, role: UserRole.Admin);
        using HttpClient adminWeb = await WebTestClient.SignedInAsync(factory, admin.Id);
        object visitors = LivingSettings.Audience("masked");
        object viewers = LivingSettings.Audience("visible");

        async Task AssertInfersAsync(bool infers)
        {
            JsonElement access = await adminWeb.GetFromJsonAsync<JsonElement>("/api/admin/access", ct);
            Assert.Equal(infers, access.GetProperty("infersDeaths").GetBoolean());
            Assert.False(access.GetProperty("defaults").GetProperty("infersDeaths").GetBoolean());
            Assert.Equal(0, access.GetProperty("inferredDeaths").GetInt32());
        }

        await AssertInfersAsync(false);
        Assert.Equal(HttpStatusCode.NoContent, (await LivingSettings.PutLivingAsync(adminWeb, visitors, viewers, ct, infersDeaths: true)).StatusCode);
        await AssertInfersAsync(true);
        Assert.Equal(HttpStatusCode.NoContent, (await Put(adminWeb, "/api/admin/access", new { publicAccess = true }, ct)).StatusCode);
        await AssertInfersAsync(true);
        Assert.Equal(HttpStatusCode.NoContent, (await Put(adminWeb, "/api/admin/access/living", new { visitors, viewers }, ct)).StatusCode);
        await AssertInfersAsync(false);
    }

    [Fact]
    public async Task An_audience_stored_as_hidden_reads_living_people_masked()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User editor) = await TestTokens.MintAsync(factory, role: UserRole.Editor);
        (_, User admin) = await TestTokens.MintAsync(factory, role: UserRole.Admin);
        (string viewerToken, User viewer) = await TestTokens.MintAsync(factory, role: UserRole.Viewer);
        using HttpClient editorWeb = await WebTestClient.SignedInAsync(factory, editor.Id);
        using HttpClient adminWeb = await WebTestClient.SignedInAsync(factory, admin.Id);
        using HttpClient viewerWeb = await WebTestClient.SignedInAsync(factory, viewer.Id);

        // Ana is living; her father, her child and her spouse have died. A citation that names her cites her link to her father.
        Guid ana;
        Guid father;
        Guid child;
        Guid spouse;
        Guid citation = Guid.Empty;
        await using (AsyncServiceScope scope = factory.Services.CreateAsyncScope())
        {
            IServiceProvider services = scope.ServiceProvider;
            Actor actor = new(editor.Id, editor.UserName!, "test");
            TestCreates creates = new(services);
            ana = (await creates.PersonAsync(
                actor,
                new NewPerson("Ana Santos", "female", [new NewNamePart("given", "Ana"), new NewNamePart("paternal_surname", "Santos")], "Ask her cousins"),
                ct)).PersonId;
            father = await TestTrees.AddPersonAsync(services, actor, "Pedro Santos", "male", ct);
            child = await TestTrees.AddPersonAsync(services, actor, "Luis Cruz", "male", ct);
            spouse = await TestTrees.AddPersonAsync(services, actor, "Juan Cruz", "male", ct);
            foreach (Guid dead in new[] { father, child, spouse })
            {
                await creates.FactAsync(actor, new NewFact("death", [new NewFactParticipant(dead, "subject")], Date: "2001"), ct);
            }

            await creates.FactAsync(actor, new NewFact("birth", [new NewFactParticipant(ana, "child")], Date: "1960"), ct);
            await creates.FactAsync(
                actor,
                new NewFact("marriage", [new NewFactParticipant(spouse, "spouse"), new NewFactParticipant(ana, "spouse")], Date: "1985"),
                ct);
            Guid parentage = (await creates.RelationshipAsync(actor, new NewRelationship(father, ana), ct)).RelationshipId;
            await creates.RelationshipAsync(actor, new NewRelationship(ana, child), ct);
            await TestWrites.RunAsync(
                services,
                actor,
                async (writes, token) =>
                {
                    Guid source = await writes.CreateSourceAsync(new("Baptism register"), token);
                    citation = await writes.CreateCitationAsync(source, new CitationValues("p. 4", null, null, null), token);
                    await writes.CreateCitationNameAsync(citation, 0, "Ana Maria Santos", null, null, ana, token);
                    await writes.CreateCitationLinkAsync(citation, 0, null, parentage, false, token);
                    await writes.CreateExternalIdAsync(ana, "familysearch", "ANA1-234", token);
                },
                ct);
        }

        Guid sourceId = await WebTestClient.CreateAsync(editorWeb, "/api/sources", new { title = "Family photos" }, ct);
        Guid fileId = await TestMedia.UploadToSourceAsync(editorWeb, sourceId, null, TestImages.Jpeg(2000, 1500), "family.jpg", ct);
        byte[] photo = TestImages.Jpeg(256, 256);
        Assert.Equal(HttpStatusCode.OK, (await TestMedia.PhotoFormAsync(editorWeb, ana, photo, fileId, null, (0, 0, 1, 1), ct)).StatusCode);

        // The row holds what an earlier settings page could store: a hidden level beside the fields it had.
        Assert.Equal(
            HttpStatusCode.NoContent,
            (await LivingSettings.PutLivingAsync(adminWeb, LivingSettings.Audience("masked"), LivingSettings.Audience("visible"), ct)).StatusCode);
        const string stored = """
            {"publicAccess":false,
             "visitors":{"level":"masked","givenName":"hidden","surname":"full","facts":false,"relationships":true,"sourceFiles":false},
             "viewers":{"level":"hidden","givenName":"initial","surname":"hidden","facts":true,"relationships":false,"photo":true,"notes":true,"externalIds":true,"citationsInFull":true,"sourceFiles":true}}
            """;
        await new TestDb(connectionString).ExecuteAsync(
            """UPDATE "InstanceSettings" SET "Value" = CAST(@value AS jsonb) WHERE "Key" = 'access'""", ct, ("value", stored));

        JsonElement page = await WebTestClient.GetOkAsync(viewerWeb, $"/api/persons/{ana}", ct);
        Assert.Equal("Living Santos", Assert.Single(page.GetProperty("names").EnumerateArray()).GetProperty("untrusted").GetProperty("nameAsWritten").GetString());
        Assert.Equal("female", page.GetProperty("sex").GetString());
        Assert.Equal(
            new[] { father, child }.Order(),
            page.GetProperty("relationships").EnumerateArray().Select(r => r.GetProperty("otherPerson").GetProperty("personId").GetGuid()).Order());
        JsonElement couple = Assert.Single(page.GetProperty("couples").EnumerateArray());
        Assert.Equal(spouse, couple.GetProperty("person").GetProperty("personId").GetGuid());
        JsonElement mark = Assert.Single(couple.GetProperty("marks").EnumerateArray());
        Assert.Equal("marriage", mark.GetProperty("type").GetString());
        Assert.Equal(JsonValueKind.Null, mark.GetProperty("date").ValueKind);
        foreach (string list in new[] { "facts", "externalIds", "namedIn" })
        {
            Assert.Empty(page.GetProperty(list).EnumerateArray());
        }

        Assert.Equal(JsonValueKind.Null, page.GetProperty("photo").ValueKind);
        Assert.Equal(JsonValueKind.Null, page.GetProperty("untrusted").GetProperty("notes").ValueKind);

        await using McpClient client = await McpTestClient.ConnectAsync(factory, viewerToken);
        JsonElement people = await McpTestClient.CallOkAsync(client, "get_people", $$$"""{"personIds": ["{{{ana}}}"]}""", ct);
        foreach (string body in new[] { page.GetRawText(), people.GetRawText() })
        {
            Assert.DoesNotContain("Ana Maria Santos", body, StringComparison.Ordinal);
            Assert.DoesNotContain(citation.ToString(), body, StringComparison.Ordinal);
        }

        JsonElement read = await adminWeb.GetFromJsonAsync<JsonElement>("/api/admin/access", ct);
        Assert.Equal("masked", read.GetProperty("viewers").GetProperty("level").GetString());

        // The row was stored before memos had a setting, so each audience has its own default.
        Assert.False(read.GetProperty("visitors").GetProperty("memos").GetBoolean());
        Assert.True(read.GetProperty("viewers").GetProperty("memos").GetBoolean());
    }

    private static Task<HttpResponseMessage> Put(HttpClient web, string url, object body, CancellationToken ct) =>
        WebTestClient.SendJsonAsync(web, HttpMethod.Put, url, body, ct);

    // An audience reads back as its level and whether it has source files and memos, and nothing else.
    private static void AssertAudience(JsonElement audience, string level, bool sourceFiles, bool memos)
    {
        Assert.Equal(["level", "sourceFiles", "memos"], audience.EnumerateObject().Select(p => p.Name));
        Assert.Equal(level, audience.GetProperty("level").GetString());
        Assert.Equal(sourceFiles, audience.GetProperty("sourceFiles").GetBoolean());
        Assert.Equal(memos, audience.GetProperty("memos").GetBoolean());
    }
}
