using System.Text.Json;

using Kapwa.Core;
using Kapwa.Core.Model;
using Kapwa.Core.Reads;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using ModelContextProtocol.Client;

using Xunit;

namespace Kapwa.Tests.Integration.Mcp;

public class DeleteCitationTests(PostgresFixture postgres)
{
    private static Guid[] Ids(JsonElement array) => [.. array.EnumerateArray().Select(i => i.GetGuid()).Order()];

    private static Task<JsonElement> GetPersonAsync(McpClient client, Guid personId, CancellationToken ct) =>
        McpTestClient.CallOkAsync(client, "get_person", $$$"""{"personId": "{{{personId}}}"}""", ct);

    [Fact]
    public async Task Delete_citation_keeps_what_it_cited_and_names_what_no_citation_cites_any_more()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);

        LoadedCitation baptism = await TestCitations.LoadBaptismAsync(client, ct);
        Guid child = baptism.Persons["child"];
        Guid father = baptism.Persons["father"];
        Guid sourceId = baptism.Bundle.GetProperty("sourceId").GetGuid();

        JsonElement before = await GetPersonAsync(client, child, ct);
        JsonElement baptismFact = before.GetProperty("facts").EnumerateArray().Single(f => f.GetProperty("type").GetString() == "baptism");
        JsonElement birthFact = before.GetProperty("facts").EnumerateArray().Single(f => f.GetProperty("type").GetString() == "birth");
        Guid baptismFactId = baptismFact.GetProperty("id").GetGuid();
        Guid birthFactId = birthFact.GetProperty("id").GetGuid();
        Guid[] relationshipIds = [.. before.GetProperty("relationships").EnumerateArray().Select(r => r.GetProperty("id").GetGuid()).Order()];
        Assert.Equal(2, relationshipIds.Length);

        JsonElement second = await McpTestClient.CallOkAsync(
            client,
            "add_citation",
            $$$"""
            {
              "sourceId": "{{{sourceId}}}",
              "citation": {"locator": "no. 2"},
              "names": [{"ref": "kid", "nameAsWritten": "Eleuterio", "personId": "{{{child}}}"}],
              "facts": [{"factId": "{{{baptismFactId}}}"}]
            }
            """,
            ct);
        Guid secondId = second.GetProperty("citationId").GetGuid();

        JsonElement association = await McpTestClient.CallOkAsync(
            client,
            "create_association",
            $$$"""
            {"fromPersonId": "{{{father}}}", "toPersonId": "{{{child}}}", "role": "friend",
              "citations": [{"citationId": "{{{baptism.CitationId}}}"}]}
            """,
            ct);
        Guid associationId = association.GetProperty("associationId").GetGuid();

        JsonElement deleted = await McpTestClient.CallOkAsync(client, "delete_citation", $$$"""{"citationId": "{{{baptism.CitationId}}}"}""", ct);

        Assert.NotEqual(Guid.Empty, deleted.GetProperty("batchId").GetGuid());
        Guid[] unsourcedFacts = Ids(deleted.GetProperty("unsourcedFactIds"));
        Assert.Contains(birthFactId, unsourcedFacts);
        Assert.DoesNotContain(baptismFactId, unsourcedFacts);
        Assert.Equal(relationshipIds, Ids(deleted.GetProperty("unsourcedRelationshipIds")).Where(relationshipIds.Contains).ToArray());
        Assert.Equal([associationId], Ids(deleted.GetProperty("unsourcedAssociationIds")));

        await McpTestClient.AssertRefusedAsync(client, "get_citation", $$$"""{"citationId": "{{{baptism.CitationId}}}"}""", "citation_not_found", ct);
        await McpTestClient.CallOkAsync(client, "get_citation", $$$"""{"citationId": "{{{secondId}}}"}""", ct);

        JsonElement after = await GetPersonAsync(client, child, ct);
        JsonElement keptBirth = after.GetProperty("facts").EnumerateArray().Single(f => f.GetProperty("id").GetGuid() == birthFactId);
        JsonElement keptBaptism = after.GetProperty("facts").EnumerateArray().Single(f => f.GetProperty("id").GetGuid() == baptismFactId);
        Assert.True(keptBirth.GetProperty("unsourced").GetBoolean());
        Assert.False(keptBaptism.GetProperty("unsourced").GetBoolean());
        JsonElement[] keptRelationships = [.. after.GetProperty("relationships").EnumerateArray()];
        Assert.Equal(relationshipIds, keptRelationships.Select(r => r.GetProperty("id").GetGuid()).Order().ToArray());
        Assert.All(keptRelationships, r => Assert.True(r.GetProperty("unsourced").GetBoolean()));

        using (IServiceScope scope = factory.Services.CreateScope())
        {
            KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
            Assert.True(await db.Associations.AnyAsync(a => a.Id == associationId, ct));
            Assert.False(await db.CitationLinks.AnyAsync(l => l.AssociationId == associationId, ct));
        }

        await McpTestClient.AssertRefusedAsync(client, "delete_citation", $$$"""{"citationId": "{{{baptism.CitationId}}}"}""", "record_not_found", ct);
    }

    [Fact]
    public async Task A_photo_taken_from_a_deleted_citations_image_stays_and_reads_its_original_removed()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        LoadedCitation baptism = await TestCitations.LoadBaptismAsync(client, ct);
        Guid child = baptism.Persons["child"];
        Guid imageId = await TestMedia.UploadToCitationAsync(web, baptism.CitationId, TestImages.Png(), ct);

        string key = new('c', 64);
        await using (AsyncServiceScope scope = factory.Services.CreateAsyncScope())
        {
            Actor actor = await TestActors.ForUserAsync(scope.ServiceProvider, user.UserName!, ct);
            await TestWrites.RunAsync(
                scope.ServiceProvider,
                actor,
                (writes, token) => writes.SetPersonPhotoAsync(child, key, null, imageId, new PhotoFrameView(0, 0, 1, 1), token),
                ct);
        }

        JsonElement photo = (await GetPersonAsync(client, child, ct)).GetProperty("photo");
        Assert.Equal(key, photo.GetProperty("key").GetString());
        Assert.False(photo.GetProperty("originalRemoved").GetBoolean());

        await McpTestClient.CallOkAsync(client, "delete_citation", $$$"""{"citationId": "{{{baptism.CitationId}}}"}""", ct);

        photo = (await GetPersonAsync(client, child, ct)).GetProperty("photo");
        Assert.Equal(key, photo.GetProperty("key").GetString());
        Assert.True(photo.GetProperty("originalRemoved").GetBoolean());
    }
}
