using System.Text.Json;

using Kapwa.Core.Model;

using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

using Xunit;

namespace Kapwa.Tests;

public class McpCitationNameLinkTests(PostgresFixture postgres)
{
    private static string BundleJson() =>
        $$$"""
            {
              "source": {"title": "Register L"},
              "citation": {"film": "F", "imageNumber": "1", "entryNumber": "1", "repositories": [{"repositoryName": "FamilySearch", "url": "https://records.example/L"}]},
              "names": [{"ref": "first", "nameAsWritten": "Ana"}, {"ref": "second", "nameAsWritten": "Luis"}]
            }
            """;

    private static string LinksJson(Guid citationNameId, Guid personId, string? key = null) =>
        $$$"""{"links": [{"citationNameId": "{{{citationNameId}}}", "personId": "{{{personId}}}"}]{{{(key is null ? "" : $", \"idempotencyKey\": \"{key}\"")}}}}""";

    [Fact]
    public async Task Linking_a_citation_name_sets_its_person_once_and_refuses_another_person()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        TestDb testDb = new(connectionString);
        await using KapwaApiFactory factory = new(connectionString);
        (string writeToken, User user, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        (string readToken, _, _) = await TestTokens.MintAsync(factory, TokenScope.ReadOnly, userName: user.UserName);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, writeToken);
        await using McpClient reader = await McpTestClient.ConnectAsync(factory, readToken);
        Guid ana = await McpTestClient.CreatePersonAsync(client, "Ana", ct);
        Guid rosa = await McpTestClient.CreatePersonAsync(client, "Rosa", ct);

        JsonElement bundle = await McpTestClient.CallOkAsync(client, "add_source_bundle", BundleJson(), ct);
        Guid first = bundle.GetProperty("names")[0].GetProperty("id").GetGuid();
        Guid second = bundle.GetProperty("names")[1].GetProperty("id").GetGuid();

        CallToolResult forbidden = await McpTestClient.CallJsonAsync(reader, "link_citation_names", LinksJson(first, ana), ct);
        Assert.True(forbidden.IsError);
        Assert.StartsWith("forbidden_scope", McpTestClient.Text(forbidden));

        CallToolResult linked = await McpTestClient.CallJsonAsync(client, "link_citation_names", LinksJson(first, ana, "link-1"), ct);
        Assert.NotEqual(true, linked.IsError);
        JsonElement content = linked.StructuredContent!.Value;
        Guid batchId = content.GetProperty("batchId").GetGuid();
        Assert.Equal([first], content.GetProperty("citationNameIds").EnumerateArray().Select(e => e.GetGuid()));
        Assert.Equal(1, await testDb.CountAsync(
            $"""SELECT count(*) FROM "AuditEntries" WHERE "BatchId" = '{batchId}' AND "OperationType" = '{AuditOperationType.Link}' AND "VersionAfter" = 2 AND "RecordId" = '{first}' """, ct));

        JsonElement rerun = await McpTestClient.CallOkAsync(client, "add_source_bundle", BundleJson(), ct);
        Assert.Equal(ana, rerun.GetProperty("names")[0].GetProperty("personId").GetGuid());

        long audit = await testDb.CountAsync("""SELECT count(*) FROM "AuditEntries" """, ct);

        CallToolResult again = await McpTestClient.CallJsonAsync(client, "link_citation_names", LinksJson(first, ana), ct);
        Assert.NotEqual(true, again.IsError);
        Assert.False(again.StructuredContent!.Value.TryGetProperty("batchId", out JsonElement skipped) && skipped.ValueKind != JsonValueKind.Null);
        Assert.Equal(audit, await testDb.CountAsync("""SELECT count(*) FROM "AuditEntries" """, ct));

        await McpTestClient.AssertRefusedAsync(client, "link_citation_names", LinksJson(first, rosa), "already_linked", ct);
        await McpTestClient.AssertRefusedAsync(
            client,
            "link_citation_names",
            $$$"""{"links": [{"citationNameId": "{{{second}}}", "personId": "{{{ana}}}"}, {"citationNameId": "{{{second}}}", "personId": "{{{rosa}}}"}]}""",
            "already_linked",
            ct);
        Assert.Equal(audit, await testDb.CountAsync("""SELECT count(*) FROM "AuditEntries" """, ct));

        CallToolResult replay = await McpTestClient.CallJsonAsync(client, "link_citation_names", LinksJson(first, ana, "link-1"), ct);
        Assert.NotEqual(true, replay.IsError);
        Assert.Equal(content.GetRawText(), replay.StructuredContent!.Value.GetRawText());
        Assert.Equal(audit, await testDb.CountAsync("""SELECT count(*) FROM "AuditEntries" """, ct));

        await McpTestClient.AssertRefusedAsync(client, "link_citation_names", LinksJson(second, rosa, "link-1"), "idempotency_conflict", ct);
        Assert.Equal(audit, await testDb.CountAsync("""SELECT count(*) FROM "AuditEntries" """, ct));
    }
}