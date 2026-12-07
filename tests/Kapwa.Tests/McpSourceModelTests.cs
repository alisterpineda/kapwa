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
    public async Task Sources_share_a_repository_through_holdings_and_facts_come_back_in_their_order()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);

        Task<CallToolResult> LoadAsync(string sourceJson, string entryNumber) =>
            McpTestClient.CallJsonAsync(
                client,
                "add_source_bundle",
                $$$"""
                {
                  "source": {{{sourceJson}}},
                  "citation": {"film": "F", "imageNumber": "1", "entryNumber": "{{{entryNumber}}}"},
                  "names": [{"ref": "kid", "nameAsWritten": "Ana", "person": {"nameAsWritten": "Ana"}}],
                  "facts": [{"type": "baptism", "participants": [{"name": "kid", "role": "child"}]}]
                }
                """,
                ct);

        CallToolResult first = await LoadAsync("""{"title": "Register A", "holdings": [{"repositoryName": "FamilySearch"}]}""", "1");
        Assert.NotEqual(true, first.IsError);
        CallToolResult second = await LoadAsync("""{"title": "Register B", "holdings": [{"repositoryName": "FamilySearch"}]}""", "2");
        Assert.NotEqual(true, second.IsError);
        Guid secondSource = second.StructuredContent!.Value.GetProperty("sourceId").GetGuid();

        using (IServiceScope scope = factory.Services.CreateScope())
        {
            KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
            Repository repository = await db.Repositories.SingleAsync(ct);
            Assert.Equal("FamilySearch", repository.Name);
            Source two = await db.Sources.SingleAsync(s => s.Id == secondSource, ct);
            Assert.Equal(2, await db.Holdings.CountAsync(h => h.RepositoryId == repository.Id, ct));
            Assert.Equal(1, await db.Holdings.CountAsync(h => h.SourceId == secondSource && h.RepositoryId == repository.Id, ct));
            Assert.Equal("register b", two.SearchText);
        }

        TestDb testDb = new(connectionString);
        long sources = await testDb.CountAsync("""SELECT count(*) FROM "Sources" """, ct);
        CallToolResult badRepository = await LoadAsync("""{"title": "Register D", "holdings": [{"repositoryName": "Bad\u0000Name"}]}""", "4");
        Assert.True(badRepository.IsError);
        Assert.StartsWith("invalid_text", McpTestClient.Text(badRepository));
        Assert.Equal(sources, await testDb.CountAsync("""SELECT count(*) FROM "Sources" """, ct));
        Assert.Equal(1, await testDb.CountAsync("""SELECT count(*) FROM "Repositories" """, ct));

        Guid person = await McpTestClient.CreatePersonAsync(client, "Ana", ct);
        foreach (int order in new[] { 2, 0, 1 })
        {
            await McpTestClient.CallOkAsync(
                client,
                "create_conclusion",
                $$$"""
                {"kind": "fact", "fact": {"type": "occupation", "value": "order {{{order}}}", "order": {{{order}}},
                  "participants": [{"personId": "{{{person}}}", "role": "subject"}]}}
                """,
                ct);
        }

        Guid late = await McpTestClient.CreatePersonAsync(client, "Late Parent", ct);
        Guid early = await McpTestClient.CreatePersonAsync(client, "Early Parent", ct);
        await McpTestClient.CallOkAsync(
            client,
            "create_conclusion",
            $$$"""{"kind": "relationship", "relationship": {"parentPersonId": "{{{late}}}", "childPersonId": "{{{person}}}", "order": 1}}""",
            ct);
        await McpTestClient.CallOkAsync(
            client,
            "create_conclusion",
            $$$"""{"kind": "relationship", "relationship": {"parentPersonId": "{{{early}}}", "childPersonId": "{{{person}}}", "order": 0}}""",
            ct);

        JsonElement view = await McpTestClient.CallOkAsync(client, "get_person", $$$"""{"personId": "{{{person}}}"}""", ct);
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
            {"kind": "fact", "fact": {"type": "occupation", "order": -1,
              "participants": [{"personId": "{{{person}}}", "role": "subject"}]}}
            """,
            ct);
        Assert.True(negative.IsError);
        Assert.StartsWith("invalid_value", McpTestClient.Text(negative));
        Assert.Equal(3, await testDb.CountAsync("""SELECT count(*) FROM "Facts" WHERE "Type" = 'occupation' """, ct));
    }
}