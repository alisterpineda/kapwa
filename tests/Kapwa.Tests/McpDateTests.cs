using System.Text.Json;

using Kapwa.Core.Model;

using Microsoft.EntityFrameworkCore;

using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

using Xunit;

namespace Kapwa.Tests;

public class McpDateTests(PostgresFixture postgres)
{
    [Fact]
    public async Task A_normalised_date_is_stored_with_its_sort_date_and_qualifier_and_a_date_outside_the_grammar_is_refused()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid treeId = await McpTestClient.CreateTreeAsync(client, ct);

        JsonElement bundle = await McpTestClient.CallOkAsync(
            client,
            "add_source_bundle",
            $$$"""
            {
              "treeId": "{{{treeId}}}",
              "source": {"title": "Register A"},
              "citation": {"film": "F", "imageNumber": "1", "entryNumber": "1"},
              "recordPersons": [{"ref": "kid"}],
              "claims": [
                {"type": "baptism", "dateAsWritten": "catorce de Octubre", "date": "abt 1917-10", "participants": [
                  {"recordPerson": "kid", "role": "child", "principal": true}
                ]}
              ]
            }
            """,
            ct);
        Guid recordPersonId = bundle.GetProperty("recordPersons")[0].GetProperty("id").GetGuid();
        Guid claimId = bundle.GetProperty("claimIds")[0].GetGuid();
        Guid person = await McpTestClient.CreatePersonAsync(client, treeId, "Ana", ct);
        await McpTestClient.LinkAsync(client, treeId, recordPersonId, person, ct);
        await McpTestClient.CallOkAsync(client, "promote_claim", $$$"""{"treeId": "{{{treeId}}}", "claimId": "{{{claimId}}}"}""", ct);

        JsonElement view = await McpTestClient.CallOkAsync(client, "get_person", $$$"""{"treeId": "{{{treeId}}}", "personId": "{{{person}}}"}""", ct);
        JsonElement baptism = Assert.Single(view.GetProperty("facts").EnumerateArray());
        AssertDate(baptism.GetProperty("date"), "abt 1917-10", "1917-10-01", null, "about");
        Assert.Equal("catorce de Octubre", baptism.GetProperty("untrusted").GetProperty("dateAsWritten").GetString());
        JsonElement support = Assert.Single(baptism.GetProperty("support").EnumerateArray());
        AssertDate(support.GetProperty("date"), "abt 1917-10", "1917-10-01", null, "about");
        Assert.Equal("catorce de Octubre", support.GetProperty("untrusted").GetProperty("dateAsWritten").GetString());

        await McpTestClient.CallOkAsync(
            client,
            "create_conclusion",
            $$$"""{"treeId": "{{{treeId}}}", "kind": "fact", "fact": {"type": "birth", "date": "bet 1880 and 1885", "participants": [{"personId": "{{{person}}}", "role": "subject", "principal": true}]}}""",
            ct);
        await McpTestClient.CallOkAsync(
            client,
            "create_conclusion",
            $$$"""{"treeId": "{{{treeId}}}", "kind": "fact", "fact": {"type": "residence", "participants": [{"personId": "{{{person}}}", "role": "subject", "principal": true}]}}""",
            ct);
        view = await McpTestClient.CallOkAsync(client, "get_person", $$$"""{"treeId": "{{{treeId}}}", "personId": "{{{person}}}"}""", ct);
        JsonElement[] facts = view.GetProperty("facts").EnumerateArray().ToArray();
        JsonElement birth = Assert.Single(facts, f => f.GetProperty("type").GetString() == "birth");
        AssertDate(birth.GetProperty("date"), "bet 1880 and 1885", "1880-01-01", "1885-01-01", "between");
        JsonElement residence = Assert.Single(facts, f => f.GetProperty("type").GetString() == "residence");
        Assert.False(residence.TryGetProperty("date", out JsonElement none) && none.ValueKind != JsonValueKind.Null);

        TestDb testDb = new(connectionString);
        long claims = await testDb.CountAsync("""SELECT count(*) FROM "Claims" """, ct);
        long factCount = await testDb.CountAsync("""SELECT count(*) FROM "Facts" """, ct);

        CallToolResult refusedFact = await McpTestClient.CallJsonAsync(
            client,
            "create_conclusion",
            $$$"""{"treeId": "{{{treeId}}}", "kind": "fact", "fact": {"type": "birth", "date": "catorce de Octubre", "participants": [{"personId": "{{{person}}}", "role": "subject", "principal": true}]}}""",
            ct);
        Assert.True(refusedFact.IsError);
        Assert.StartsWith("invalid_date", McpTestClient.Text(refusedFact));

        CallToolResult refusedBundle = await McpTestClient.CallJsonAsync(
            client,
            "add_source_bundle",
            $$$"""
            {
              "treeId": "{{{treeId}}}",
              "source": {"title": "Register B"},
              "citation": {"film": "F", "imageNumber": "2", "entryNumber": "2"},
              "recordPersons": [{"ref": "kid"}],
              "claims": [{"type": "baptism", "date": "catorce de Octubre", "participants": [{"recordPerson": "kid", "role": "child", "principal": true}]}]
            }
            """,
            ct);
        Assert.True(refusedBundle.IsError);
        Assert.StartsWith("invalid_date", McpTestClient.Text(refusedBundle));

        Assert.Equal(claims, await testDb.CountAsync("""SELECT count(*) FROM "Claims" """, ct));
        Assert.Equal(factCount, await testDb.CountAsync("""SELECT count(*) FROM "Facts" """, ct));
        Assert.Equal(1, await testDb.CountAsync("""SELECT count(*) FROM "Sources" """, ct));
    }

    private static void AssertDate(JsonElement date, string normalized, string sortDate, string? sortDateEnd, string qualifier)
    {
        Assert.Equal(normalized, date.GetProperty("normalized").GetString());
        Assert.Equal(sortDate, date.GetProperty("sortDate").GetString());
        Assert.Equal(sortDateEnd, date.TryGetProperty("sortDateEnd", out JsonElement end) ? end.GetString() : null);
        Assert.Equal(qualifier, date.GetProperty("qualifier").GetString());
        Assert.Equal("gregorian", date.GetProperty("calendar").GetString());
    }
}