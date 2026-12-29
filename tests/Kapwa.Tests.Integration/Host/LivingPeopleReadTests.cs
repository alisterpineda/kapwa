using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;

using Kapwa.Core;
using Kapwa.Core.Model;
using Kapwa.Core.Services;
using Kapwa.Core.Writes;

using Microsoft.Extensions.DependencyInjection;

using ModelContextProtocol.Client;

using Xunit;

using static Kapwa.Tests.Integration.Support.LivingSettings;

namespace Kapwa.Tests.Integration.Host;

public class LivingPeopleReadTests(PostgresFixture postgres)
{
    [Fact]
    public async Task A_masked_person_s_page_shows_their_masked_name_and_only_what_the_audience_allows()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string editorToken, User editor) = await TestTokens.MintAsync(factory, role: UserRole.Editor);
        (_, User admin) = await TestTokens.MintAsync(factory, role: UserRole.Admin);
        (_, User guest) = await TestTokens.MintAsync(factory, role: UserRole.Guest);
        (_, User none) = await TestTokens.MintAsync(factory, role: UserRole.None);
        using HttpClient editorWeb = await WebTestClient.SignedInAsync(factory, editor.Id);
        using HttpClient adminWeb = await WebTestClient.SignedInAsync(factory, admin.Id);
        using HttpClient guestWeb = await WebTestClient.SignedInAsync(factory, guest.Id);
        using HttpClient noneWeb = await WebTestClient.SignedInAsync(factory, none.Id);
        using HttpClient anonymous = WebTestClient.Anonymous(factory);

        // Ana is living: a birth in 1990 and nothing that says she has died.
        Guid ana;
        Guid father;
        Guid birth;
        Guid citation = Guid.Empty;
        await using (AsyncServiceScope scope = factory.Services.CreateAsyncScope())
        {
            IServiceProvider services = scope.ServiceProvider;
            Actor actor = new(editor.Id, editor.UserName!, "test");
            TestCreates creates = new(services);
            ana = (await creates.PersonAsync(
                actor,
                new NewPerson("Ana Reyes", "female", [new NewNamePart("given", "Ana"), new NewNamePart("paternal_surname", "Reyes")], "Ask her cousins in Cebu"),
                ct)).PersonId;
            await services.GetRequiredService<PersonEditService>().AddNameAsync(actor, ana, new NewPersonName("Ana Cruz"), ct);
            father = await TestTrees.AddPersonAsync(services, actor, "Pedro Reyes", "male", ct);
            Guid husband = await TestTrees.AddPersonAsync(services, actor, "Juan Cruz", "male", ct);
            await creates.FactAsync(actor, new NewFact("death", [new NewFactParticipant(father, "subject")], Date: "1999"), ct);
            await creates.FactAsync(actor, new NewFact("death", [new NewFactParticipant(husband, "subject")], Date: "2010"), ct);
            birth = (await creates.FactAsync(
                actor,
                new NewFact("birth", [new NewFactParticipant(ana, "child")], Date: "1990", Notes: "Born at home"),
                ct)).FactId;
            await creates.FactAsync(
                actor,
                new NewFact("marriage", [new NewFactParticipant(ana, "spouse"), new NewFactParticipant(husband, "spouse")], Date: "2015"),
                ct);
            await creates.RelationshipAsync(
                actor,
                new NewRelationship(father, ana, Notes: "Father's notes"),
                ct);
            await TestWrites.RunAsync(
                services,
                actor,
                async (writes, token) =>
                {
                    Guid source = await writes.CreateSourceAsync(new("Baptism register"), token);
                    citation = await writes.CreateCitationAsync(source, new CitationValues("p. 4", null, null, null), token);
                    await writes.CreateCitationNameAsync(citation, 0, "Ana Reyes", "Written small", null, ana, token);
                    await writes.CreateCitationLinkAsync(citation, 0, birth, null, false, token);
                    await writes.CreateExternalIdAsync(ana, "familysearch", "ANA1-234", token);
                },
                ct);
        }

        Guid sourceId = await WebTestClient.CreateAsync(editorWeb, "/api/sources", new { title = "Photo of Ana" }, ct);
        Guid fileId = await TestMedia.UploadToSourceAsync(editorWeb, sourceId, null, TestImages.Jpeg(2000, 1500), "ana.jpg", ct);
        byte[] photo = TestImages.Jpeg(256, 256);
        string photoUrl = $"/api/persons/{ana}/photo/{Convert.ToHexStringLower(SHA256.HashData(photo))}";
        Assert.Equal(HttpStatusCode.OK, (await TestMedia.PhotoFormAsync(editorWeb, ana, photo, fileId, null, (0, 0, 1, 1), ct)).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await Put(adminWeb, "/api/admin/access", new { publicAccess = true }, ct)).StatusCode);

        // Anonymous, and a user with no role: the masked name, and nothing else of hers but her family ties.
        foreach (HttpClient reader in new[] { anonymous, noneWeb })
        {
            JsonElement page = await WebTestClient.GetOkAsync(reader, $"/api/persons/{ana}", ct);
            Assert.Equal("female", page.GetProperty("sex").GetString());
            JsonElement name = Assert.Single(page.GetProperty("names").EnumerateArray());
            Assert.Equal("Living Reyes", name.GetProperty("untrusted").GetProperty("nameAsWritten").GetString());
            Assert.Empty(name.GetProperty("parts").EnumerateArray());
            Assert.Empty(page.GetProperty("facts").EnumerateArray());
            JsonElement relationship = Assert.Single(page.GetProperty("relationships").EnumerateArray());
            Assert.Equal(father, relationship.GetProperty("otherPerson").GetProperty("personId").GetGuid());
            Assert.Equal(JsonValueKind.Null, relationship.GetProperty("untrusted").GetProperty("notes").ValueKind);
            Assert.Empty(relationship.GetProperty("citations").EnumerateArray());
            JsonElement mark = Assert.Single(Assert.Single(page.GetProperty("couples").EnumerateArray()).GetProperty("marks").EnumerateArray());
            Assert.Equal("marriage", mark.GetProperty("type").GetString());
            Assert.Equal(JsonValueKind.Null, mark.GetProperty("date").ValueKind);
            Assert.Empty(page.GetProperty("namedIn").EnumerateArray());
            Assert.Empty(page.GetProperty("externalIds").EnumerateArray());
            Assert.Equal(JsonValueKind.Null, page.GetProperty("photo").ValueKind);
            Assert.Equal(JsonValueKind.Null, page.GetProperty("lifeStatus").ValueKind);
            Assert.Equal(JsonValueKind.Null, page.GetProperty("untrusted").GetProperty("notes").ValueKind);
        }

        Assert.Equal(HttpStatusCode.NotFound, (await anonymous.GetAsync(photoUrl, ct)).StatusCode);

        // The citation naming her links its name to her by her masked name.
        JsonElement citationRead = await WebTestClient.GetOkAsync(anonymous, $"/api/citations/{citation}", ct);
        JsonElement linked = Assert.Single(citationRead.GetProperty("names").EnumerateArray()).GetProperty("person");
        Assert.Equal("Living Reyes", linked.GetProperty("untrusted").GetProperty("nameAsWritten").GetString());

        await AssertNoLifeStatusAsync(anonymous, "/api/search?q=reyes", ana, ct);
        await AssertNoLifeStatusAsync(anonymous, "/api/persons", ana, ct);

        // A deceased person reads as an editor sees them.
        JsonElement deceased = await WebTestClient.GetOkAsync(anonymous, $"/api/persons/{father}", ct);
        Assert.Equal("Pedro Reyes", Assert.Single(deceased.GetProperty("names").EnumerateArray()).GetProperty("untrusted").GetProperty("nameAsWritten").GetString());
        Assert.Equal("death", Assert.Single(deceased.GetProperty("facts").EnumerateArray()).GetProperty("type").GetString());

        // A guest at Visible reads her as an editor does, except for the life status.
        Assert.Equal(HttpStatusCode.NoContent, (await PutLivingAsync(adminWeb, Audience("masked"), Audience("visible"), ct)).StatusCode);
        JsonElement asGuest = await WebTestClient.GetOkAsync(guestWeb, $"/api/persons/{ana}", ct);
        Assert.Equal(["Ana Reyes", "Ana Cruz"], asGuest.GetProperty("names").EnumerateArray().Select(n => n.GetProperty("untrusted").GetProperty("nameAsWritten").GetString()).ToArray());
        Assert.Equal(2, asGuest.GetProperty("facts").GetArrayLength());
        Assert.Equal("ANA1-234", Assert.Single(asGuest.GetProperty("externalIds").EnumerateArray()).GetProperty("untrusted").GetProperty("value").GetString());
        Assert.NotEqual(JsonValueKind.Null, asGuest.GetProperty("photo").ValueKind);
        Assert.Equal(JsonValueKind.Null, asGuest.GetProperty("lifeStatus").ValueKind);
        Assert.Equal(HttpStatusCode.OK, (await guestWeb.GetAsync(photoUrl, ct)).StatusCode);
        await AssertNoLifeStatusAsync(guestWeb, "/api/search?q=reyes", ana, ct);
        await AssertNoLifeStatusAsync(guestWeb, "/api/persons", ana, ct);

        // Guests masked: the same masked name, and no photo.
        Assert.Equal(HttpStatusCode.NoContent, (await PutLivingAsync(adminWeb, Audience("masked"), Audience("masked"), ct)).StatusCode);
        JsonElement maskedGuest = await WebTestClient.GetOkAsync(guestWeb, $"/api/persons/{ana}", ct);
        Assert.Equal("Living Reyes", Assert.Single(maskedGuest.GetProperty("names").EnumerateArray()).GetProperty("untrusted").GetProperty("nameAsWritten").GetString());
        Assert.Empty(maskedGuest.GetProperty("facts").EnumerateArray());
        Assert.Equal(HttpStatusCode.NotFound, (await guestWeb.GetAsync(photoUrl, ct)).StatusCode);

        // An editor always gets everything and a life status, over REST and MCP.
        JsonElement asEditor = await WebTestClient.GetOkAsync(editorWeb, $"/api/persons/{ana}", ct);
        Assert.Equal(2, asEditor.GetProperty("names").GetArrayLength());
        Assert.Single(asEditor.GetProperty("externalIds").EnumerateArray());
        Assert.Equal("living", asEditor.GetProperty("lifeStatus").GetProperty("status").GetString());
        Assert.Equal("birth", asEditor.GetProperty("lifeStatus").GetProperty("reason").GetString());
        await using McpClient client = await McpTestClient.ConnectAsync(factory, editorToken);
        JsonElement viaMcp = await McpTestClient.GetPersonAsync(client, ana, ct);
        Assert.Equal(2, viaMcp.GetProperty("names").GetArrayLength());
        Assert.Equal("living", viaMcp.GetProperty("lifeStatus").GetProperty("status").GetString());
    }

    [Fact]
    public async Task A_fact_shared_with_a_masked_person_keeps_its_link_and_loses_its_details()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User editor) = await TestTokens.MintAsync(factory, role: UserRole.Editor);
        (_, User admin) = await TestTokens.MintAsync(factory, role: UserRole.Admin);
        using HttpClient editorWeb = await WebTestClient.SignedInAsync(factory, editor.Id);
        using HttpClient adminWeb = await WebTestClient.SignedInAsync(factory, admin.Id);
        using HttpClient anonymous = WebTestClient.Anonymous(factory);

        Guid region = await WebTestClient.CreateAsync(editorWeb, "/api/places", new { name = "Bohol" }, ct);
        Guid town = await WebTestClient.CreateAsync(editorWeb, "/api/places", new { name = "Loon", parentPlaceId = region }, ct);

        Guid wife;
        Guid husband;
        Guid mother;
        Guid child;
        Guid marriage;
        Guid wifeBirth;
        Guid childBirth;
        await using (AsyncServiceScope scope = factory.Services.CreateAsyncScope())
        {
            IServiceProvider services = scope.ServiceProvider;
            Actor actor = new(editor.Id, editor.UserName!, "test");
            TestCreates creates = new(services);
            wife = (await creates.PersonAsync(
                actor,
                new NewPerson("Ana Reyes", "female", [new NewNamePart("given", "Ana"), new NewNamePart("paternal_surname", "Reyes")]),
                ct)).PersonId;
            husband = await TestTrees.AddPersonAsync(services, actor, "Juan Cruz", "male", ct);
            mother = await TestTrees.AddPersonAsync(services, actor, "Rosa Reyes", "female", ct);
            child = await TestTrees.AddPersonAsync(services, actor, "Pedro Cruz", "male", ct);
            await creates.FactAsync(actor, new NewFact("death", [new NewFactParticipant(husband, "subject")], Date: "1990"), ct);
            await creates.FactAsync(actor, new NewFact("death", [new NewFactParticipant(mother, "subject")], Date: "1980"), ct);
            await creates.FactAsync(actor, new NewFact("death", [new NewFactParticipant(child, "subject")], Date: "2000"), ct);
            marriage = (await creates.FactAsync(
                actor,
                new NewFact("marriage", [new NewFactParticipant(husband, "spouse"), new NewFactParticipant(wife, "spouse")], Date: "1960", PlaceId: town, Notes: "Married in church"),
                ct)).FactId;
            wifeBirth = (await creates.FactAsync(
                actor,
                new NewFact("birth", [new NewFactParticipant(wife, "child")], Date: "1940", PlaceId: town),
                ct)).FactId;
            // A parent joins a birth only through a citation, so the child's birth is written directly.
            Guid childBirthFact = Guid.Empty;
            await TestWrites.RunAsync(
                services,
                actor,
                async (writes, token) =>
                {
                    childBirthFact = await writes.CreateFactAsync("birth", null, null, "1962", town, 0, null, token);
                    await writes.CreateFactParticipantAsync(childBirthFact, child, "child", null, token);
                    await writes.CreateFactParticipantAsync(childBirthFact, husband, "parent", null, token);
                    await writes.CreateFactParticipantAsync(childBirthFact, wife, "parent", null, token);
                },
                ct);
            childBirth = childBirthFact;
            await creates.RelationshipAsync(actor, new NewRelationship(mother, wife), ct);
            await creates.RelationshipAsync(actor, new NewRelationship(wife, child), ct);
            await creates.RelationshipAsync(actor, new NewRelationship(husband, child), ct);
        }

        foreach (Guid fact in new[] { marriage, wifeBirth, childBirth })
        {
            (Guid citation, _) = await WebTestClient.SaveCitationAsync(editorWeb, new { title = "Register" }, new { }, ct);
            Assert.True((await WebTestClient.SendJsonAsync(
                editorWeb, HttpMethod.Post, $"/api/citations/{citation}/facts", new { factId = fact }, ct)).IsSuccessStatusCode);
        }

        Assert.Equal(HttpStatusCode.NoContent, (await Put(adminWeb, "/api/admin/access", new { publicAccess = true }, ct)).StatusCode);

        // His page: the marriage keeps its link to her, as "Living Reyes", and nothing of its details.
        JsonElement husbandPage = await WebTestClient.GetOkAsync(anonymous, $"/api/persons/{husband}", ct);
        JsonElement shared = FactOf(husbandPage, marriage);
        Assert.Equal(JsonValueKind.Null, shared.GetProperty("date").ValueKind);
        Assert.Equal(JsonValueKind.Null, shared.GetProperty("place").ValueKind);
        Assert.Equal(JsonValueKind.Null, shared.GetProperty("untrusted").GetProperty("value").ValueKind);
        Assert.Equal(JsonValueKind.Null, shared.GetProperty("untrusted").GetProperty("notes").ValueKind);
        Assert.Equal(
            ["Juan Cruz", "Living Reyes"],
            shared.GetProperty("participants").EnumerateArray().Select(p => p.GetProperty("untrusted").GetProperty("nameAsWritten").GetString()).Order().ToArray());
        Assert.DoesNotContain(husbandPage.GetProperty("facts").EnumerateArray(), f => f.GetProperty("id").GetGuid() == wifeBirth);

        // The child's page: the 1962 birth in full, with her as a masked parent.
        JsonElement childPage = await WebTestClient.GetOkAsync(anonymous, $"/api/persons/{child}", ct);
        JsonElement birth = FactOf(childPage, childBirth);
        Assert.NotEqual(JsonValueKind.Null, birth.GetProperty("date").ValueKind);
        Assert.NotEqual(JsonValueKind.Null, birth.GetProperty("place").ValueKind);
        Assert.Contains(
            birth.GetProperty("participants").EnumerateArray(),
            p => p.GetProperty("personId").GetGuid() == wife && p.GetProperty("untrusted").GetProperty("nameAsWritten").GetString() == "Living Reyes");
        Assert.DoesNotContain(childPage.GetProperty("facts").EnumerateArray(), f => f.GetProperty("id").GetGuid() == wifeBirth);

        // The child's pedigree shows her as "Living Reyes" without life dates; her mother's page lists no family event for her birth.
        JsonElement pedigree = await WebTestClient.GetOkAsync(anonymous, $"/api/persons/{child}/pedigree", ct);
        JsonElement slot = pedigree.GetProperty("slots").EnumerateArray().Single(s => s.GetProperty("personId").GetGuid() == wife);
        Assert.Equal("Living Reyes", slot.GetProperty("untrusted").GetProperty("nameAsWritten").GetString());
        Assert.Equal(JsonValueKind.Null, slot.GetProperty("life").ValueKind);
        string motherUrl = $"/api/persons/{mother}";
        Assert.DoesNotContain(
            (await WebTestClient.GetOkAsync(anonymous, motherUrl, ct)).GetProperty("familyEvents").EnumerateArray(),
            e => e.GetProperty("person").GetProperty("personId").GetGuid() == wife);
        Assert.Contains(
            (await WebTestClient.GetOkAsync(editorWeb, motherUrl, ct)).GetProperty("familyEvents").EnumerateArray(),
            e => e.GetProperty("person").GetProperty("personId").GetGuid() == wife);

        // The place: only the child's birth is listed, and only the child is counted.
        JsonElement townPage = await WebTestClient.GetOkAsync(anonymous, $"/api/places/{town}", ct);
        Assert.Equal([childBirth], (await WebTestClient.GetOkAsync(anonymous, $"/api/places/{town}/facts", ct)).GetProperty("results").EnumerateArray().Select(f => f.GetProperty("id").GetGuid()).ToArray());
        Assert.Equal(1, townPage.GetProperty("personCount").GetInt32());
        Assert.Equal(1, townPage.GetProperty("factCount").GetInt32());

        // Each fact at the place has a citation of its own, and only the listed one's is counted.
        Assert.Equal(1, townPage.GetProperty("citationCount").GetInt32());
        Assert.Equal(3, (await WebTestClient.GetOkAsync(editorWeb, $"/api/places/{town}", ct)).GetProperty("citationCount").GetInt32());
        JsonElement regionPage = await WebTestClient.GetOkAsync(anonymous, $"/api/places/{region}", ct);
        JsonElement row = Assert.Single(regionPage.GetProperty("children").EnumerateArray());
        Assert.Equal(1, row.GetProperty("personCount").GetInt32());
        Assert.Equal(1, row.GetProperty("factCount").GetInt32());
        JsonElement editorRow = Assert.Single((await WebTestClient.GetOkAsync(editorWeb, $"/api/places/{region}", ct)).GetProperty("children").EnumerateArray());
        Assert.Equal(3, editorRow.GetProperty("personCount").GetInt32());

        // So do the region's counts that include the places within.
        static (int Facts, int People, int Citations) WithinCounts(JsonElement page)
        {
            JsonElement counted = page.GetProperty("withPlacesWithin");
            return (counted.GetProperty("factCount").GetInt32(), counted.GetProperty("personCount").GetInt32(), counted.GetProperty("citationCount").GetInt32());
        }

        Assert.Equal((1, 1, 1), WithinCounts(regionPage));
        Assert.Equal((3, 3, 3), WithinCounts(await WebTestClient.GetOkAsync(editorWeb, $"/api/places/{region}", ct)));

        // The facts within the region leave out the same ones.
        string withinUrl = $"/api/places/{region}/facts?scope=within";
        JsonElement within = await WebTestClient.GetOkAsync(anonymous, withinUrl, ct);
        Assert.Equal(1, within.GetProperty("total").GetInt32());
        JsonElement only = Assert.Single(within.GetProperty("results").EnumerateArray());
        Assert.Equal(childBirth, only.GetProperty("id").GetGuid());
        Assert.Contains(
            only.GetProperty("participants").EnumerateArray(),
            p => p.GetProperty("untrusted").GetProperty("nameAsWritten").GetString() == "Living Reyes");
        Assert.Equal(3, (await WebTestClient.GetOkAsync(editorWeb, withinUrl, ct)).GetProperty("results").GetArrayLength());

        // An editor sees the marriage in full.
        JsonElement full = FactOf(await WebTestClient.GetOkAsync(editorWeb, $"/api/persons/{husband}", ct), marriage);
        Assert.NotEqual(JsonValueKind.Null, full.GetProperty("date").ValueKind);
        Assert.Equal("Married in church", full.GetProperty("untrusted").GetProperty("notes").GetString());
        Assert.Equal(2, full.GetProperty("participants").GetArrayLength());
    }

    [Fact]
    public async Task A_military_service_is_withheld_with_the_living_person_it_is_about()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User editor) = await TestTokens.MintAsync(factory, role: UserRole.Editor);
        (_, User admin) = await TestTokens.MintAsync(factory, role: UserRole.Admin);
        using HttpClient editorWeb = await WebTestClient.SignedInAsync(factory, editor.Id);
        using HttpClient adminWeb = await WebTestClient.SignedInAsync(factory, admin.Id);
        using HttpClient anonymous = WebTestClient.Anonymous(factory);

        // Ana is living, born 1975, and Juan died in 1990. She has a service of her own and one the two share.
        Guid ana;
        Guid juan;
        Guid own = Guid.Empty;
        Guid shared = Guid.Empty;
        Guid ownCitation = Guid.Empty;
        Guid sharedCitation = Guid.Empty;
        await using (AsyncServiceScope scope = factory.Services.CreateAsyncScope())
        {
            IServiceProvider services = scope.ServiceProvider;
            Actor actor = new(editor.Id, editor.UserName!, "test");
            TestCreates creates = new(services);
            ana = (await creates.PersonAsync(actor, new NewPerson("Ana Reyes", "female"), ct)).PersonId;
            juan = (await creates.PersonAsync(actor, new NewPerson("Juan Cruz", "male"), ct)).PersonId;
            await creates.FactAsync(actor, new NewFact("birth", [new NewFactParticipant(ana, "child")], Date: "1975"), ct);
            await creates.FactAsync(actor, new NewFact("death", [new NewFactParticipant(juan, "subject")], Date: "1990"), ct);

            // Only a direct write gives a service two subjects.
            await TestWrites.RunAsync(
                services,
                actor,
                async (writes, token) =>
                {
                    own = await writes.CreateFactAsync("military_service", null, new FactTypeFields(Unit: "Her Unit"), null, null, 0, null, token);
                    await writes.CreateFactParticipantAsync(own, ana, "subject", null, token);
                    shared = await writes.CreateFactAsync(
                        "military_service", null, new FactTypeFields("Test Force", "Test Unit", "Test Rank"), null, null, 1, null, token);
                    await writes.CreateFactParticipantAsync(shared, ana, "subject", null, token);
                    await writes.CreateFactParticipantAsync(shared, juan, "subject", null, token);
                    Guid source = await writes.CreateSourceAsync(new("Service roster"), token);
                    ownCitation = await writes.CreateCitationAsync(source, new CitationValues("p. 1", null, null, null), token);
                    await writes.CreateCitationLinkAsync(ownCitation, 0, own, null, false, token);
                    sharedCitation = await writes.CreateCitationAsync(source, new CitationValues("p. 2", null, null, null), token);
                    await writes.CreateCitationLinkAsync(sharedCitation, 0, shared, null, false, token);
                },
                ct);
        }

        Assert.Equal(HttpStatusCode.NoContent, (await Put(adminWeb, "/api/admin/access", new { publicAccess = true }, ct)).StatusCode);

        static (string? Force, string? Unit, string? Rank) Texts(JsonElement fact)
        {
            JsonElement untrusted = fact.GetProperty("untrusted");
            return (
                untrusted.GetProperty("militaryForce").GetString(),
                untrusted.GetProperty("unit").GetString(),
                untrusted.GetProperty("rank").GetString());
        }

        static JsonElement CitedFactOf(JsonElement citation) => Assert.Single(citation.GetProperty("cites").EnumerateArray()).GetProperty("fact");

        Task<JsonElement> ReadAsync(HttpClient web, string url) => WebTestClient.GetOkAsync(web, url, ct);

        // An editor reads every text.
        Assert.Equal(("Test Force", "Test Unit", "Test Rank"), Texts(FactOf(await ReadAsync(editorWeb, $"/api/persons/{juan}"), shared)));
        Assert.Equal(("Test Force", "Test Unit", "Test Rank"), Texts(CitedFactOf(await ReadAsync(editorWeb, $"/api/citations/{sharedCitation}"))));
        Assert.Equal((null, "Her Unit", null), Texts(FactOf(await ReadAsync(editorWeb, $"/api/persons/{ana}"), own)));
        Assert.Equal((null, "Her Unit", null), Texts(CitedFactOf(await ReadAsync(editorWeb, $"/api/citations/{ownCitation}"))));

        // The public reads the shared service without them.
        JsonElement juanPage = await ReadAsync(anonymous, $"/api/persons/{juan}");
        JsonElement sharedRead = await ReadAsync(anonymous, $"/api/citations/{sharedCitation}");
        Assert.Equal((null, null, null), Texts(FactOf(juanPage, shared)));
        Assert.Equal((null, null, null), Texts(CitedFactOf(sharedRead)));
        Assert.DoesNotContain("Test Unit", juanPage.GetRawText());
        Assert.DoesNotContain("Test Unit", sharedRead.GetRawText());

        // Her own service is left out altogether.
        foreach (string url in new[] { $"/api/persons/{ana}", $"/api/citations/{ownCitation}" })
        {
            string body = (await ReadAsync(anonymous, url)).GetRawText();
            Assert.DoesNotContain(own.ToString(), body);
            Assert.DoesNotContain("Her Unit", body);
        }
    }

    [Fact]
    public async Task A_guest_s_mcp_client_reads_living_people_at_the_guest_level()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string editorToken, User editor) = await TestTokens.MintAsync(factory, role: UserRole.Editor);
        (_, User admin) = await TestTokens.MintAsync(factory, role: UserRole.Admin);
        (string guestToken, _) = await TestTokens.MintAsync(factory, role: UserRole.Guest);
        using HttpClient adminWeb = await WebTestClient.SignedInAsync(factory, admin.Id);

        // Ana is living: a birth in 1990 and nothing that says she has died.
        Guid ana;
        await using (AsyncServiceScope scope = factory.Services.CreateAsyncScope())
        {
            IServiceProvider services = scope.ServiceProvider;
            Actor actor = new(editor.Id, editor.UserName!, "test");
            TestCreates creates = new(services);
            ana = (await creates.PersonAsync(
                actor,
                new NewPerson("Ana Reyes", "female", [new NewNamePart("given", "Ana"), new NewNamePart("paternal_surname", "Reyes")]),
                ct)).PersonId;
            await creates.FactAsync(actor, new NewFact("birth", [new NewFactParticipant(ana, "child")], Date: "1990"), ct);
        }

        // Guests masked: only her surname shows.
        Assert.Equal(HttpStatusCode.NoContent, (await PutLivingAsync(adminWeb, Audience("masked", sourceFiles: false), Audience("masked"), ct)).StatusCode);

        string searchAna = """{"kind": "person", "query": "ana"}""";
        await using McpClient guestClient = await McpTestClient.ConnectAsync(factory, guestToken);
        JsonElement asGuest = await McpTestClient.GetPersonAsync(guestClient, ana, ct);
        Assert.Equal("Living Reyes", Assert.Single(asGuest.GetProperty("names").EnumerateArray()).GetProperty("untrusted").GetProperty("nameAsWritten").GetString());
        Assert.Empty((await McpTestClient.SearchAsync(guestClient, searchAna, ct)).GetProperty("results").EnumerateArray());

        await using McpClient editorClient = await McpTestClient.ConnectAsync(factory, editorToken);
        JsonElement asEditor = await McpTestClient.GetPersonAsync(editorClient, ana, ct);
        Assert.Equal("Ana Reyes", asEditor.GetProperty("names")[0].GetProperty("untrusted").GetProperty("nameAsWritten").GetString());
        Assert.Contains(
            (await McpTestClient.SearchAsync(editorClient, searchAna, ct)).GetProperty("results").EnumerateArray(),
            h => h.GetProperty("id").GetGuid() == ana);

        // The server's instructions and the two reads' descriptions say so.
        const string sentence = "A client acting for a guest sees living people as the admin's guest level for living people sets";
        Assert.Contains(sentence, guestClient.ServerInstructions, StringComparison.Ordinal);
        IList<McpClientTool> tools = await guestClient.ListToolsAsync(cancellationToken: ct);
        foreach (string name in new[] { "get_people", "search" })
        {
            Assert.Contains(sentence, Assert.Single(tools, t => t.Name == name).Description, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task A_guest_s_search_and_people_read_withhold_a_living_person_s_dates()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User admin) = await TestTokens.MintAsync(factory, role: UserRole.Admin);
        (string adminToken, _) = await TestTokens.MintAsync(factory, role: UserRole.Admin);
        (string guestToken, _) = await TestTokens.MintAsync(factory, role: UserRole.Guest);
        using HttpClient adminWeb = await WebTestClient.SignedInAsync(factory, admin.Id);

        // Ana, born 1960, is living; her child Pedro died in 2010. One citation names her alone and one names them both.
        Guid pedro;
        Guid ana;
        await using (AsyncServiceScope scope = factory.Services.CreateAsyncScope())
        {
            Actor actor = new(admin.Id, admin.UserName!, "test");
            TestCreates creates = new(scope.ServiceProvider);
            pedro = await TestTrees.AddPersonAsync(scope.ServiceProvider, actor, "Pedro Reyes", "male", ct);
            ana = (await creates.PersonAsync(
                actor,
                new NewPerson("Ana Cruz", "female", [new NewNamePart("given", "Ana"), new NewNamePart("paternal_surname", "Cruz")]),
                ct)).PersonId;
            await creates.FactAsync(actor, new NewFact("death", [new NewFactParticipant(pedro, "subject")], Date: "2010"), ct);
            await creates.FactAsync(actor, new NewFact("birth", [new NewFactParticipant(ana, "child")], Date: "1960"), ct);
            await creates.RelationshipAsync(actor, new NewRelationship(ana, pedro), ct);
        }

        Guid shared;
        await using (McpClient client = await McpTestClient.ConnectAsync(factory, adminToken))
        {
            await McpTestClient.CallOkAsync(
                client,
                "add_citation",
                $$$"""{"source": {"title": "Her diary"}, "citation": {"date": "1999"}, "names": [{"ref": "ana", "nameAsWritten": "Ana", "personId": "{{{ana}}}"}]}""",
                ct);
            shared = (await McpTestClient.CallOkAsync(
                client,
                "add_citation",
                $$$"""
                {"source": {"title": "Register"}, "citation": {"date": "1985"},
                 "names": [{"ref": "ana", "nameAsWritten": "Ana", "personId": "{{{ana}}}"}, {"ref": "pedro", "nameAsWritten": "Pedro", "personId": "{{{pedro}}}"}]}
                """,
                ct)).GetProperty("citationId").GetGuid();
        }

        const string searchPedro = """{"kind": "person", "query": "pedro"}""";
        const string searchAna = """{"kind": "person", "query": "cruz"}""";

        Assert.Equal(HttpStatusCode.NoContent, (await PutLivingAsync(adminWeb, Audience("masked"), Audience("masked"), ct)).StatusCode);

        async Task<string?[]> RegisterNamesAsync(McpClient client)
        {
            JsonElement found = await McpTestClient.SearchAsync(client, """{"kind": "citation", "query": "register"}""", ct);
            JsonElement hit = Assert.Single(found.GetProperty("results").EnumerateArray());
            return [.. hit.GetProperty("untrusted").GetProperty("names").EnumerateArray().Select(n => n.GetString())];
        }

        // Masked: Pedro's own dates show, his mother by her masked name without dates, and her own hit has none.
        await using McpClient guestClient = await McpTestClient.ConnectAsync(factory, guestToken);
        JsonElement hit = Assert.Single((await McpTestClient.SearchAsync(guestClient, searchPedro, ct)).GetProperty("results").EnumerateArray());
        Assert.Equal("2010", hit.GetProperty("life").GetProperty("death").GetProperty("normalized").GetString());
        JsonElement parent = Assert.Single(hit.GetProperty("parents").EnumerateArray());
        Assert.Equal("Living Cruz", parent.GetProperty("untrusted").GetProperty("nameAsWritten").GetString());
        Assert.False(parent.TryGetProperty("life", out _));
        JsonElement own = Assert.Single((await McpTestClient.SearchAsync(guestClient, searchAna, ct)).GetProperty("results").EnumerateArray());
        Assert.Equal(ana, own.GetProperty("id").GetGuid());
        Assert.False(own.TryGetProperty("life", out _));

        // The citations listed are only those a person read shows: not her diary, but the shared one, with its date.
        JsonElement read = await McpTestClient.CallOkAsync(guestClient, "get_people", $$$"""{"personIds": ["{{{ana}}}", "{{{pedro}}}"]}""", ct);
        Assert.Equal(2, read.GetProperty("people").GetArrayLength());
        JsonElement citation = Assert.Single(read.GetProperty("citations").EnumerateArray());
        Assert.Equal(shared, citation.GetProperty("citationId").GetGuid());
        Assert.Equal("1985", citation.GetProperty("recordDate").GetProperty("normalized").GetString());

        // A citation found shows the names it writes.
        Assert.Equal(["Ana", "Pedro"], await RegisterNamesAsync(guestClient));
    }

    [Fact]
    public async Task A_guest_sees_no_date_on_a_couple_with_a_masked_partner()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User admin) = await TestTokens.MintAsync(factory, role: UserRole.Admin);
        (_, User guest) = await TestTokens.MintAsync(factory, role: UserRole.Guest);
        using HttpClient adminWeb = await WebTestClient.SignedInAsync(factory, admin.Id);
        using HttpClient guestWeb = await WebTestClient.SignedInAsync(factory, guest.Id);

        // Pedro died in 2010; Ana, born 1960, is living.
        Guid pedro;
        Guid ana;
        await using (AsyncServiceScope scope = factory.Services.CreateAsyncScope())
        {
            IServiceProvider services = scope.ServiceProvider;
            Actor actor = new(admin.Id, admin.UserName!, "test");
            TestCreates creates = new(services);
            pedro = await TestTrees.AddPersonAsync(services, actor, "Pedro Reyes", "male", ct);
            ana = (await creates.PersonAsync(
                actor,
                new NewPerson("Ana Cruz", "female", [new NewNamePart("given", "Ana"), new NewNamePart("paternal_surname", "Cruz")]),
                ct)).PersonId;
            await creates.FactAsync(actor, new NewFact("death", [new NewFactParticipant(pedro, "subject")], Date: "2010"), ct);
            await creates.FactAsync(actor, new NewFact("birth", [new NewFactParticipant(ana, "child")], Date: "1960"), ct);
            await creates.FactAsync(
                actor,
                new NewFact("marriage", [new NewFactParticipant(pedro, "spouse"), new NewFactParticipant(ana, "spouse")], "civil", "1985"),
                ct);
        }

        string pedroUrl = $"/api/persons/{pedro}";

        // The admin sees the couple with its date and kind.
        JsonElement full = Assert.Single((await WebTestClient.GetOkAsync(adminWeb, pedroUrl, ct)).GetProperty("couples").EnumerateArray());
        Assert.Equal(ana, full.GetProperty("person").GetProperty("personId").GetGuid());
        JsonElement fullMark = Assert.Single(full.GetProperty("marks").EnumerateArray());
        Assert.Equal("1985", fullMark.GetProperty("date").GetProperty("normalized").GetString());
        Assert.Equal("civil", fullMark.GetProperty("untrusted").GetProperty("kind").GetString());

        // Masked to guests: the couple stays, by her masked name, and its marriage mark loses its date and kind.
        Assert.Equal(HttpStatusCode.NoContent, (await PutLivingAsync(adminWeb, Audience("masked"), Audience("masked"), ct)).StatusCode);
        JsonElement masked = Assert.Single((await WebTestClient.GetOkAsync(guestWeb, pedroUrl, ct)).GetProperty("couples").EnumerateArray());
        Assert.Equal(ana, masked.GetProperty("person").GetProperty("personId").GetGuid());
        Assert.Equal("Living Cruz", masked.GetProperty("person").GetProperty("untrusted").GetProperty("nameAsWritten").GetString());
        JsonElement maskedMark = Assert.Single(masked.GetProperty("marks").EnumerateArray());
        Assert.Equal("marriage", maskedMark.GetProperty("type").GetString());
        Assert.Equal(JsonValueKind.Null, maskedMark.GetProperty("date").ValueKind);
        Assert.Equal(JsonValueKind.Null, maskedMark.GetProperty("untrusted").GetProperty("kind").ValueKind);
        JsonElement admins = Assert.Single(Assert.Single((await WebTestClient.GetOkAsync(adminWeb, pedroUrl, ct)).GetProperty("couples").EnumerateArray()).GetProperty("marks").EnumerateArray());
        Assert.Equal("1985", admins.GetProperty("date").GetProperty("normalized").GetString());
        Assert.Equal("civil", admins.GetProperty("untrusted").GetProperty("kind").GetString());

        // Her own page, masked: the couple stays, with its mark and no date or kind.
        JsonElement hers = Assert.Single((await WebTestClient.GetOkAsync(guestWeb, $"/api/persons/{ana}", ct)).GetProperty("couples").EnumerateArray());
        Assert.Equal(pedro, hers.GetProperty("person").GetProperty("personId").GetGuid());
        JsonElement herMark = Assert.Single(hers.GetProperty("marks").EnumerateArray());
        Assert.Equal("marriage", herMark.GetProperty("type").GetString());
        Assert.Equal(JsonValueKind.Null, herMark.GetProperty("date").ValueKind);
    }

    [Fact]
    public async Task A_guest_sees_citation_role_associations_with_living_people_masked()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User admin) = await TestTokens.MintAsync(factory, role: UserRole.Admin);
        (_, User guest) = await TestTokens.MintAsync(factory, role: UserRole.Guest);
        using HttpClient adminWeb = await WebTestClient.SignedInAsync(factory, admin.Id);
        using HttpClient guestWeb = await WebTestClient.SignedInAsync(factory, guest.Id);

        // Juan (living, baptised 1990) has two godmothers: Maria, who died in 1950, and Lucia, who is living.
        // Rosa died in 1960; her only godparent, Luis, is living.
        Guid juan;
        Guid maria;
        Guid lucia;
        Guid rosa;
        await using (AsyncServiceScope scope = factory.Services.CreateAsyncScope())
        {
            IServiceProvider services = scope.ServiceProvider;
            Actor actor = new(admin.Id, admin.UserName!, "test");
            TestCreates creates = new(services);

            async Task<Guid> Person(string given, string surname, string sex, string? born, string? died)
            {
                Guid id = (await creates.PersonAsync(actor, new NewPerson($"{given} {surname}", sex, [new NewNamePart("given", given), new NewNamePart("paternal_surname", surname)]), ct)).PersonId;
                if (born is not null)
                {
                    await creates.FactAsync(actor, new NewFact("birth", [new NewFactParticipant(id, "child")], Date: born), ct);
                }

                if (died is not null)
                {
                    await creates.FactAsync(actor, new NewFact("death", [new NewFactParticipant(id, "subject")], Date: died), ct);
                }

                return id;
            }

            juan = await Person("Juan", "Cruz", "male", "1990", null);
            maria = await Person("Maria", "Cruz", "female", null, "1950");
            lucia = await Person("Lucia", "Cruz", "female", "1970", null);
            rosa = await Person("Rosa", "Santos", "female", null, "1960");
            Guid luis = await Person("Luis", "Santos", "male", "1965", null);
            Guid juansBaptism = (await creates.FactAsync(actor, new NewFact("baptism", [new NewFactParticipant(juan, "child")], Date: "1990"), ct)).FactId;
            Guid rosasBaptism = (await creates.FactAsync(actor, new NewFact("baptism", [new NewFactParticipant(rosa, "child")], Date: "1935"), ct)).FactId;
            await TestWrites.RunAsync(
                services,
                actor,
                async (writes, token) =>
                {
                    Guid source = await writes.CreateSourceAsync(new("Baptism register"), token);
                    Guid first = await writes.CreateCitationAsync(source, new CitationValues("p. 1", null, "1990-03-02", null), token);
                    await writes.CreateCitationNameAsync(first, 0, "Juan Cruz", null, null, juan, token);
                    await writes.CreateCitationNameAsync(first, 1, "Maria Cruz", null, "godparent", maria, token);
                    await writes.CreateCitationNameAsync(first, 2, "Lucia Cruz", null, "godparent", lucia, token);
                    await writes.CreateCitationLinkAsync(first, 0, juansBaptism, null, false, token);
                    Guid second = await writes.CreateCitationAsync(source, new CitationValues("p. 2", null, "1935-05-05", null), token);
                    await writes.CreateCitationNameAsync(second, 0, "Rosa Santos", null, null, rosa, token);
                    await writes.CreateCitationNameAsync(second, 1, "Luis Santos", null, "godparent", luis, token);
                    await writes.CreateCitationLinkAsync(second, 0, rosasBaptism, null, false, token);
                },
                ct);
        }

        string mariaUrl = $"/api/persons/{maria}";

        // Masked: the child's event is theirs to protect, so the godmother's line reads by its source; the owner reads it all.
        Assert.Equal(HttpStatusCode.NoContent, (await PutLivingAsync(adminWeb, Audience("masked"), Audience("masked"), ct)).StatusCode);
        JsonElement masked = Assert.Single((await WebTestClient.GetOkAsync(guestWeb, mariaUrl, ct)).GetProperty("associations").EnumerateArray());
        Assert.Equal("held", masked.GetProperty("side").GetString());
        Assert.Equal(JsonValueKind.Null, masked.GetProperty("eventType").ValueKind);
        Assert.Empty(masked.GetProperty("about").EnumerateArray());
        Assert.Equal(JsonValueKind.Null, masked.GetProperty("date").ValueKind);
        Assert.Equal("Baptism register", masked.GetProperty("untrusted").GetProperty("sourceTitle").GetString());
        JsonElement full = Assert.Single((await WebTestClient.GetOkAsync(adminWeb, mariaUrl, ct)).GetProperty("associations").EnumerateArray());
        Assert.Equal("baptism", full.GetProperty("eventType").GetString());
        Assert.Equal("Juan Cruz", Assert.Single(full.GetProperty("about").EnumerateArray()).GetProperty("untrusted").GetProperty("nameAsWritten").GetString());
        Assert.Equal("1990-03-02", full.GetProperty("date").GetProperty("normalized").GetString());

        // The living godmother's own page lists no line drawn from the citations naming them.
        Assert.Empty((await WebTestClient.GetOkAsync(guestWeb, $"/api/persons/{lucia}", ct)).GetProperty("associations").EnumerateArray());

        // Rosa's line to a living godparent stays, with the person masked.
        string rosaUrl = $"/api/persons/{rosa}";
        JsonElement rosas = Assert.Single((await WebTestClient.GetOkAsync(guestWeb, rosaUrl, ct)).GetProperty("associations").EnumerateArray());
        Assert.Equal(
            "Living Santos",
            Assert.Single(rosas.GetProperty("names").EnumerateArray()).GetProperty("person").GetProperty("untrusted").GetProperty("nameAsWritten").GetString());
        JsonElement owner = Assert.Single((await WebTestClient.GetOkAsync(adminWeb, rosaUrl, ct)).GetProperty("associations").EnumerateArray());
        Assert.Equal("Luis Santos", Assert.Single(owner.GetProperty("names").EnumerateArray()).GetProperty("untrusted").GetProperty("nameAsWritten").GetString());

        // The child's own page, read by the owner, names both godmothers.
        JsonElement juans = Assert.Single((await WebTestClient.GetOkAsync(adminWeb, $"/api/persons/{juan}", ct)).GetProperty("associations").EnumerateArray());
        Assert.Equal(2, juans.GetProperty("names").GetArrayLength());
    }

    [Fact]
    public async Task The_public_reads_a_recently_dead_person_masked_once_the_number_is_set_and_an_editor_reads_them_in_full()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        TestClock clock = new() { UtcNow = new DateTimeOffset(2026, 12, 15, 0, 0, 0, TimeSpan.Zero) };
        await using KapwaApiFactory factory = new(connectionString) { Clock = clock };
        (_, User editor) = await TestTokens.MintAsync(factory, role: UserRole.Editor);
        (_, User admin) = await TestTokens.MintAsync(factory, role: UserRole.Admin);
        using HttpClient editorWeb = await WebTestClient.SignedInAsync(factory, editor.Id);
        using HttpClient adminWeb = await WebTestClient.SignedInAsync(factory, admin.Id);
        using HttpClient anonymous = WebTestClient.Anonymous(factory);

        Guid ana;
        await using (AsyncServiceScope scope = factory.Services.CreateAsyncScope())
        {
            IServiceProvider services = scope.ServiceProvider;
            Actor actor = new(editor.Id, editor.UserName!, "test");
            TestCreates creates = new(services);
            ana = (await creates.PersonAsync(
                actor,
                new NewPerson("Ana Reyes", "female", [new NewNamePart("given", "Ana"), new NewNamePart("paternal_surname", "Reyes")]),
                ct)).PersonId;
            await creates.FactAsync(actor, new NewFact("birth", [new NewFactParticipant(ana, "child")], Date: "1950"), ct);
            await creates.FactAsync(actor, new NewFact("death", [new NewFactParticipant(ana, "subject")], Date: "2010"), ct);
        }

        Assert.Equal(HttpStatusCode.NoContent, (await Put(adminWeb, "/api/admin/access", new { publicAccess = true }, ct)).StatusCode);

        JsonElement before = await WebTestClient.GetOkAsync(anonymous, $"/api/persons/{ana}", ct);
        Assert.Equal("Ana Reyes", Assert.Single(before.GetProperty("names").EnumerateArray()).GetProperty("untrusted").GetProperty("nameAsWritten").GetString());
        Assert.Equal(2, before.GetProperty("facts").GetArrayLength());

        Assert.Equal(HttpStatusCode.NoContent, (await PutLivingAsync(adminWeb, Audience("masked"), Audience("visible"), ct, recentDeathYears: 25)).StatusCode);

        JsonElement after = await WebTestClient.GetOkAsync(anonymous, $"/api/persons/{ana}", ct);
        Assert.Equal("Living Reyes", Assert.Single(after.GetProperty("names").EnumerateArray()).GetProperty("untrusted").GetProperty("nameAsWritten").GetString());
        Assert.Empty(after.GetProperty("facts").EnumerateArray());

        JsonElement asEditor = await WebTestClient.GetOkAsync(editorWeb, $"/api/persons/{ana}", ct);
        Assert.Equal("Ana Reyes", Assert.Single(asEditor.GetProperty("names").EnumerateArray()).GetProperty("untrusted").GetProperty("nameAsWritten").GetString());
        Assert.Equal(2, asEditor.GetProperty("facts").GetArrayLength());
        Assert.Equal("deceased", asEditor.GetProperty("lifeStatus").GetProperty("status").GetString());
        Assert.Equal("death", asEditor.GetProperty("lifeStatus").GetProperty("reason").GetString());
    }

    private static JsonElement FactOf(JsonElement page, Guid factId) =>
        page.GetProperty("facts").EnumerateArray().Single(f => f.GetProperty("id").GetGuid() == factId);

    private static Task<HttpResponseMessage> Put(HttpClient web, string url, object body, CancellationToken ct) =>
        WebTestClient.SendJsonAsync(web, HttpMethod.Put, url, body, ct);

    // The hit for the person is listed, and carries no life status.
    private static async Task AssertNoLifeStatusAsync(HttpClient web, string url, Guid personId, CancellationToken ct)
    {
        JsonElement result = await WebTestClient.GetOkAsync(web, url, ct);
        JsonElement hit = result.GetProperty("results").EnumerateArray().Single(h => h.GetProperty("id").GetGuid() == personId);
        Assert.Equal(JsonValueKind.Null, hit.GetProperty("lifeStatus").ValueKind);
    }
}
