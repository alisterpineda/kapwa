using System.Net;
using System.Text.Json;

using Kapwa.Core;
using Kapwa.Core.Model;
using Kapwa.Tests.Integration.Support;

using Microsoft.Extensions.DependencyInjection;

using ModelContextProtocol.Client;

using Xunit;

using static Kapwa.Tests.Integration.Support.NamedRecords;

namespace Kapwa.Tests.Integration.Host;

public class LatestChangesTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Each_save_is_one_change_with_who_made_it_and_what_it_was()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using TestInstance instance = await TestInstance.CreateAsync(postgres);
        HttpClient web = instance.Editor;
        (string token, _) = await TestTokens.MintAsync(instance.Factory, userName: instance.Actor.UserName);
        await using McpClient mcp = await McpTestClient.ConnectAsync(instance.Factory, token);
        LoadedCitation loaded = await TestCitations.LoadBaptismAsync(mcp, ct);

        // Twelve names, of whom eight became people.
        JsonElement change = await NewestAsync(web, ct);
        AssertChange(change, "added", "citation", loaded.CitationId, added: true);
        Assert.Equal("Maribojoc. Baptism Records December 1915–October 1918", TitleOf(change.GetProperty("subject")));
        Assert.True(change.GetProperty("throughApp").GetBoolean());
        Assert.Equal(
            new Dictionary<string, int> { ["citation"] = 1, ["fact"] = 5, ["person"] = 8, ["relationship"] = 6, ["repository"] = 1, ["source"] = 1 },
            CountsOf(change));
        Assert.Equal(loaded.BundleBatchId, change.GetProperty("batchId").GetGuid());
        Assert.True(change.GetProperty("yours").GetBoolean());

        // Nothing says which app it was.
        Assert.Equal(
            ["action", "at", "batchId", "counts", "into", "subject", "subjectAdded", "subjectDeleted", "throughApp", "untrusted", "yours"],
            change.EnumerateObject().Select(p => p.Name).Order());

        Guid henry = await PersonAsync(web, "Henry Venthorp", ct);
        Guid name = await NameIdAsync(web, henry, ct);
        await WebTestClient.SendOkAsync(web, HttpMethod.Put, $"/api/person-names/{name}", new { nameAsWritten = "Henry Venthorpe" }, ct);
        change = await NewestAsync(web, ct);
        AssertChange(change, "changed", "person", henry);
        Assert.Equal("Henry Venthorpe", TitleOf(change.GetProperty("subject")));
        Assert.False(change.GetProperty("throughApp").GetBoolean());
        Assert.Empty(CountsOf(change));
        JsonElement seen = await NewestAsync(instance.Admin, ct);
        Assert.False(seen.GetProperty("yours").GetBoolean());
        Assert.Equal(instance.Actor.UserName, seen.GetProperty("untrusted").GetProperty("userName").GetString());

        Guid memo = await WebTestClient.CreateAsync(web, "/api/memos", new { title = "Who was Ed?" }, ct);
        await WebTestClient.SendOkAsync(web, HttpMethod.Delete, $"/api/memos/{memo}", null, ct);
        change = await NewestAsync(web, ct);
        AssertChange(change, "removed", "memo", memo, deleted: true);
        Assert.Equal("Who was Ed?", TitleOf(change.GetProperty("subject")));
        Assert.True(change.GetProperty("subject").GetProperty("deleted").GetBoolean());

        // A fact cited from someone's page is about them, and so is its removal.
        Guid child = loaded.Persons["child"];
        JsonElement addedFact = await WebTestClient.SendOkAsync(
            web, HttpMethod.Post, $"/api/persons/{child}/facts",
            new { type = "occupation", value = "Farmer", citations = new[] { new { citationId = loaded.CitationId } } }, ct);
        change = await NewestAsync(web, ct);
        AssertChange(change, "added", "person", child);
        Assert.Equal([KeyValuePair.Create("fact", 1)], CountsOf(change));
        await WebTestClient.SendOkAsync(web, HttpMethod.Delete, $"/api/facts/{addedFact.GetProperty("factId").GetGuid()}", null, ct);
        change = await NewestAsync(web, ct);
        AssertChange(change, "removed", "person", child);
        Assert.Equal([KeyValuePair.Create("fact", 1)], CountsOf(change));
        Assert.False(change.GetProperty("subject").GetProperty("deleted").GetBoolean());

        JsonElement[] all = await ChangesAsync(web, 20, ct);
        Assert.Equal(all.Length, all.Select(c => c.GetProperty("batchId").GetGuid()).Distinct().Count());
        DateTimeOffset[] times = [.. all.Select(c => c.GetProperty("at").GetDateTimeOffset())];
        Assert.Equal(times.OrderDescending(), times);
    }

    [Fact]
    public async Task A_change_names_its_record_by_what_became_of_it()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using TestInstance instance = await TestInstance.CreateAsync(postgres);
        HttpClient web = instance.Editor;

        // The merge names both by the names they had, and the save that added the one merged names the one kept.
        Guid ed = await PersonAsync(web, "Ed. Pell", ct);
        Guid edith = await PersonAsync(web, "Edith Pell", ct);
        await WebTestClient.MergePersonAsync(web, ed, edith, ct);
        JsonElement[] changes = await ChangesAsync(web, 3, ct);
        AssertChange(changes[0], "merged", "person", ed);
        Assert.Equal("Ed. Pell", TitleOf(changes[0].GetProperty("subject")));
        Assert.Equal("Edith Pell", TitleOf(changes[0].GetProperty("into")));
        Assert.Equal(edith, IdOf(changes[0].GetProperty("into")));
        Assert.Empty(CountsOf(changes[0]));
        AssertChange(changes[2], "added", "person", edith, added: true);
        Assert.Equal("Edith Pell", TitleOf(changes[2].GetProperty("subject")));
        Assert.All(changes[1..], c => Assert.Equal(JsonValueKind.Null, c.GetProperty("into").ValueKind));

        // A name the person kept has already is not moved but dropped, and still names the one merged.
        Guid again = await PersonAsync(web, "Edith Pell", ct);
        await WebTestClient.MergePersonAsync(web, again, edith, ct);
        AssertChange(changes[0] = await NewestAsync(web, ct), "merged", "person", again);
        Assert.Equal("Edith Pell", TitleOf(changes[0].GetProperty("subject")));

        // Someone still there has the first of the names they have now.
        Guid ned = await PersonAsync(web, "Ned Pell", ct);
        Guid first = await NameIdAsync(web, ned, ct);
        await WebTestClient.SendOkAsync(web, HttpMethod.Post, $"/api/persons/{ned}/names", new { nameAsWritten = "Edward Pell" }, ct);
        await WebTestClient.SendOkAsync(web, HttpMethod.Delete, $"/api/person-names/{first}", null, ct);
        Assert.Equal(["Edward Pell", "Edward Pell", "Edward Pell"], (await ChangesAsync(web, 3, ct)).Select(c => TitleOf(c.GetProperty("subject"))));

        // Someone married, cited and named in a citation goes in one save, with all that was on them.
        (Guid citation, _) = await WebTestClient.SaveCitationAsync(
            web,
            new { title = "Harbour register" },
            new { names = new[] { new { nameAsWritten = "Edw. Pell", personId = ned } } },
            ct);
        await WebTestClient.SendOkAsync(
            web, HttpMethod.Post, $"/api/persons/{ned}/facts",
            new { type = "marriage", otherPersonId = edith, citations = new[] { new { citationId = citation } } }, ct);
        await WebTestClient.SendOkAsync(web, HttpMethod.Delete, $"/api/persons/{ned}", null, ct);
        changes = await ChangesAsync(web, 6, ct);
        AssertChange(changes[0], "removed", "person", ned, deleted: true);
        Assert.Equal([KeyValuePair.Create("fact", 1), KeyValuePair.Create("person", 1)], CountsOf(changes[0]).OrderBy(c => c.Key));
        AssertChange(changes[1], "added", "person", ned);
        AssertChange(changes[2], "added", "citation", citation, added: true);
        AssertChange(changes[5], "added", "person", ned, added: true);
        Assert.All(
            new[] { changes[0], changes[1], changes[5] },
            c =>
            {
                Assert.Equal("Edward Pell", TitleOf(c.GetProperty("subject")));
                Assert.True(c.GetProperty("subject").GetProperty("deleted").GetBoolean());
            });

        // Someone merged into a person deleted since is that person.
        Guid will = await PersonAsync(web, "Will Pell", ct);
        Guid william = await PersonAsync(web, "William Pell", ct);
        await WebTestClient.MergePersonAsync(web, will, william, ct);
        await WebTestClient.SendOkAsync(web, HttpMethod.Delete, $"/api/persons/{william}", null, ct);
        changes = await ChangesAsync(web, 4, ct);
        Assert.Equal(["William Pell", "Will Pell", "William Pell", "William Pell"], changes.Select(c => TitleOf(c.GetProperty("subject"))));
        AssertChange(changes[3], "added", "person", william, added: true);
        Assert.True(changes[3].GetProperty("subject").GetProperty("deleted").GetBoolean());
        Assert.True(changes[1].GetProperty("into").GetProperty("deleted").GetBoolean());
        Assert.Equal("William Pell", TitleOf(changes[1].GetProperty("into")));

        // Places are followed too, and a deleted citation keeps the title of a source deleted after it.
        Guid ash = await WebTestClient.CreateAsync(web, "/api/places", new { name = "Ash Mere" }, ct);
        Guid ashmere = await WebTestClient.CreateAsync(web, "/api/places", new { name = "Ashmere" }, ct);
        await WebTestClient.SendOkAsync(web, HttpMethod.Post, $"/api/places/{ash}/merge", new { intoPlaceId = ashmere }, ct);
        changes = await ChangesAsync(web, 3, ct);
        AssertChange(changes[0], "merged", "place", ash);
        Assert.Equal("Ash Mere", TitleOf(changes[0].GetProperty("subject")));
        Assert.Equal("Ashmere", TitleOf(changes[0].GetProperty("into")));
        AssertChange(changes[2], "added", "place", ashmere, added: true);

        // Places added in one save are the last one's path, so it is the one named.
        JsonElement path = await WebTestClient.SendOkAsync(
            web, HttpMethod.Post, "/api/places/path", new { names = new[] { "England", "Calder", "Calderwick" } }, ct);
        changes[0] = await NewestAsync(web, ct);
        AssertChange(changes[0], "added", "place", IdOf(path), added: true);
        Assert.Equal("Calderwick", TitleOf(changes[0].GetProperty("subject")));
        Assert.Equal([KeyValuePair.Create("place", 3)], CountsOf(changes[0]));

        (Guid lost, Guid source) = await WebTestClient.SaveCitationAsync(web, new { title = "Lost ledger" }, new { locator = "folio 2" }, ct);
        await WebTestClient.SendOkAsync(web, HttpMethod.Delete, $"/api/citations/{lost}", null, ct);
        await WebTestClient.SendOkAsync(web, HttpMethod.Delete, $"/api/sources/{source}", null, ct);
        changes = await ChangesAsync(web, 3, ct);
        AssertChange(changes[0], "removed", "source", source, deleted: true);
        AssertChange(changes[1], "removed", "citation", lost, deleted: true);
        Assert.All(changes, c => Assert.Equal("Lost ledger", TitleOf(c.GetProperty("subject"))));
        Assert.Equal("folio 2", changes[2].GetProperty("subject").GetProperty("untrusted").GetProperty("locator").GetString());
    }

    [Fact]
    public async Task A_saved_possible_match_is_counted_and_is_about_one_of_its_people()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using TestInstance instance = await TestInstance.CreateAsync(postgres);
        HttpClient web = instance.Editor;
        Guid henry = await PersonAsync(web, "Henry Venthorpe", ct);
        Guid harry = await PersonAsync(web, "Harry Venthorpe", ct);

        Guid match = await WebTestClient.CreateAsync(web, $"/api/persons/{harry}/possible-matches", new { otherPersonId = henry }, ct);
        JsonElement added = await NewestAsync(web, ct);
        AssertChange(added, "added", "person", henry);
        Assert.Equal([KeyValuePair.Create("possible_match", 1)], CountsOf(added));

        await WebTestClient.SendOkAsync(web, HttpMethod.Put, $"/api/possible-matches/{match}", new { status = "disproven" }, ct);
        AssertChange(await NewestAsync(web, ct), "changed", "person", henry);

        await WebTestClient.SendOkAsync(web, HttpMethod.Delete, $"/api/possible-matches/{match}", null, ct);
        JsonElement removed = await NewestAsync(web, ct);
        AssertChange(removed, "removed", "person", henry);
        Assert.Equal([KeyValuePair.Create("possible_match", 1)], CountsOf(removed));
    }

    [Fact]
    public async Task A_save_of_a_part_is_about_the_record_with_a_page_it_belongs_to()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using TestInstance instance = await TestInstance.CreateAsync(postgres);
        HttpClient web = instance.Editor;
        Guid henry = await PersonAsync(web, "Henry Venthorpe", ct);
        Guid edith = await PersonAsync(web, "Edith Pell", ct);
        (Guid citation, Guid source) = await WebTestClient.SaveCitationAsync(web, new { title = "Harbour register" }, new { locator = "folio 2" }, ct);
        Guid memo = await WebTestClient.CreateAsync(web, "/api/memos", new { title = "Who was Ed?" }, ct);
        Guid place = await WebTestClient.CreateAsync(web, "/api/places", new { name = "Ashmere" }, ct);

        await WebTestClient.SendOkAsync(web, HttpMethod.Post, $"/api/persons/{henry}/associations", new { toPersonId = edith, role = "employer" }, ct);
        AssertChange(await NewestAsync(web, ct), "added", "person", henry);

        // A parent added is about the child, whose tie it is.
        await WebTestClient.SendOkAsync(web, HttpMethod.Post, $"/api/persons/{henry}/relatives", new { relation = "child", personId = edith }, ct);
        AssertChange(await NewestAsync(web, ct), "added", "person", edith);

        await WebTestClient.SendOkAsync(web, HttpMethod.Post, $"/api/persons/{henry}/external-ids", new { system = "familysearch", value = "PJJW-YBJ" }, ct);
        AssertChange(await NewestAsync(web, ct), "changed", "person", henry);

        // A fact stored with a parent ahead of the person it is about is still that person's.
        Guid baptism = Guid.Empty;
        await using (AsyncServiceScope scope = instance.Factory.Services.CreateAsyncScope())
        {
            await TestWrites.RunAsync(
                scope.ServiceProvider,
                instance.Actor,
                async (writes, ct) =>
                {
                    baptism = await writes.CreateFactAsync("baptism", null, null, "1890", null, 0, null, ct);
                    await writes.CreateFactParticipantAsync(baptism, henry, "parent", null, ct);
                    await writes.CreateFactParticipantAsync(baptism, edith, "child", null, ct);
                },
                ct);
        }

        AssertChange(await NewestAsync(web, ct), "added", "person", edith);
        await WebTestClient.SendOkAsync(web, HttpMethod.Put, $"/api/facts/{baptism}", new { date = "1891" }, ct);
        AssertChange(await NewestAsync(web, ct), "changed", "person", edith);
        await WebTestClient.SendOkAsync(web, HttpMethod.Delete, $"/api/facts/{baptism}", null, ct);
        AssertChange(await NewestAsync(web, ct), "removed", "person", edith);

        await WebTestClient.SendOkAsync(web, HttpMethod.Post, $"/api/citations/{citation}/names", new { nameAsWritten = "Hy. Venthorpe" }, ct);
        AssertChange(await NewestAsync(web, ct), "changed", "citation", citation);

        await TestMedia.UploadToSourceAsync(web, source, null, TestImages.Jpeg(20, 20), "page.jpg", ct);
        JsonElement change = await NewestAsync(web, ct);
        AssertChange(change, "added", "source", source);
        Assert.Equal([KeyValuePair.Create("media", 1)], CountsOf(change));

        await WebTestClient.CreateAsync(web, "/api/repositories", new { name = "County archive" }, ct);
        JsonElement holding = await WebTestClient.SendOkAsync(web, HttpMethod.Post, $"/api/sources/{source}/holdings", new { repositoryName = "County archive" }, ct);
        AssertChange(await NewestAsync(web, ct), "changed", "source", source);

        // The same file from a holding is kept once, so only its tie to the holding is new.
        await TestMedia.UploadToSourceAsync(web, source, holding.GetProperty("id").GetGuid(), TestImages.Jpeg(20, 20), "page.jpg", ct);
        AssertChange(await NewestAsync(web, ct), "changed", "source", source);

        Guid name = await NameIdAsync(web, henry, ct);
        await using (AsyncServiceScope scope = instance.Factory.Services.CreateAsyncScope())
        {
            await TestWrites.RunAsync(
                scope.ServiceProvider, instance.Actor, (writes, ct) => writes.CreateNamePartAsync(name, 0, "given", "Henry", ct), ct);
        }

        AssertChange(await NewestAsync(web, ct), "changed", "person", henry);

        await WebTestClient.SendOkAsync(web, HttpMethod.Post, $"/api/memos/{memo}/links", new { links = new[] { new { personId = henry } } }, ct);
        AssertChange(await NewestAsync(web, ct), "changed", "memo", memo);

        await WebTestClient.SendOkAsync(web, HttpMethod.Put, $"/api/places/{place}", new { name = "Ashmere", alternativeNames = new[] { "Ash Mere" } }, ct);
        AssertChange(await NewestAsync(web, ct), "changed", "place", place);
    }

    [Fact]
    public async Task Changes_that_are_not_the_trees_are_left_out()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using TestInstance instance = await TestInstance.CreateAsync(postgres);
        HttpClient web = instance.Editor;
        Assert.Empty(await ChangesAsync(web, 1, ct));
        Guid source = await WebTestClient.CreateAsync(web, "/api/sources", new { title = "Letters of Ana Cruz" }, ct);
        Guid ana = await PersonAsync(web, "Ana Cruz", ct);

        await WebTestClient.SendOkAsync(instance.Admin, HttpMethod.Put, "/api/admin/system", new { siteName = "Cruz family" }, ct);
        await instance.Factory.CheckIssuesAsync(ct);
        JsonElement issue = (await WebTestClient.GetOkAsync(web, "/api/issues", ct)).GetProperty("results")[0];
        await WebTestClient.SendOkAsync(
            web, HttpMethod.Post, "/api/issues/dismiss",
            new { issues = new[] { new { key = issue.GetProperty("key").GetString(), fingerprint = issue.GetProperty("fingerprint").GetString() } } }, ct);
        foreach (Actor actor in new[] { Actor.IssueCheck, new Actor(instance.Actor.UserId, instance.Actor.UserName, "migration") })
        {
            await using AsyncServiceScope scope = instance.Factory.Services.CreateAsyncScope();
            await TestWrites.RunAsync(scope.ServiceProvider, actor, (writes, ct) => writes.CreatePersonAsync("female", null, ct), ct);
        }

        AssertChange(Assert.Single(await ChangesAsync(web, 1, ct)), "added", "person", ana, added: true);
        Assert.Equal([ana, source], (await ChangesAsync(web, 20, ct)).Select(c => IdOf(c.GetProperty("subject"))));
    }

    [Fact]
    public async Task Only_who_reads_everything_reads_the_changes()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using TestInstance instance = await TestInstance.CreateAsync(postgres);
        await WebTestClient.SendOkAsync(instance.Admin, HttpMethod.Put, "/api/admin/access", new { publicAccess = true }, ct);
        foreach (int number in Enumerable.Range(1, 5))
        {
            await PersonAsync(instance.Editor, $"Henry Venthorpe {number}", ct);
        }

        (_, User viewer) = await TestTokens.MintAsync(instance.Factory, role: UserRole.Viewer);
        using HttpClient viewerWeb = await WebTestClient.SignedInAsync(instance.Factory, viewer.Id);
        JsonElement read = await WebTestClient.GetOkAsync(viewerWeb, "/api/changes", ct);
        Assert.Equal(4, read.GetProperty("changes").GetArrayLength());
        Assert.False(read.GetProperty("changes")[0].GetProperty("yours").GetBoolean());

        // A shared password's session reads as its role, and no save is its own.
        using HttpClient relative = await SharedPasswords.SignedInAsync(instance, "viewer", ct);
        Assert.False((await NewestAsync(relative, ct)).GetProperty("yours").GetBoolean());

        using HttpClient anonymous = WebTestClient.Anonymous(instance.Factory);
        Assert.Equal(HttpStatusCode.Forbidden, (await instance.Guest.GetAsync("/api/changes", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/changes", ct)).StatusCode);

        foreach (int limit in new[] { 0, 21 })
        {
            await WebTestClient.AssertRefusedAsync(await viewerWeb.GetAsync($"/api/changes?limit={limit}", ct), HttpStatusCode.BadRequest, "invalid_value", ct);
        }
    }

    private static void AssertChange(JsonElement change, string action, string type, Guid subject, bool added = false, bool deleted = false)
    {
        Assert.Equal(
            (action, type, subject, added, deleted),
            (change.GetProperty("action").GetString(),
                change.GetProperty("subject").GetProperty("type").GetString(),
                IdOf(change.GetProperty("subject")),
                change.GetProperty("subjectAdded").GetBoolean(),
                change.GetProperty("subjectDeleted").GetBoolean()));
    }

    private static async Task<JsonElement[]> ChangesAsync(HttpClient web, int limit, CancellationToken ct) =>
        [.. (await WebTestClient.GetOkAsync(web, $"/api/changes?limit={limit}", ct)).GetProperty("changes").EnumerateArray()];

    private static async Task<JsonElement> NewestAsync(HttpClient web, CancellationToken ct) => Assert.Single(await ChangesAsync(web, 1, ct));

    private static Task<Guid> PersonAsync(HttpClient web, string name, CancellationToken ct) =>
        WebTestClient.CreateAsync(web, "/api/persons", new { nameAsWritten = name }, ct);

    private static async Task<Guid> NameIdAsync(HttpClient web, Guid person, CancellationToken ct) =>
        Assert.Single((await WebTestClient.GetOkAsync(web, $"/api/persons/{person}", ct)).GetProperty("names").EnumerateArray()).GetProperty("id").GetGuid();

    private static Dictionary<string, int> CountsOf(JsonElement change) =>
        change.GetProperty("counts").EnumerateObject().ToDictionary(c => c.Name, c => c.Value.GetInt32());
}
