using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;

using Kapwa.Core;
using Kapwa.Core.Model;
using Kapwa.Core.Reads;
using Kapwa.Tests.Core;

using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Kapwa.Tests.Integration.Rest;

public class PersonMergeTests(PostgresFixture postgres)
{
    [Fact]
    public async Task A_merge_preview_says_what_differs_moves_is_combined_and_is_removed_and_writes_nothing()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User user) = await TestTokens.MintAsync(factory);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        Guid a = await PersonAsync(web, "Maria Santos", ct);
        Guid b = await PersonAsync(web, "Maria Santos", ct);
        Guid father = await PersonAsync(web, "Jose Santos", ct);
        Guid aBirth = await FactAsync(web, a, new { type = "birth", date = "1890" }, ct);
        await FactAsync(web, a, new { type = "baptism", date = "12 Mar 1890" }, ct);
        await FactAsync(web, a, new { type = "occupation", value = "Weaver" }, ct);
        Guid bBirth = await FactAsync(web, b, new { type = "birth", date = "1890-03-12" }, ct);
        await FactAsync(web, b, new { type = "baptism", date = "1890-03-12" }, ct);
        await RelativeAsync(web, a, new { relation = "parent", personId = father }, ct);
        await RelativeAsync(web, b, new { relation = "parent", personId = father }, ct);
        Guid association = await AssociationAsync(web, a, b, "friend", ct);
        Guid both = await CitationAsync(web, "no. 1", ct);
        await NameOnCitationAsync(web, both, "Maria", a, ct);
        await NameOnCitationAsync(web, both, "Maria S.", b, ct);
        Guid onlyA = await CitationAsync(web, "no. 2", ct);
        await NameOnCitationAsync(web, onlyA, "Maria", a, ct);
        int audited = (await TestAudit.EntriesAsync(factory, ct)).Count;

        JsonElement preview = await PreviewAsync(web, a, b, ct);

        Assert.Equal(a, preview.GetProperty("person").GetProperty("id").GetGuid());
        Assert.Equal(b, preview.GetProperty("into").GetProperty("id").GetGuid());
        Assert.False(string.IsNullOrEmpty(preview.GetProperty("fingerprint").GetString()));
        JsonElement difference = Assert.Single(preview.GetProperty("differences").GetProperty("facts").EnumerateArray());
        Assert.Equal("birth", difference.GetProperty("type").GetString());
        Assert.Equal(aBirth, difference.GetProperty("personFactId").GetGuid());
        Assert.Equal(bBirth, difference.GetProperty("intoFactId").GetGuid());
        Assert.Equal((1, 1, 0), Counts(preview.GetProperty("combined"), "facts", "relationships", "associations"));
        Assert.Equal((2, 0, 0), Counts(preview.GetProperty("moved"), "facts", "relationships", "associations"));
        JsonElement removed = preview.GetProperty("removed");
        Assert.Equal([association], Ids(removed, "associationIds"));
        Assert.Empty(Ids(removed, "relationshipIds"));
        Assert.Empty(Ids(removed, "factIds"));
        Assert.Equal([both], Ids(preview, "citationIdsNamingBoth"));
        Assert.Equal(audited, (await TestAudit.EntriesAsync(factory, ct)).Count);
    }

    [Fact]
    public async Task A_merge_preview_names_every_difference_and_counts_every_kind_that_moves()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User user) = await TestTokens.MintAsync(factory);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        Guid a = await PersonAsync(web, "Maria Cruz", ct, "female", "From the register.");
        Guid b = await PersonAsync(web, "Mario Santos", ct, "male", "From the census.");
        await SetPhotoAsync(factory, user, a, new string('a', 64), ct);
        await SetPhotoAsync(factory, user, b, new string('b', 64), ct);

        Guid disproven = (await RelativeAsync(web, a, new { relation = "child", personId = b, status = "disproven" }, ct)).GetProperty("relationshipId").GetGuid();
        Guid marriage = (await RelativeAsync(web, a, new { relation = "spouse", personId = b }, ct)).GetProperty("factId").GetGuid();
        Guid association = await AssociationAsync(web, b, a, "friend", ct);

        // A has a name, an external ID and a memo link that B has too, and one of each that B lacks.
        await OkAsync(web, $"/api/persons/{a}/names", new { nameAsWritten = "Mario Santos" }, ct);
        await OkAsync(web, $"/api/persons/{a}/external-ids", new { system = "familysearch", value = "AAAA-111" }, ct);
        await OkAsync(web, $"/api/persons/{a}/external-ids", new { system = "familysearch", value = "BBBB-222" }, ct);
        await OkAsync(web, $"/api/persons/{b}/external-ids", new { system = "familysearch", value = "AAAA-111" }, ct);
        await OkAsync(web, "/api/memos", new { title = "Both", links = new[] { new { personId = a }, new { personId = b } } }, ct);
        await OkAsync(web, "/api/memos", new { title = "One", links = new[] { new { personId = a } } }, ct);
        Guid child = await PersonAsync(web, "Ben Cruz", ct);
        await RelativeAsync(web, a, new { relation = "child", personId = child }, ct);
        Guid citation = await CitationAsync(web, "no. 1", ct);
        await NameOnCitationAsync(web, citation, "Maria", a, ct);
        await NameOnCitationAsync(web, citation, "Mrs. Cruz", a, ct);

        JsonElement preview = await PreviewAsync(web, a, b, ct);

        Assert.Equal((true, true, true, true), Flags(preview));
        JsonElement removed = preview.GetProperty("removed");
        Assert.Equal([disproven], Ids(removed, "relationshipIds"));
        Assert.Equal([marriage], Ids(removed, "factIds"));
        Assert.Equal([association], Ids(removed, "associationIds"));
        JsonElement moved = preview.GetProperty("moved");
        Assert.Equal((0, 1, 0), Counts(moved, "facts", "relationships", "associations"));
        Assert.Equal((1, 1, 1), Counts(moved, "names", "externalIds", "memos"));
        Assert.Equal(1, moved.GetProperty("citations").GetInt32());
        Assert.Equal((0, 0, 0), Counts(preview.GetProperty("combined"), "facts", "relationships", "associations"));

        // One sex, one photo, one name and one text of notes.
        Guid c = await PersonAsync(web, "Ana Reyes", ct, "female", "Same.");
        Guid d = await PersonAsync(web, "Ana Reyes", ct, "female", "Same.");
        await SetPhotoAsync(factory, user, c, new string('c', 64), ct);
        await SetPhotoAsync(factory, user, d, new string('c', 64), ct);
        Assert.Equal((false, false, false, false), Flags(await PreviewAsync(web, c, d, ct)));

        // Only the person merged has a photo and notes, and the one kept has no known sex.
        Guid e = await PersonAsync(web, "Luz Reyes", ct, "female", "Only here.");
        Guid f = await PersonAsync(web, "Luz Reyes", ct, "unknown");
        await SetPhotoAsync(factory, user, e, new string('d', 64), ct);
        Assert.Equal((false, false, false, false), Flags(await PreviewAsync(web, e, f, ct)));
    }

    [Fact]
    public async Task Only_an_editor_previews_a_merge_and_a_person_is_not_merged_into_themselves()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User editor) = await TestTokens.MintAsync(factory);
        (_, User viewer) = await TestTokens.MintAsync(factory, role: UserRole.Viewer);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, editor.Id);
        using HttpClient viewerWeb = await WebTestClient.SignedInAsync(factory, viewer.Id);
        Guid a = await PersonAsync(web, "Maria Santos", ct);
        Guid b = await PersonAsync(web, "Maria Santos", ct);

        Assert.Equal(HttpStatusCode.Forbidden, (await viewerWeb.GetAsync($"/api/persons/{a}/merge-preview?into={b}", ct)).StatusCode);
        await RefusedAsync(web, a, a, HttpStatusCode.BadRequest, "invalid_merge", ct);
        await RefusedAsync(web, a, Guid.NewGuid(), HttpStatusCode.NotFound, "record_not_found", ct);
        await RefusedAsync(web, Guid.NewGuid(), b, HttpStatusCode.NotFound, "record_not_found", ct);
    }

    [Fact]
    public async Task Merging_moves_everything_on_a_person_to_the_one_kept_in_one_batch()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User user) = await TestTokens.MintAsync(factory);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        object[] parts = [new { type = "given", value = "Maria" }, new { type = "surname", value = "Santos" }];
        Guid a = await WebTestClient.CreateAsync(web, "/api/persons", new { nameAsWritten = "Maria Santos", nameParts = parts }, ct);
        Guid b = await WebTestClient.CreateAsync(web, "/api/persons", new { nameAsWritten = "Maria Santos", nameParts = parts }, ct);
        await OkAsync(web, $"/api/persons/{a}/names", new { nameAsWritten = "Maria Santos", nameParts = parts, type = "married" }, ct);
        await OkAsync(web, $"/api/persons/{a}/external-ids", new { system = "familysearch", value = "AAAA-111" }, ct);
        await OkAsync(web, $"/api/persons/{a}/external-ids", new { system = "familysearch", value = "BBBB-222" }, ct);
        await OkAsync(web, $"/api/persons/{b}/external-ids", new { system = "familysearch", value = "AAAA-111" }, ct);
        Guid weaving = await FactAsync(web, a, new { type = "occupation", value = "Weaver" }, ct);
        Guid child = await PersonAsync(web, "Ben Santos", ct);
        Guid aFather = await PersonAsync(web, "Juan Santos", ct, "male");
        Guid bFather = await PersonAsync(web, "Jose Santos", ct, "male");
        await RelativeAsync(web, a, new { relation = "child", personId = child }, ct);
        await RelativeAsync(web, a, new { relation = "parent", personId = aFather }, ct);
        await RelativeAsync(web, b, new { relation = "parent", personId = bFather }, ct);
        Guid friend = await PersonAsync(web, "Ana Reyes", ct);
        Guid association = await AssociationAsync(web, a, friend, "friend", ct);
        Guid citation = await CitationAsync(web, "no. 1", ct);
        await NameOnCitationAsync(web, citation, "Maria", a, ct);
        Guid shared = await WebTestClient.CreateAsync(web, "/api/memos", new { title = "Both", links = new[] { new { personId = a }, new { personId = b } } }, ct);
        Guid own = await WebTestClient.CreateAsync(web, "/api/memos", new { title = "One", links = new[] { new { personId = a } } }, ct);
        HashSet<Guid> audited = [.. (await TestAudit.EntriesAsync(factory, ct)).Select(e => e.Id)];

        await MergeOkAsync(web, a, b, ct);

        JsonElement kept = await ReadAsync(web, b, ct);
        Assert.Equal(
            [(string?)null, "married"],
            kept.GetProperty("names").EnumerateArray().Select(n => n.GetProperty("type").GetString()));
        Assert.Equal(
            ["AAAA-111", "BBBB-222"],
            kept.GetProperty("externalIds").EnumerateArray().Select(e => e.GetProperty("untrusted").GetProperty("value").GetString()!).Order());
        Assert.Equal(weaving, Assert.Single(kept.GetProperty("facts").EnumerateArray()).GetProperty("id").GetGuid());
        Assert.Equal(
            new[] { aFather, bFather, child }.Order(),
            kept.GetProperty("relationships").EnumerateArray().Select(r => r.GetProperty("otherPerson").GetProperty("personId").GetGuid()).Order());
        JsonElement tie = Assert.Single(kept.GetProperty("associations").EnumerateArray());
        Assert.Equal(association, tie.GetProperty("associationId").GetGuid());
        Assert.Equal(friend, tie.GetProperty("otherPerson").GetProperty("personId").GetGuid());
        Assert.Equal(citation, Assert.Single(kept.GetProperty("namedIn").EnumerateArray()).GetProperty("citationId").GetGuid());
        foreach (Guid memoId in new[] { shared, own })
        {
            JsonElement memo = await WebTestClient.GetOkAsync(web, $"/api/memos/{memoId}", ct);
            Assert.Equal(b, Assert.Single(memo.GetProperty("people").EnumerateArray()).GetProperty("person").GetProperty("personId").GetGuid());
        }

        JsonElement pedigree = await WebTestClient.GetOkAsync(web, $"/api/persons/{b}/pedigree", ct);
        Assert.Equal(
            bFather,
            pedigree.GetProperty("slots").EnumerateArray().Single(s => s.GetProperty("number").GetInt64() == 2).GetProperty("personId").GetGuid());

        foreach (string url in new[] { "/api/persons/list", "/api/search?q=santos" })
        {
            Guid[] found = [.. (await WebTestClient.GetOkAsync(web, url, ct)).GetProperty("results").EnumerateArray().Select(r => r.GetProperty("id").GetGuid())];
            Assert.Contains(b, found);
            Assert.DoesNotContain(a, found);
        }

        List<AuditEntry> added = [.. (await TestAudit.EntriesAsync(factory, ct)).Where(e => !audited.Contains(e.Id))];
        Assert.Single(added.Select(e => e.BatchId).Distinct());
        Assert.Equal(AuditOperationType.Merge, Assert.Single(added, e => e.RecordId == a).OperationType);
    }

    [Fact]
    public async Task Merging_removes_the_ties_between_the_two_and_keeps_their_citations()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User user) = await TestTokens.MintAsync(factory);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        Guid a = await PersonAsync(web, "Maria Santos", ct);
        Guid b = await PersonAsync(web, "Maria Santos", ct);
        Guid husband = await PersonAsync(web, "Jose Cruz", ct);
        Guid citation = await CitationAsync(web, "no. 1", ct);
        object[] citations = [new { citationId = citation }];
        await RelativeAsync(web, a, new { relation = "child", personId = b, status = "disproven", citations }, ct);
        await FactAsync(web, a, new { type = "marriage", otherPersonId = b, citations }, ct);
        await WebTestClient.CreateAsync(web, $"/api/persons/{a}/associations", new { toPersonId = b, role = "friend", citations }, ct);
        Guid marriage = await FactAsync(web, a, new { type = "marriage", otherPersonId = husband }, ct);
        await OkAsync(web, "/api/memos", new { title = "Marriage", links = new[] { new { factId = marriage } } }, ct);
        Assert.Equal(3, (await WebTestClient.GetOkAsync(web, $"/api/citations/{citation}", ct)).GetProperty("cites").GetArrayLength());

        await MergeOkAsync(web, a, b, ct);

        JsonElement kept = await ReadAsync(web, b, ct);
        Assert.Empty(kept.GetProperty("relationships").EnumerateArray());
        Assert.Empty(kept.GetProperty("associations").EnumerateArray());
        Assert.Equal(marriage, Assert.Single(kept.GetProperty("facts").EnumerateArray()).GetProperty("id").GetGuid());
        Assert.Equal(husband, Assert.Single(kept.GetProperty("couples").EnumerateArray()).GetProperty("person").GetProperty("personId").GetGuid());
        Assert.Empty((await WebTestClient.GetOkAsync(web, $"/api/citations/{citation}", ct)).GetProperty("cites").EnumerateArray());
    }

    [Fact]
    public async Task A_merge_is_refused_when_either_person_changed_since_its_preview()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User user) = await TestTokens.MintAsync(factory);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        Guid a = await PersonAsync(web, "Maria Santos", ct);
        Guid b = await PersonAsync(web, "Maria Santos", ct);
        Guid father = await PersonAsync(web, "Juan Santos", ct);
        Guid relationship = (await RelativeAsync(web, a, new { relation = "parent", personId = father }, ct)).GetProperty("relationshipId").GetGuid();
        Guid aWife = await PersonAsync(web, "Ana Reyes", ct);
        Guid bWife = await PersonAsync(web, "Ana Reyes", ct);
        await FactAsync(web, a, new { type = "marriage", otherPersonId = aWife }, ct);
        await FactAsync(web, b, new { type = "marriage", otherPersonId = bWife }, ct);
        Guid association = await AssociationAsync(web, a, b, "friend", ct);
        Guid citation = await CitationAsync(web, "no. 1", ct);

        Func<Task>[] changes =
        [
            () => FactAsync(web, b, new { type = "occupation", value = "Weaver" }, ct),
            async () =>
            {
                HttpResponseMessage changed = await WebTestClient.SendJsonAsync(
                    web, HttpMethod.Put, $"/api/relationships/{relationship}", new { relationshipType = "birth", notes = "Checked." }, ct);
                Assert.Equal(HttpStatusCode.NoContent, changed.StatusCode);
            },
            () => MergeOkAsync(web, aWife, bWife, ct),
            // A citation of a tie changes none of the tie's own rows, and the tie would be removed with it.
            () => CiteAssociationAsync(factory, user, citation, association, ct),
        ];
        foreach (Func<Task> change in changes)
        {
            string fingerprint = await FingerprintAsync(web, a, b, ct);
            await change();
            int audited = (await TestAudit.EntriesAsync(factory, ct)).Count;

            await MergeRefusedAsync(web, a, b, fingerprint, HttpStatusCode.BadRequest, "merge_changed", ct);

            Assert.Equal(audited, (await TestAudit.EntriesAsync(factory, ct)).Count);
        }

        await MergeOkAsync(web, a, b, ct);

        Guid c = await PersonAsync(web, "Luz Reyes", ct);
        Guid d = await PersonAsync(web, "Luz Reyes", ct);
        string deleted = await FingerprintAsync(web, c, d, ct);
        Assert.Equal(HttpStatusCode.NoContent, (await WebTestClient.SendJsonAsync(web, HttpMethod.Delete, $"/api/persons/{d}", null, ct)).StatusCode);
        await MergeRefusedAsync(web, c, d, deleted, HttpStatusCode.NotFound, "record_not_found", ct);

        Guid e = await PersonAsync(web, "Rosa Cruz", ct);
        Guid f = await PersonAsync(web, "Rosa Cruz", ct);
        Guid g = await PersonAsync(web, "Rosa Cruz", ct);
        string merged = await FingerprintAsync(web, e, f, ct);
        await MergeOkAsync(web, f, g, ct);
        string message = await MergeRefusedAsync(web, e, f, merged, HttpStatusCode.BadRequest, "person_merged", ct);
        Assert.Contains(g.ToString(), message);
    }

    [Fact]
    public async Task Only_an_editor_merges_and_a_person_is_not_merged_into_themselves()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User editor) = await TestTokens.MintAsync(factory);
        (_, User viewer) = await TestTokens.MintAsync(factory, role: UserRole.Viewer);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, editor.Id);
        using HttpClient viewerWeb = await WebTestClient.SignedInAsync(factory, viewer.Id);
        Guid a = await PersonAsync(web, "Maria Santos", ct);
        Guid b = await PersonAsync(web, "Maria Santos", ct);
        string fingerprint = await FingerprintAsync(web, a, b, ct);
        int audited = (await TestAudit.EntriesAsync(factory, ct)).Count;

        Assert.Equal(HttpStatusCode.Forbidden, (await MergeAsync(viewerWeb, a, b, fingerprint, ct)).StatusCode);
        await MergeRefusedAsync(web, a, a, fingerprint, HttpStatusCode.BadRequest, "invalid_merge", ct);
        Assert.Equal(audited, (await TestAudit.EntriesAsync(factory, ct)).Count);

        Assert.Equal(HttpStatusCode.NoContent, (await MergeAsync(web, a, b, fingerprint, ct)).StatusCode);
    }

    [Fact]
    public async Task Exact_repeats_become_one_with_the_citations_and_notes_of_both()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User user) = await TestTokens.MintAsync(factory);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        Guid a = await PersonAsync(web, "Maria Santos", ct);
        Guid b = await PersonAsync(web, "Maria Santos", ct);
        Guid father = await PersonAsync(web, "Jose Santos", ct);
        Guid friend = await PersonAsync(web, "Ana Reyes", ct);
        Guid[] citations = new Guid[7];
        for (int i = 0; i < citations.Length; i++)
        {
            citations[i] = await CitationAsync(web, $"no. {i}", ct);
        }

        object[] Citing(params int[] numbers) => [.. numbers.Select(i => new { citationId = citations[i] })];
        Guid aBaptism = await FactAsync(web, a, new { type = "baptism", date = "12 Mar 1890", notes = "A's", citations = Citing(0, 6) }, ct);
        Guid bBaptism = await FactAsync(web, b, new { type = "baptism", date = "1890-03-12", notes = "B's", citations = Citing(1, 6) }, ct);
        await RelativeAsync(web, a, new { relation = "parent", personId = father, notes = "A's", citations = Citing(2) }, ct);
        Guid bRelationship = (await RelativeAsync(web, b, new { relation = "parent", personId = father, notes = "B's", citations = Citing(3) }, ct))
            .GetProperty("relationshipId").GetGuid();
        await WebTestClient.CreateAsync(web, $"/api/persons/{a}/associations", new { toPersonId = friend, role = "friend", notes = "A's", citations = Citing(4) }, ct);
        Guid bAssociation = await WebTestClient.CreateAsync(
            web, $"/api/persons/{b}/associations", new { toPersonId = friend, role = "friend", notes = "B's", citations = Citing(5) }, ct);
        Guid memo = await WebTestClient.CreateAsync(web, "/api/memos", new { title = "Baptism", links = new[] { new { factId = aBaptism } } }, ct);

        await MergeOkAsync(web, a, b, ct);

        JsonElement kept = await ReadAsync(web, b, ct);
        static void IsKept(JsonElement row, string id, Guid expected, params Guid[] cited)
        {
            Assert.Equal(expected, row.GetProperty(id).GetGuid());
            Assert.Equal("B's\n\nA's", row.GetProperty("untrusted").GetProperty("notes").GetString());
            Assert.Equal(cited.Order(), row.GetProperty("citations").EnumerateArray().Select(c => c.GetProperty("citationId").GetGuid()).Order());
        }

        IsKept(Assert.Single(kept.GetProperty("facts").EnumerateArray()), "id", bBaptism, citations[0], citations[1], citations[6]);
        IsKept(Assert.Single(kept.GetProperty("relationships").EnumerateArray()), "id", bRelationship, citations[2], citations[3]);
        IsKept(Assert.Single(kept.GetProperty("associations").EnumerateArray()), "associationId", bAssociation, citations[4], citations[5]);
        JsonElement read = await WebTestClient.GetOkAsync(web, $"/api/memos/{memo}", ct);
        Assert.Equal(bBaptism, Assert.Single(read.GetProperty("facts").EnumerateArray()).GetProperty("factId").GetGuid());
    }

    [Fact]
    public async Task Services_that_differ_in_force_unit_or_rank_stay_apart_and_the_same_service_becomes_one()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User user) = await TestTokens.MintAsync(factory);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        Guid a = await PersonAsync(web, "Jose Santos", ct);
        Guid b = await PersonAsync(web, "Jose Santos", ct);
        Task<Guid> ServiceAsync(Guid person, string force, string unit, string rank, string? notes = null) =>
            FactAsync(web, person, new { type = "military_service", militaryForce = force, unit, rank, notes }, ct);

        // No date and no place, so only the three fields can tell the services apart. Each near miss is made before the true match.
        await ServiceAsync(a, "F2", "U", "Private");
        await ServiceAsync(a, "F", "U2", "Private");
        await ServiceAsync(a, "F", "U", "Sergeant");
        await ServiceAsync(a, "F", "U", "Private", "A's");
        await ServiceAsync(b, "F", "U", "Private", "B's");
        await ServiceAsync(b, "F", "U", "Corporal");

        await MergeOkAsync(web, a, b, ct);

        JsonElement[] services = [.. (await ReadAsync(web, b, ct)).GetProperty("facts").EnumerateArray()];
        Assert.Equal(
            [("F", "U", "Corporal"), ("F", "U", "Private"), ("F", "U", "Sergeant"), ("F", "U2", "Private"), ("F2", "U", "Private")],
            services.Select(f => (TestReads.UntrustedText(f, "militaryForce"), TestReads.UntrustedText(f, "unit"), TestReads.UntrustedText(f, "rank"))).Order());
        JsonElement both = services.Single(f => TestReads.UntrustedText(f, "militaryForce") == "F" && TestReads.UntrustedText(f, "unit") == "U" && TestReads.UntrustedText(f, "rank") == "Private");
        Assert.Equal("B's\n\nA's", TestReads.UntrustedText(both, "notes"));
    }

    [Fact]
    public async Task Services_that_differ_only_by_a_blank_rank_become_one()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User user) = await TestTokens.MintAsync(factory);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        Guid a = await PersonAsync(web, "Jose Santos", ct);
        Guid b = await PersonAsync(web, "Jose Santos", ct);
        await FactAsync(web, a, new { type = "military_service", unit = "Squadron 203", rank = " " }, ct);
        await FactAsync(web, b, new { type = "military_service", unit = "Squadron 203" }, ct);

        await MergeOkAsync(web, a, b, ct);

        JsonElement service = Assert.Single((await ReadAsync(web, b, ct)).GetProperty("facts").EnumerateArray());
        Assert.Equal("Squadron 203", service.GetProperty("untrusted").GetProperty("unit").GetString());
    }

    [Fact]
    public async Task Anything_less_than_an_exact_repeat_stays()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User user) = await TestTokens.MintAsync(factory);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        Guid a = await PersonAsync(web, "Maria Santos", ct);
        Guid b = await PersonAsync(web, "Maria Santos", ct);
        Guid father = await PersonAsync(web, "Jose Santos", ct);
        Guid mother = await PersonAsync(web, "Rosa Santos", ct);
        Guid friend = await PersonAsync(web, "Ana Reyes", ct);
        Guid here = await WebTestClient.CreateAsync(web, "/api/places", new { name = "Cebu" }, ct);
        Guid there = await WebTestClient.CreateAsync(web, "/api/places", new { name = "Manila" }, ct);
        await FactAsync(web, a, new { type = "birth", date = "1890" }, ct);
        await FactAsync(web, b, new { type = "birth", date = "abt 1890" }, ct);
        await FactAsync(web, a, new { type = "baptism", date = "bef 1890" }, ct);
        await FactAsync(web, b, new { type = "baptism", date = "bef Dec 1890" }, ct);
        await FactAsync(web, a, new { type = "death", date = "aft 1950" }, ct);
        await FactAsync(web, b, new { type = "death", date = "aft Jan 1950" }, ct);
        await FactAsync(web, a, new { type = "occupation", value = "Baker" }, ct);
        await FactAsync(web, b, new { type = "occupation", value = "Miller" }, ct);
        await FactAsync(web, a, new { type = "residence", placeId = here }, ct);
        await FactAsync(web, b, new { type = "residence", placeId = there }, ct);
        await FactAsync(web, a, new { type = "residence", date = "1900" }, ct);
        await FactAsync(web, b, new { type = "residence", date = "1900" }, ct);
        await FactAsync(web, b, new { type = "residence", date = "1900" }, ct);
        await FactAsync(web, a, new { type = "burial", notes = new string('a', 40_000) }, ct);
        await FactAsync(web, b, new { type = "burial", notes = new string('b', 40_000) }, ct);
        await RelativeAsync(web, a, new { relation = "parent", personId = father }, ct);
        await RelativeAsync(web, b, new { relation = "parent", personId = father, relationshipType = "adopted" }, ct);
        await RelativeAsync(web, a, new { relation = "parent", personId = mother, status = "disproven" }, ct);
        await RelativeAsync(web, b, new { relation = "parent", personId = mother }, ct);
        await AssociationAsync(web, a, friend, "friend", ct);
        await AssociationAsync(web, friend, b, "friend", ct);

        await MergeOkAsync(web, a, b, ct);

        JsonElement kept = await ReadAsync(web, b, ct);
        Assert.Equal(
            [("baptism", 2), ("birth", 2), ("burial", 2), ("death", 2), ("occupation", 2), ("residence", 4)],
            kept.GetProperty("facts").EnumerateArray()
                .GroupBy(f => f.GetProperty("type").GetString()!)
                .Select(g => (g.Key, g.Count()))
                .OrderBy(g => g.Key, StringComparer.Ordinal));
        Assert.Equal(4, kept.GetProperty("relationships").GetArrayLength());
        Assert.Equal(2, kept.GetProperty("associations").GetArrayLength());
    }

    [Fact]
    public async Task A_merge_keeps_the_values_chosen_and_the_others_as_alternatives()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User user) = await TestTokens.MintAsync(factory);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);
        TwoWhoDiffer two = await TwoWhoDifferAsync(web, ct);

        await MergeOkAsync(web, two.A, two.B, ct, new { sex = "person", photo = "person", name = "person", notes = "person", personFactTypes = new[] { "birth" } });

        JsonElement kept = await ReadAsync(web, two.B, ct);
        Assert.Equal("female", kept.GetProperty("sex").GetString());
        Assert.Equal(two.APhoto, PhotoKey(kept));
        Assert.Equal("A's notes", kept.GetProperty("untrusted").GetProperty("notes").GetString());
        Assert.Equal(["Maria Cruz", "Mario Santos"], Names(kept));
        Assert.Equal([two.ABirth, two.BBirth], FactIds(kept, "birth"));
    }

    [Fact]
    public async Task A_merge_prefers_the_confirmation_chosen()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User user) = await TestTokens.MintAsync(factory);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        Guid a = await PersonAsync(web, "Maria Cruz", ct);
        Guid b = await PersonAsync(web, "Maria Cruz", ct);
        Guid aConfirmation = await FactAsync(web, a, new { type = "confirmation", date = "1899-05-02" }, ct);
        Guid bConfirmation = await FactAsync(web, b, new { type = "confirmation", date = "1901-06-09" }, ct);

        JsonElement difference = Assert.Single(
            (await PreviewAsync(web, a, b, ct)).GetProperty("differences").GetProperty("facts").EnumerateArray());
        Assert.Equal("confirmation", difference.GetProperty("type").GetString());
        Assert.Equal(aConfirmation, difference.GetProperty("personFactId").GetGuid());
        Assert.Equal(bConfirmation, difference.GetProperty("intoFactId").GetGuid());

        await MergeOkAsync(web, a, b, ct, new { personFactTypes = new[] { "confirmation" } });

        JsonElement kept = await ReadAsync(web, b, ct);
        Assert.Equal([aConfirmation, bConfirmation], FactIds(kept, "confirmation"));
        Assert.Equal(
            ["1899-05-02", "1901-06-09"],
            kept.GetProperty("facts").EnumerateArray().Select(f => f.GetProperty("date").GetProperty("normalized").GetString()));
    }

    [Fact]
    public async Task A_merge_with_no_choices_keeps_the_kept_persons_values_and_joins_the_notes()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User user) = await TestTokens.MintAsync(factory);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);
        TwoWhoDiffer two = await TwoWhoDifferAsync(web, ct);

        await MergeOkAsync(web, two.A, two.B, ct);

        JsonElement kept = await ReadAsync(web, two.B, ct);
        Assert.Equal("male", kept.GetProperty("sex").GetString());
        Assert.Equal(two.BPhoto, PhotoKey(kept));
        Assert.Equal("B's notes\n\nA's notes", kept.GetProperty("untrusted").GetProperty("notes").GetString());
        Assert.Equal(["Mario Santos", "Maria Cruz"], Names(kept));
        Assert.Equal([two.BBirth, two.ABirth], FactIds(kept, "birth"));
    }

    [Fact]
    public async Task A_choice_that_was_combined_puts_the_kept_persons_own_row_first()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User user) = await TestTokens.MintAsync(factory);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        Guid a = await PersonAsync(web, "Maria Cruz", ct);
        Guid b = await PersonAsync(web, "Mary Cruz", ct);
        await OkAsync(web, $"/api/persons/{b}/names", new { nameAsWritten = "Maria Cruz" }, ct);
        await FactAsync(web, a, new { type = "birth", date = "1890" }, ct);
        Guid first = await FactAsync(web, b, new { type = "birth", date = "1891" }, ct);
        Guid second = await FactAsync(web, b, new { type = "birth", date = "1890" }, ct);
        Guid[] names = [.. (await ReadAsync(web, b, ct)).GetProperty("names").EnumerateArray().Select(n => n.GetProperty("id").GetGuid())];

        await MergeOkAsync(web, a, b, ct, new { name = "person", personFactTypes = new[] { "birth" } });

        JsonElement kept = await ReadAsync(web, b, ct);
        Assert.Equal([names[1], names[0]], kept.GetProperty("names").EnumerateArray().Select(n => n.GetProperty("id").GetGuid()));
        Assert.Equal([second, first], FactIds(kept, "birth"));
    }

    [Fact]
    public async Task What_only_one_of_the_two_has_is_kept_without_a_choice()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User user) = await TestTokens.MintAsync(factory);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        Guid a = await PersonAsync(web, "Maria Cruz", ct, "female", "Only here.");
        Guid b = await PersonAsync(web, "Maria Cruz", ct, "unknown");
        string photo = await UploadPhotoAsync(web, a, 512, ct);
        Guid birth = await FactAsync(web, a, new { type = "birth", date = "1890" }, ct);

        await MergeOkAsync(web, a, b, ct);

        JsonElement kept = await ReadAsync(web, b, ct);
        Assert.Equal("female", kept.GetProperty("sex").GetString());
        Assert.Equal(photo, PhotoKey(kept));
        Assert.Equal((0.1, 0.5), (kept.GetProperty("photo").GetProperty("frame").GetProperty("left").GetDouble(), kept.GetProperty("photo").GetProperty("frame").GetProperty("height").GetDouble()));
        Assert.Equal("Only here.", kept.GetProperty("untrusted").GetProperty("notes").GetString());
        Assert.Equal([birth], FactIds(kept, "birth"));
    }

    [Fact]
    public async Task A_choice_that_is_not_one_is_refused()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User user) = await TestTokens.MintAsync(factory);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        Guid a = await PersonAsync(web, "Maria Cruz", ct, "female", new string('a', 40_000));
        Guid b = await PersonAsync(web, "Maria Cruz", ct, "female", new string('b', 40_000));
        await FactAsync(web, b, new { type = "birth", date = "1890" }, ct);
        string fingerprint = await FingerprintAsync(web, a, b, ct);
        int audited = (await TestAudit.EntriesAsync(factory, ct)).Count;

        await MergeRefusedAsync(web, a, b, fingerprint, HttpStatusCode.BadRequest, "invalid_value", ct, new { sex = "both", notes = "into" });
        await MergeRefusedAsync(web, a, b, fingerprint, HttpStatusCode.BadRequest, "invalid_value", ct, new { notes = "into", personFactTypes = new[] { "birth" } });
        await MergeRefusedAsync(web, a, b, fingerprint, HttpStatusCode.BadRequest, "invalid_text", ct);

        Assert.Equal(audited, (await TestAudit.EntriesAsync(factory, ct)).Count);
    }

    [Fact]
    public async Task Reading_a_merged_person_answers_with_the_person_kept()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User user) = await TestTokens.MintAsync(factory);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        Guid a = await PersonAsync(web, "Maria Santos", ct);
        Guid b = await PersonAsync(web, "Maria Santos", ct);
        Guid c = await PersonAsync(web, "Maria Santos", ct);
        await MergeOkAsync(web, a, b, ct);
        await MergeOkAsync(web, b, c, ct);

        foreach (string read in new[] { "", "/pedigree?generations=2", "/descendants", "/tree-siblings" })
        {
            HttpResponseMessage redirect = await web.GetAsync($"/api/persons/{a}{read}", ct);
            Assert.Equal(HttpStatusCode.Redirect, redirect.StatusCode);
            Assert.Equal($"/api/persons/{c}{read}", redirect.Headers.Location?.OriginalString);
            await WebTestClient.GetOkAsync(web, redirect.Headers.Location!.OriginalString, ct);

            HttpResponseMessage unknown = await web.GetAsync($"/api/persons/{Guid.NewGuid()}{read}", ct);
            Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
            Assert.Equal("person_not_found", (await unknown.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
        }
    }

    [Fact]
    public async Task A_write_that_names_a_merged_person_is_refused_with_the_person_kept()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User user) = await TestTokens.MintAsync(factory);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        Guid a = await PersonAsync(web, "Maria Santos", ct);
        Guid b = await PersonAsync(web, "Maria Santos", ct);
        Guid c = await PersonAsync(web, "Maria Santos", ct);
        Guid other = await PersonAsync(web, "Jose Cruz", ct);
        Guid citation = await CitationAsync(web, "no. 1", ct);
        Guid image = await TestMedia.UploadToCitationAsync(web, citation, TestImages.Png(), ct);
        Guid name = (await OkAsync(web, $"/api/citations/{citation}/names", new { nameAsWritten = "Maria" }, ct)).GetProperty("id").GetGuid();
        await MergeOkAsync(web, a, b, ct);
        await MergeOkAsync(web, b, c, ct);
        int audited = (await TestAudit.EntriesAsync(factory, ct)).Count;

        async Task Refused(HttpResponseMessage response)
        {
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            JsonElement refusal = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
            Assert.Equal("person_merged", refusal.GetProperty("code").GetString());
            string message = refusal.GetProperty("message").GetString()!;
            Assert.Contains(c.ToString(), message);
            Assert.DoesNotContain(b.ToString(), message);
        }

        async Task Write(HttpMethod method, string url, object? body) =>
            await Refused(await WebTestClient.SendJsonAsync(web, method, url, body, ct));

        await Write(HttpMethod.Put, $"/api/persons/{a}", new { sex = "female" });
        await Write(HttpMethod.Put, $"/api/persons/{a}/name-order", new { nameIds = new[] { Guid.NewGuid() } });
        await Write(HttpMethod.Put, $"/api/persons/{a}/fact-order", new { factIds = new[] { Guid.NewGuid() } });
        await Write(HttpMethod.Post, $"/api/persons/{a}/facts", new { type = "birth" });
        await Write(HttpMethod.Post, $"/api/persons/{other}/facts", new { type = "marriage", otherPersonId = a });
        await Write(HttpMethod.Post, $"/api/persons/{a}/relatives", new { relation = "parent", personId = other });
        await Write(HttpMethod.Post, $"/api/persons/{other}/relatives", new { relation = "parent", personId = a });
        await Refused(await TestMedia.PhotoFormAsync(web, a, TestImages.Jpeg(64, 64), null, image, (0.1, 0.2, 0.375, 0.5), ct));
        await Write(HttpMethod.Delete, $"/api/persons/{a}/photo", null);
        await Write(HttpMethod.Delete, $"/api/persons/{a}", null);
        await Write(HttpMethod.Put, $"/api/citation-names/{name}/person", new { personId = a });
        Assert.Equal(audited, (await TestAudit.EntriesAsync(factory, ct)).Count);
    }

    private sealed record TwoWhoDiffer(Guid A, Guid B, string APhoto, string BPhoto, Guid ABirth, Guid BBirth);

    // Two people who differ in everything a merge takes a choice for, the one merged created first.
    private static async Task<TwoWhoDiffer> TwoWhoDifferAsync(HttpClient web, CancellationToken ct)
    {
        Guid a = await PersonAsync(web, "Maria Cruz", ct, "female", "A's notes");
        Guid aBirth = await FactAsync(web, a, new { type = "birth", date = "1890" }, ct);
        string aPhoto = await UploadPhotoAsync(web, a, 512, ct);
        Guid b = await PersonAsync(web, "Mario Santos", ct, "male", "B's notes");
        Guid bBirth = await FactAsync(web, b, new { type = "birth", date = "1891" }, ct);
        string bPhoto = await UploadPhotoAsync(web, b, 256, ct);
        return new TwoWhoDiffer(a, b, aPhoto, bPhoto, aBirth, bBirth);
    }

    // Saves a square photo of the given side as the person's, taken from a new citation image, and gives its key.
    private static async Task<string> UploadPhotoAsync(HttpClient web, Guid personId, int side, CancellationToken ct)
    {
        Guid citation = await CitationAsync(web, $"photo {side}", ct);
        Guid image = await TestMedia.UploadToCitationAsync(web, citation, TestImages.Png(), ct);
        byte[] photo = TestImages.Jpeg(side, side);
        HttpResponseMessage saved = await TestMedia.PhotoFormAsync(web, personId, photo, null, image, (0.1, 0.2, 0.375, 0.5), ct);
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        return Convert.ToHexStringLower(SHA256.HashData(photo));
    }

    private static string? PhotoKey(JsonElement person) => person.GetProperty("photo").GetProperty("key").GetString();

    private static string[] Names(JsonElement person) =>
        [.. person.GetProperty("names").EnumerateArray().Select(n => n.GetProperty("untrusted").GetProperty("nameAsWritten").GetString()!)];

    // The IDs of the person's facts of one type, the preferred one first.
    private static Guid[] FactIds(JsonElement person, string type) =>
    [
        .. person.GetProperty("facts").EnumerateArray()
            .Where(f => f.GetProperty("type").GetString() == type)
            .OrderBy(f => f.GetProperty("order").GetInt32())
            .ThenBy(f => f.GetProperty("id").GetGuid())
            .Select(f => f.GetProperty("id").GetGuid()),
    ];

    private static Task<HttpResponseMessage> MergeAsync(
        HttpClient web, Guid personId, Guid into, string fingerprint, CancellationToken ct, object? choices = null) =>
        WebTestClient.SendJsonAsync(web, HttpMethod.Post, $"/api/persons/{personId}/merge", new { intoPersonId = into, fingerprint, choices }, ct);

    // Merges with the fingerprint of a preview taken now.
    private static async Task MergeOkAsync(HttpClient web, Guid personId, Guid into, CancellationToken ct, object? choices = null)
    {
        HttpResponseMessage response = await MergeAsync(web, personId, into, await FingerprintAsync(web, personId, into, ct), ct, choices);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    // Answers the refusal's message.
    private static async Task<string> MergeRefusedAsync(
        HttpClient web, Guid personId, Guid into, string fingerprint, HttpStatusCode status, string code, CancellationToken ct, object? choices = null)
    {
        HttpResponseMessage response = await MergeAsync(web, personId, into, fingerprint, ct, choices);
        Assert.Equal(status, response.StatusCode);
        JsonElement refusal = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        Assert.Equal(code, refusal.GetProperty("code").GetString());
        return refusal.GetProperty("message").GetString()!;
    }

    private static async Task<string> FingerprintAsync(HttpClient web, Guid personId, Guid into, CancellationToken ct) =>
        (await PreviewAsync(web, personId, into, ct)).GetProperty("fingerprint").GetString()!;

    private static Task<JsonElement> ReadAsync(HttpClient web, Guid personId, CancellationToken ct) =>
        WebTestClient.GetOkAsync(web, $"/api/persons/{personId}", ct);

    private static async Task CiteAssociationAsync(KapwaApiFactory factory, User user, Guid citationId, Guid associationId, CancellationToken ct)
    {
        await using AsyncServiceScope scope = factory.Services.CreateAsyncScope();
        Actor actor = await TestActors.ForUserAsync(scope.ServiceProvider, user.UserName!, ct);
        await TestWrites.RunAsync(
            scope.ServiceProvider,
            actor,
            (writes, token) => writes.CreateCitationLinkAsync(citationId, 0, null, null, associationId, false, token),
            ct);
    }

    private static async Task RefusedAsync(HttpClient web, Guid personId, Guid into, HttpStatusCode status, string code, CancellationToken ct)
    {
        HttpResponseMessage response = await web.GetAsync($"/api/persons/{personId}/merge-preview?into={into}", ct);
        Assert.Equal(status, response.StatusCode);
        Assert.Equal(code, (await response.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
    }

    private static Task<JsonElement> PreviewAsync(HttpClient web, Guid personId, Guid into, CancellationToken ct) =>
        WebTestClient.GetOkAsync(web, $"/api/persons/{personId}/merge-preview?into={into}", ct);

    private static (bool Sex, bool Photo, bool Name, bool Notes) Flags(JsonElement preview)
    {
        JsonElement differences = preview.GetProperty("differences");
        return (
            differences.GetProperty("sex").GetBoolean(),
            differences.GetProperty("photo").GetBoolean(),
            differences.GetProperty("name").GetBoolean(),
            differences.GetProperty("notes").GetBoolean());
    }

    private static (int, int, int) Counts(JsonElement counts, string first, string second, string third) =>
        (counts.GetProperty(first).GetInt32(), counts.GetProperty(second).GetInt32(), counts.GetProperty(third).GetInt32());

    private static Guid[] Ids(JsonElement element, string property) =>
        [.. element.GetProperty(property).EnumerateArray().Select(i => i.GetGuid())];

    private static async Task<JsonElement> OkAsync(HttpClient web, string url, object body, CancellationToken ct)
    {
        HttpResponseMessage response = await WebTestClient.SendJsonAsync(web, HttpMethod.Post, url, body, ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>(ct);
    }

    private static Task<Guid> PersonAsync(HttpClient web, string name, CancellationToken ct, string? sex = null, string? notes = null) =>
        WebTestClient.CreateAsync(web, "/api/persons", new { nameAsWritten = name, sex, notes }, ct);

    private static async Task<Guid> FactAsync(HttpClient web, Guid personId, object fact, CancellationToken ct) =>
        (await OkAsync(web, $"/api/persons/{personId}/facts", fact, ct)).GetProperty("factId").GetGuid();

    private static Task<JsonElement> RelativeAsync(HttpClient web, Guid personId, object relative, CancellationToken ct) =>
        OkAsync(web, $"/api/persons/{personId}/relatives", relative, ct);

    private static Task<Guid> AssociationAsync(HttpClient web, Guid from, Guid to, string role, CancellationToken ct) =>
        WebTestClient.CreateAsync(web, $"/api/persons/{from}/associations", new { toPersonId = to, role }, ct);

    private static async Task<Guid> CitationAsync(HttpClient web, string locator, CancellationToken ct) =>
        (await WebTestClient.SaveCitationAsync(web, new { title = $"Register {locator}" }, new { locator }, ct)).Id;

    // Adds a name to a citation and links it to a person.
    private static async Task NameOnCitationAsync(HttpClient web, Guid citationId, string name, Guid personId, CancellationToken ct)
    {
        Guid nameId = (await OkAsync(web, $"/api/citations/{citationId}/names", new { nameAsWritten = name }, ct)).GetProperty("id").GetGuid();
        HttpResponseMessage linked = await WebTestClient.SendJsonAsync(web, HttpMethod.Put, $"/api/citation-names/{nameId}/person", new { personId }, ct);
        Assert.Equal(HttpStatusCode.OK, linked.StatusCode);
    }

    private static async Task SetPhotoAsync(KapwaApiFactory factory, User user, Guid personId, string key, CancellationToken ct)
    {
        await using AsyncServiceScope scope = factory.Services.CreateAsyncScope();
        Actor actor = await TestActors.ForUserAsync(scope.ServiceProvider, user.UserName!, ct);
        await TestWrites.RunAsync(
            scope.ServiceProvider,
            actor,
            (writes, token) => writes.SetPersonPhotoAsync(personId, key, null, null, new PhotoFrameView(0.1, 0.2, 0.375, 0.5), token),
            ct);
    }
}
