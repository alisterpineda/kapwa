using System.Text.Json;

using Kapwa.Core;
using Kapwa.Core.Model;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

using Xunit;

namespace Kapwa.Tests;

public class McpSourceModelTests(PostgresFixture postgres)
{
    [Fact]
    public async Task A_source_names_its_repository_and_parent_and_facts_come_back_in_their_order()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid treeId = await McpTestClient.CreateTreeAsync(client, ct);

        Task<CallToolResult> LoadAsync(string sourceJson, string entry) =>
            McpTestClient.CallJsonAsync(
                client,
                "add_source_bundle",
                $$$"""
                {
                  "treeId": "{{{treeId}}}",
                  "source": {{{sourceJson}}},
                  "citation": {"film": "F", "imageNumber": "1", "entryNumber": "{{{entry}}}"},
                  "recordPersons": [{"ref": "kid"}],
                  "claims": [{"type": "baptism", "participants": [{"recordPerson": "kid", "role": "child", "principal": true}]}]
                }
                """,
                ct);

        CallToolResult first = await LoadAsync("""{"title": "Register A", "repositoryName": "FamilySearch"}""", "1");
        Assert.NotEqual(true, first.IsError);
        Guid firstSource = first.StructuredContent!.Value.GetProperty("sourceId").GetGuid();
        CallToolResult second = await LoadAsync($$$"""{"title": "Register B", "repositoryName": "FamilySearch", "derivedFromSourceId": "{{{firstSource}}}"}""", "2");
        Assert.NotEqual(true, second.IsError);
        Guid secondSource = second.StructuredContent!.Value.GetProperty("sourceId").GetGuid();

        using (IServiceScope scope = factory.Services.CreateScope())
        {
            KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
            db.CurrentTreeId = treeId;
            Repository repository = await db.Repositories.SingleAsync(ct);
            Assert.Equal("FamilySearch", repository.Name);
            Source one = await db.Sources.SingleAsync(s => s.Id == firstSource, ct);
            Source two = await db.Sources.SingleAsync(s => s.Id == secondSource, ct);
            Assert.Equal(repository.Id, one.RepositoryId);
            Assert.Equal(repository.Id, two.RepositoryId);
            Assert.Null(one.DerivedFromSourceId);
            Assert.Equal(firstSource, two.DerivedFromSourceId);
            Assert.Equal("register b", two.SearchText);
        }

        TestDb testDb = new(connectionString);
        long sources = await testDb.CountAsync("""SELECT count(*) FROM "Sources" """, ct);
        CallToolResult unknownParent = await LoadAsync($$$"""{"title": "Register C", "derivedFromSourceId": "{{{Guid.NewGuid()}}}"}""", "3");
        Assert.True(unknownParent.IsError);
        Assert.StartsWith("record_not_found", McpTestClient.Text(unknownParent));
        CallToolResult badRepository = await LoadAsync("""{"title": "Register D", "repositoryName": "Bad\u0000Name"}""", "4");
        Assert.True(badRepository.IsError);
        Assert.StartsWith("invalid_text", McpTestClient.Text(badRepository));
        Assert.Equal(sources, await testDb.CountAsync("""SELECT count(*) FROM "Sources" """, ct));
        Assert.Equal(1, await testDb.CountAsync("""SELECT count(*) FROM "Repositories" """, ct));

        Guid person = await McpTestClient.CreatePersonAsync(client, treeId, "Ana", ct);
        foreach (int order in new[] { 2, 0, 1 })
        {
            await McpTestClient.CallOkAsync(
                client,
                "create_conclusion",
                $$$"""
                {"treeId": "{{{treeId}}}", "kind": "fact", "fact": {"type": "residence", "value": "order {{{order}}}", "order": {{{order}}},
                  "participants": [{"personId": "{{{person}}}", "role": "subject", "principal": true}]}}
                """,
                ct);
        }

        Guid late = await McpTestClient.CreatePersonAsync(client, treeId, "Late Parent", ct);
        Guid early = await McpTestClient.CreatePersonAsync(client, treeId, "Early Parent", ct);
        await McpTestClient.CallOkAsync(
            client,
            "create_conclusion",
            $$$"""{"treeId": "{{{treeId}}}", "kind": "relationship", "relationship": {"parentPersonId": "{{{late}}}", "childPersonId": "{{{person}}}", "order": 1}}""",
            ct);
        await McpTestClient.CallOkAsync(
            client,
            "create_conclusion",
            $$$"""{"treeId": "{{{treeId}}}", "kind": "relationship", "relationship": {"parentPersonId": "{{{early}}}", "childPersonId": "{{{person}}}", "order": 0}}""",
            ct);

        JsonElement view = await McpTestClient.CallOkAsync(client, "get_person", $$$"""{"treeId": "{{{treeId}}}", "personId": "{{{person}}}"}""", ct);
        Assert.Equal(
            ["order 0", "order 1", "order 2"],
            view.GetProperty("facts").EnumerateArray().Select(f => f.GetProperty("untrusted").GetProperty("value").GetString()));
        Assert.Equal([0, 1, 2], view.GetProperty("facts").EnumerateArray().Select(f => f.GetProperty("order").GetInt32()));
        JsonElement[] relationships = view.GetProperty("relationships").EnumerateArray().ToArray();
        Assert.Equal([early, late], relationships.Select(r => r.GetProperty("otherPerson").GetProperty("personId").GetGuid()));
        Assert.Equal([0, 1], relationships.Select(r => r.GetProperty("order").GetInt32()));

        CallToolResult negative = await McpTestClient.CallJsonAsync(
            client,
            "create_conclusion",
            $$$"""
            {"treeId": "{{{treeId}}}", "kind": "fact", "fact": {"type": "residence", "order": -1,
              "participants": [{"personId": "{{{person}}}", "role": "subject", "principal": true}]}}
            """,
            ct);
        Assert.True(negative.IsError);
        Assert.StartsWith("invalid_value", McpTestClient.Text(negative));
        Assert.Equal(3, await testDb.CountAsync("""SELECT count(*) FROM "Facts" WHERE "Type" = 'residence' """, ct));
    }
}