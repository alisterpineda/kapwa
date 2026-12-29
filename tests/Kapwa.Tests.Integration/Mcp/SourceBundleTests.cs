using System.Text.Json;
using System.Text.Json.Nodes;

using Kapwa.Api.Auth;
using Kapwa.Core;
using Kapwa.Core.Model;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

using Xunit;

namespace Kapwa.Tests.Integration.Mcp;

public class SourceBundleTests(PostgresFixture postgres)
{
    private static string Bundle(
        string? sourceId = null,
        string locator = "\"f. 3v, no. 12\"",
        string factType = "baptism",
        string secondRole = "child",
        string factName = "kid",
        string nameRef = "kid",
        bool bothSources = false,
        bool neitherSource = false,
        string sourceTitle = "Register A",
        string relationshipTo = "kid")
    {
        string source = (sourceId is null && !neitherSource) || bothSources
            ? $$$""" "source": {"title": {{{JsonSerializer.Serialize(sourceTitle)}}}, "notes": "Register of Maribojoc"}, """
            : "";
        string sourceIdJson = sourceId is null || neitherSource ? "" : $"\"sourceId\": \"{sourceId}\",";
        return $$$"""
            {
              {{{sourceIdJson}}}
              {{{source}}}
              "citation": {"locator": {{{locator}}}, "notes": "Fee P 0.30"},
              "names": [
                {"ref": {{{JsonSerializer.Serialize(nameRef)}}}, "nameAsWritten": "Ana", "person": {"nameAsWritten": "Ana"}},
                {"ref": "dad", "nameAsWritten": "Luis", "person": {"nameAsWritten": "Luis"}},
                {"ref": "gp", "notes": "madrina"}
              ],
              "facts": [
                {"type": "{{{factType}}}", "date": "1890", "participants": [
                  {"name": "{{{factName}}}", "role": "{{{secondRole}}}"}
                ]}
              ],
              "relationships": [
                {"kind": "parent_child", "from": "dad", "to": "{{{relationshipTo}}}"}
              ]
            }
            """;
    }

    // The property names of the object schema that has a title, wherever the schema nests it.
    private static IEnumerable<string> SourceProperties(JsonElement schema)
    {
        if (schema.ValueKind == JsonValueKind.Object)
        {
            if (schema.TryGetProperty("properties", out JsonElement properties) && properties.TryGetProperty("title", out _))
            {
                return properties.EnumerateObject().Select(p => p.Name);
            }

            foreach (JsonProperty child in schema.EnumerateObject())
            {
                IEnumerable<string> found = SourceProperties(child.Value);
                if (found.Any())
                {
                    return found;
                }
            }
        }
        else if (schema.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement child in schema.EnumerateArray())
            {
                IEnumerable<string> found = SourceProperties(child);
                if (found.Any())
                {
                    return found;
                }
            }
        }

        return [];
    }

    [Fact]
    public async Task A_bundle_gives_a_new_source_its_holdings()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        TestDb testDb = new(connectionString);
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);

        McpClientTool tool = Assert.Single(await client.ListToolsAsync(cancellationToken: ct), t => t.Name == "add_citation");
        JsonElement sourceSchema = tool.ProtocolTool.InputSchema.GetProperty("properties").GetProperty("source");
        string schemaText = sourceSchema.GetRawText();
        Assert.Contains("holdings", schemaText, StringComparison.Ordinal);
        Assert.DoesNotContain("derivedFromSourceId", schemaText, StringComparison.Ordinal);
        Assert.Equal(["date", "holdings", "isPrivate", "notes", "title"], SourceProperties(sourceSchema).Order(StringComparer.Ordinal).ToArray());

        Task<CallToolResult> LoadAsync(string holdings) =>
            McpTestClient.CallJsonAsync(
                client,
                "add_citation",
                $$$"""
                {
                  "source": {"title": "Register H", "holdings": {{{holdings}}}},
                  "citation": {"locator": "no. 1", "repositories": [{"repositoryName": "A", "url": "https://records.example/H"}]},
                  "names": [{"ref": "a", "nameAsWritten": "Ana", "person": {"nameAsWritten": "Ana"}}]
                }
                """,
                ct);

        async Task<(string Repository, string? Note)[]> HoldingsAsync()
        {
            using IServiceScope scope = factory.Services.CreateScope();
            KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
            return (await db.Holdings.AsNoTracking().OrderBy(h => h.CreatedAt).ThenBy(h => h.Id)
                    .Join(db.Repositories, h => h.RepositoryId, r => r.Id, (h, r) => new { r.Name, h.Note }).ToListAsync(ct))
                .Select(h => (h.Name, h.Note)).ToArray();
        }

        const string original = """[{"repositoryName": "A", "note": "original"}, {"repositoryName": "B"}]""";
        Assert.NotEqual(true, (await LoadAsync(original)).IsError);
        Assert.Equal([("A", "original"), ("B", null)], await HoldingsAsync());
        Assert.Equal(2, await testDb.CountAsync("""SELECT count(*) FROM "Repositories" """, ct));

        CallToolResult blank = await LoadAsync("""[{"repositoryName": "  "}]""");
        Assert.True(blank.IsError);
        Assert.StartsWith("invalid_text", McpTestClient.Text(blank));
        CallToolResult twice = await LoadAsync("""[{"repositoryName": "A"}, {"repositoryName": "A", "note": "x"}]""");
        Assert.True(twice.IsError);
        Assert.StartsWith("invalid_value", McpTestClient.Text(twice));
        Assert.Equal(2, await testDb.CountAsync("""SELECT count(*) FROM "Holdings" """, ct));
    }

    [Fact]
    public async Task A_bundle_whose_new_source_and_copy_name_the_same_new_repository_makes_it_once()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        TestDb testDb = new(connectionString);
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        string repository = $"Shared archive {Guid.NewGuid():N}";

        CallToolResult loaded = await McpTestClient.CallJsonAsync(
            client,
            "add_citation",
            $$$"""
            {
              "source": {"title": "Register S", "holdings": [{"repositoryName": {{{JsonSerializer.Serialize(repository)}}}}]},
              "citation": {"locator": "no. 1", "repositories": [{"repositoryName": {{{JsonSerializer.Serialize(repository)}}}, "locator": "f. 1"}]},
              "names": [{"ref": "a", "nameAsWritten": "Ana", "person": {"nameAsWritten": "Ana"}}]
            }
            """,
            ct);
        Assert.NotEqual(true, loaded.IsError);

        using IServiceScope scope = factory.Services.CreateScope();
        KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
        Guid repositoryId = await db.Repositories.Where(r => r.Name == repository).Select(r => r.Id).SingleAsync(ct);
        Holding holding = await db.Holdings.SingleAsync(ct);
        Assert.Equal(repositoryId, holding.RepositoryId);
        CitationHolding copy = await db.CitationHoldings.SingleAsync(ct);
        Assert.Equal(holding.Id, copy.HoldingId);
        Assert.Equal("f. 1", copy.Locator);
        Assert.Equal(1, await testDb.CountAsync("""SELECT count(*) FROM "Repositories" """, ct));
    }

    [Fact]
    public async Task A_bundle_gives_each_holding_its_url()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        TestDb testDb = new(connectionString);
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);

        McpClientTool tool = Assert.Single(await client.ListToolsAsync(cancellationToken: ct), t => t.Name == "add_citation");
        Assert.Contains("url", tool.ProtocolTool.InputSchema.GetProperty("properties").GetProperty("source").GetRawText(), StringComparison.Ordinal);
        Assert.Contains("url", tool.Description, StringComparison.Ordinal);

        Task<CallToolResult> LoadAsync(string holdings) =>
            McpTestClient.CallJsonAsync(
                client,
                "add_citation",
                $$$"""
                {
                  "source": {"title": "Register U", "holdings": {{{holdings}}}},
                  "citation": {"locator": "no. 1", "repositories": [{"repositoryName": "A", "url": "https://records.example/U"}]},
                  "names": [{"ref": "a", "nameAsWritten": "Ana", "person": {"nameAsWritten": "Ana"}}]
                }
                """,
                ct);

        async Task<(string Repository, string? Note, string? Url)[]> HoldingsAsync()
        {
            using IServiceScope scope = factory.Services.CreateScope();
            KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
            return (await db.Holdings.AsNoTracking().OrderBy(h => h.CreatedAt).ThenBy(h => h.Id)
                    .Join(db.Repositories, h => h.RepositoryId, r => r.Id, (h, r) => new { r.Name, h.Note, h.Url }).ToListAsync(ct))
                .Select(h => (h.Name, h.Note, h.Url)).ToArray();
        }

        const string original = """[{"repositoryName": "A", "note": "original", "url": "https://example.org/a"}, {"repositoryName": "B"}]""";
        Assert.NotEqual(true, (await LoadAsync(original)).IsError);
        Assert.Equal([("A", "original", "https://example.org/a"), ("B", null, null)], await HoldingsAsync());

        Assert.Equal(2, await testDb.CountAsync("""SELECT count(*) FROM "Holdings" """, ct));
    }

    [Fact]
    public async Task A_bundle_gives_its_citation_a_copy_at_each_repository()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);

        McpClientTool tool = Assert.Single(await client.ListToolsAsync(cancellationToken: ct), t => t.Name == "add_citation");
        Assert.Contains("repositories", tool.ProtocolTool.InputSchema.GetProperty("properties").GetProperty("citation").GetRawText(), StringComparison.Ordinal);

        Guid parishId;
        await using (KapwaDbContext db = new TestDatabase(connectionString).CreateDbContext())
        {
            Repository parish = new() { Name = "Parish of Maribojoc", CreatedAt = DateTimeOffset.UtcNow };
            db.Repositories.Add(parish);
            await db.SaveChangesAsync(ct);
            parishId = parish.Id;
        }

        Task<JsonElement> LoadAsync(string copies, string? citationLocator = "f. 3, no. 85") =>
            McpTestClient.CallOkAsync(
                client,
                "add_citation",
                $$$"""
                {
                  "source": {"title": "Register Copies"},
                  "citation": {"locator": {{{JsonSerializer.Serialize(citationLocator)}}}, "repositories": {{{copies}}}},
                  "names": [{"ref": "a", "nameAsWritten": "Ana", "person": {"nameAsWritten": "Ana"}}]
                }
                """,
                ct);

        const string familySearch = """{"repositoryName": "FamilySearch", "url": "https://fs.example/a"}""";
        const string parishCopy = """{"repositoryName": "Parish of Maribojoc", "locator": "p. 12", "url": "https://parish.example/85"}""";

        async Task<(string Repository, string? Locator, string? Url)[]> CopiesAsync()
        {
            using IServiceScope scope = factory.Services.CreateScope();
            KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
            return (await db.CitationHoldings.AsNoTracking()
                    .Join(db.Holdings, c => c.HoldingId, h => h.Id, (c, h) => new { c, h.RepositoryId })
                    .Join(db.Repositories, x => x.RepositoryId, r => r.Id, (x, r) => new { r.Name, x.c.Locator, x.c.Url })
                    .OrderBy(x => x.Name).ToListAsync(ct))
                .Select(x => (x.Name, x.Locator, x.Url)).ToArray();
        }

        async Task<(string Repository, string? Note, string? Url)[]> HoldingsAsync()
        {
            using IServiceScope scope = factory.Services.CreateScope();
            KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
            return (await db.Holdings.AsNoTracking()
                    .Join(db.Repositories, h => h.RepositoryId, r => r.Id, (h, r) => new { r.Name, h.Note, h.Url }).OrderBy(x => x.Name).ToListAsync(ct))
                .Select(h => (h.Name, h.Note, h.Url)).ToArray();
        }

        // The first load makes the missing repository, both holdings and both copies.
        await LoadAsync($"[{familySearch}, {parishCopy}]");
        Assert.Equal([("FamilySearch", null, "https://fs.example/a"), ("Parish of Maribojoc", "p. 12", "https://parish.example/85")], await CopiesAsync());
        Assert.Equal([("FamilySearch", null, null), ("Parish of Maribojoc", null, null)], await HoldingsAsync());
        Assert.Equal(2, await new TestDb(connectionString).CountAsync("""SELECT count(*) FROM "Repositories" """, ct));
        using (IServiceScope scope = factory.Services.CreateScope())
        {
            KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
            Assert.True(await db.Holdings.AnyAsync(h => h.RepositoryId == parishId, ct));
        }
    }

    [Fact]
    public async Task A_fresh_instance_takes_a_citation_with_no_call_before_it()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);

        JsonElement bundle = await McpTestClient.CallOkAsync(
            client,
            "add_citation",
            """
            {
              "source": {"title": "Register"},
              "citation": {"locator": "no. 1"},
              "names": [{"ref": "a", "nameAsWritten": "Ana", "person": {"nameAsWritten": "Ana"}}]
            }
            """,
            ct);
        Guid citationId = bundle.GetProperty("citationId").GetGuid();
        Guid personId = bundle.GetProperty("names")[0].GetProperty("personId").GetGuid();

        JsonElement person = await McpTestClient.GetPersonAsync(client, personId, ct);

        Assert.Equal(personId, person.GetProperty("id").GetGuid());
        Assert.Equal(citationId, Assert.Single(person.GetProperty("namedIn").EnumerateArray()).GetProperty("citationId").GetGuid());
    }

    [Fact]
    public async Task Add_source_bundle_loads_a_source_citation_names_facts_and_relationships_as_one_batch()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);

        CallToolResult result = await McpTestClient.CallJsonAsync(client, "add_citation", Bundle(), ct);

        Assert.NotEqual(true, result.IsError);
        JsonElement content = result.StructuredContent!.Value;
        Guid batchId = content.GetProperty("batchId").GetGuid();
        Guid sourceId = content.GetProperty("sourceId").GetGuid();
        Guid citationId = content.GetProperty("citationId").GetGuid();
        JsonElement names = content.GetProperty("names");
        Assert.Equal(["kid", "dad", "gp"], names.EnumerateArray().Select(r => r.GetProperty("ref").GetString()));
        Guid gpId = names[2].GetProperty("id").GetGuid();
        Guid factId = Assert.Single(content.GetProperty("facts").EnumerateArray()).GetProperty("factId").GetGuid();
        Guid relationshipId = Assert.Single(content.GetProperty("relationships").EnumerateArray()).GetProperty("relationshipId").GetGuid();

        using IServiceScope scope = factory.Services.CreateScope();
        KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
        Source source = await db.Set<Source>().SingleAsync(s => s.Id == sourceId, ct);
        Assert.Equal("Register of Maribojoc", source.Notes);
        Citation citation = await db.Set<Citation>().SingleAsync(c => c.Id == citationId, ct);
        Assert.Equal("Fee P 0.30", citation.Notes);
        Assert.Equal("f. 3v, no. 12", citation.Locator);
        Assert.Equal(source.Id, citation.SourceId);
        Assert.Equal("baptism", (await db.Set<Fact>().SingleAsync(f => f.Id == factId, ct)).Type);
        CitationName godparent = await db.Set<CitationName>().SingleAsync(n => n.Notes == "madrina", ct);
        Assert.Equal(gpId, godparent.Id);
        Assert.Null(godparent.PersonId);
        Assert.Equal(2, await db.Set<CitationLink>().CountAsync(l => l.CitationId == citationId, ct));

        List<AuditEntry> audit = await db.AuditEntries.Where(a => a.BatchId == batchId).ToListAsync(ct);
        Assert.Equal(14, audit.Count);
        Assert.All(audit, a => Assert.Equal(1, a.VersionAfter));
    }

    [Fact]
    public async Task Add_source_bundle_refuses_malformed_bundles_and_writes_nothing()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        TestDb testDb = new(connectionString);
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);

        CallToolResult first = await McpTestClient.CallJsonAsync(client, "add_citation", Bundle(), ct);
        Assert.NotEqual(true, first.IsError);
        string sourceId = first.StructuredContent!.Value.GetProperty("sourceId").GetString()!;

        async Task AssertRefusedAsync(string bundle, string code)
        {
            CallToolResult refused = await McpTestClient.CallJsonAsync(client, "add_citation", bundle, ct);
            Assert.True(refused.IsError);
            Assert.StartsWith(code, McpTestClient.Text(refused));
        }

        CallToolResult second = await McpTestClient.CallJsonAsync(client, "add_citation", Bundle(sourceId, locator: "\"no. 13\""), ct);
        Assert.NotEqual(true, second.IsError);
        Assert.Equal(sourceId, second.StructuredContent!.Value.GetProperty("sourceId").GetString());

        long[] before = await testDb.CountRecordRowsAsync(ct, withAudit: true);
        await AssertRefusedAsync(Bundle(sourceId, locator: "\"no. 15\"", bothSources: true), "invalid_bundle");
        await AssertRefusedAsync(Bundle(locator: "\"no. 15\"", neitherSource: true), "invalid_bundle");
        await AssertRefusedAsync(Bundle(locator: "\"no. 15\"", sourceTitle: " "), "invalid_text");
        await AssertRefusedAsync(Bundle(sourceId, locator: "\"no. 16\"", factType: "christening"), "unknown_type");
        await AssertRefusedAsync(Bundle(sourceId, locator: "\"no. 16\"", factType: "marital_status"), "unknown_type");
        await AssertRefusedAsync(Bundle(sourceId, locator: "\"no. 17\"", secondRole: "sponsor"), "unknown_role");
        await AssertRefusedAsync(Bundle(sourceId, locator: "\"no. 19\"", factName: "nobody"), "unknown_ref");
        await AssertRefusedAsync(Bundle(sourceId, locator: "\"no. 20\"", nameRef: "ki\u0000d"), "invalid_text");
        await AssertRefusedAsync(Bundle(sourceId, locator: "\"no. 21\"", nameRef: ""), "invalid_text");
        await AssertRefusedAsync(Bundle(sourceId, locator: "\"no. 21\"", nameRef: "dad"), "duplicate_ref");
        await AssertRefusedAsync(Bundle(sourceId, locator: "\"no. 21\"", relationshipTo: "dad"), "invalid_participants");

        static string With(string bundle, Action<JsonObject> edit)
        {
            JsonObject root = JsonNode.Parse(bundle)!.AsObject();
            edit(root);
            return root.ToJsonString();
        }

        string valid = Bundle(sourceId, locator: "\"no. 22\"");
        await AssertRefusedAsync(With(valid, b => b["citation"] = null), "invalid_bundle");
        await AssertRefusedAsync(With(valid, b => b["names"]!.AsArray().Add(null)), "invalid_bundle");
        await AssertRefusedAsync(With(valid, b => b["facts"]!.AsArray().Add(null)), "invalid_bundle");
        await AssertRefusedAsync(With(valid, b => b["relationships"]!.AsArray().Add(null)), "invalid_bundle");
        await AssertRefusedAsync(With(valid, b => b["facts"]![0]!.AsObject().Remove("participants")), "invalid_participants");
        await AssertRefusedAsync(With(valid, b => b["facts"]![0]!["participants"]!.AsArray().Add(null)), "invalid_participants");
        Assert.Equal(before, await testDb.CountRecordRowsAsync(ct, withAudit: true));

        Assert.Equal(2, await testDb.CountAsync("""SELECT count(*) FROM "Citations" """, ct));
    }

    [Fact]
    public async Task A_new_source_with_the_title_of_another_is_a_source_of_its_own()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);

        static string Load(string url, string notes) =>
            $$$"""
            {
              "source": {"title": "Register T", "notes": {{{JsonSerializer.Serialize(notes)}}}, "holdings": [{"repositoryName": "Archive", "note": {{{JsonSerializer.Serialize(notes)}}}}]},
              "citation": {"locator": "no. 1", "repositories": [{"repositoryName": "Archive", "url": {{{JsonSerializer.Serialize(url)}}}}]},
              "names": [{"ref": "a", "nameAsWritten": "Ana", "person": {"nameAsWritten": "Ana"}}]
            }
            """;

        JsonElement first = await McpTestClient.CallOkAsync(client, "add_citation", Load("https://example.org/t/1", "first notes"), ct);
        JsonElement second = await McpTestClient.CallOkAsync(client, "add_citation", Load("https://example.org/t/2", "second notes"), ct);

        Guid firstSource = first.GetProperty("sourceId").GetGuid();
        Guid secondSource = second.GetProperty("sourceId").GetGuid();
        Assert.NotEqual(firstSource, secondSource);
        await InTreeAsync(factory, async db =>
        {
            Source kept = await db.Sources.SingleAsync(s => s.Id == firstSource, ct);
            Assert.Equal("first notes", kept.Notes);
            Holding holding = await db.Holdings.SingleAsync(h => h.SourceId == firstSource, ct);
            Assert.Equal("first notes", holding.Note);
            Assert.Equal(2, await db.Sources.CountAsync(s => s.Title == "Register T", ct));
            return 0;
        });
    }

    // A citation of the new shape: three names (a new person, a person found by FamilySearch ID, nobody), a baptism fact, a fact that
    // points at an existing birth, and a parent-child relationship.
    private static string CitationJson(Guid birth, Action<JsonObject>? edit = null)
    {
        JsonObject root = JsonNode.Parse($$$$"""
            {
              "source": {"title": "Register N"},
              "citation": {"locator": "no. 1", "repositories": [{"repositoryName": "FamilySearch", "url": "https://records.example/n"}]},
              "names": [
                {"ref": "ana", "nameAsWritten": "Ana", "person": {"nameAsWritten": "Ana"}},
                {"ref": "luis", "nameAsWritten": "Luis", "notes": "padrino", "person": {"nameAsWritten": "Luis", "externalId": {"system": "familysearch", "value": "TEST-002"}}},
                {"ref": "pedro", "nameAsWritten": "Pedro"}
              ],
              "facts": [
                {"type": "baptism", "date": "1917", "participants": [{"name": "ana", "role": "child"}]},
                {"factId": "{{{{birth}}}}", "date": "1890"}
              ],
              "relationships": [{"kind": "parent_child", "from": "luis", "to": "ana"}]
            }
            """)!.AsObject();
        edit?.Invoke(root);
        return root.ToJsonString();
    }

    private static async Task<Guid> CreateBirthAsync(McpClient client, CancellationToken ct)
    {
        Guid zeta = await McpTestClient.CreatePersonAsync(client, "Zeta", ct);
        JsonElement birth = await McpTestClient.CallOkAsync(
            client,
            "create_fact",
            $$$"""{"type": "birth", "date": "abt 1891", "participants": [{"personId": "{{{zeta}}}", "role": "child"}]}""",
            ct);
        return birth.GetProperty("factId").GetGuid();
    }

    [Fact]
    public async Task A_bundle_that_gives_a_value_to_a_birth_it_points_at_is_refused()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid birth = await CreateBirthAsync(client, ct);

        await McpTestClient.AssertRefusedAsync(
            client, "add_citation", CitationJson(birth, root => root["facts"]![1]!["value"] = "x"), "invalid_value", ct);

        Assert.Equal(0, await new TestDb(connectionString).CountAsync("""SELECT count(*) FROM "Facts" WHERE "Id" = @id AND "Value" IS NOT NULL""", ct, ("id", birth)));
    }

    [Fact]
    public async Task A_bundle_writes_notes_on_what_it_creates()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);

        JsonObject fact = new()
        {
            ["type"] = "occupation",
            ["value"] = "one",
            ["factNotes"] = "a",
            ["participants"] = new JsonArray(new JsonObject { ["name"] = "a", ["role"] = "subject" }),
        };
        string bundle = new JsonObject
        {
            ["source"] = new JsonObject { ["title"] = "Register N" },
            ["citation"] = new JsonObject
            {
                ["locator"] = "no. 1",
                ["repositories"] = new JsonArray(new JsonObject { ["repositoryName"] = "FamilySearch", ["url"] = "https://records.example/n" }),
            },
            ["names"] = new JsonArray(
                new JsonObject { ["ref"] = "a", ["nameAsWritten"] = "Ana", ["person"] = new JsonObject { ["nameAsWritten"] = "Ana" } },
                new JsonObject { ["ref"] = "b", ["nameAsWritten"] = "Luis", ["person"] = new JsonObject { ["nameAsWritten"] = "Luis" } }),
            ["facts"] = new JsonArray(fact),
            ["relationships"] = new JsonArray(new JsonObject { ["kind"] = "parent_child", ["from"] = "b", ["to"] = "a", ["relationshipNotes"] = "b" }),
        }.ToJsonString();

        JsonElement loaded = await McpTestClient.CallOkAsync(client, "add_citation", bundle, ct);
        Guid ana = loaded.GetProperty("names")[0].GetProperty("personId").GetGuid();

        JsonElement read = await McpTestClient.GetPersonAsync(client, ana, ct);
        JsonElement storedFact = Assert.Single(read.GetProperty("facts").EnumerateArray());
        JsonElement storedRelationship = Assert.Single(read.GetProperty("relationships").EnumerateArray());
        Assert.Equal("a", storedFact.GetProperty("untrusted").GetProperty("notes").GetString());
        Assert.Equal("b", storedRelationship.GetProperty("untrusted").GetProperty("notes").GetString());
        Assert.Equal("one", storedFact.GetProperty("untrusted").GetProperty("value").GetString());
    }

    private static string NamesBundle(string names, string? extra = null, string locator = "\"no. 1\"") =>
        $$$"""
            {
              "source": {"title": "Register B"},
              "citation": {"locator": {{{locator}}}},
              "names": {{{names}}}{{{(extra is null ? "" : ", " + extra)}}}
            }
            """;

    [Fact]
    public async Task A_bundle_lists_the_names_of_a_citation_and_links_or_creates_their_people()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        TestDb testDb = new(connectionString);
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid ana = await McpTestClient.CreatePersonAsync(client, "Ana", ct);
        long batchesBefore = await testDb.CountAsync("""SELECT count(DISTINCT "BatchId") FROM "AuditEntries" """, ct);

        string names = $$$$"""
            [
              {"ref": "ana", "nameAsWritten": "Ana", "personId": "{{{{ana}}}}"},
              {"ref": "luis", "nameAsWritten": "Luis", "person": {"nameAsWritten": "Luis", "externalId": {"system": "familysearch", "value": "TEST-001"}}},
              {"ref": "luys", "nameAsWritten": "Luys", "person": {"nameAsWritten": "Luys", "externalId": {"system": "familysearch", "value": "TEST-001"}}},
              {"ref": "pedro", "nameAsWritten": "Pedro"}
            ]
            """;
        JsonElement result = await McpTestClient.CallOkAsync(client, "add_citation", NamesBundle(names), ct);

        JsonElement loaded = result.GetProperty("names");
        Assert.Equal(["ana", "luis", "luys", "pedro"], loaded.EnumerateArray().Select(n => n.GetProperty("ref").GetString()));
        Assert.Equal(4, loaded.EnumerateArray().Select(n => n.GetProperty("id").GetGuid()).Distinct().Count());
        Assert.Equal(ana, loaded[0].GetProperty("personId").GetGuid());
        Guid luis = loaded[1].GetProperty("personId").GetGuid();
        Assert.NotEqual(ana, luis);
        Assert.Equal(luis, loaded[2].GetProperty("personId").GetGuid());
        Assert.False(loaded[3].TryGetProperty("personId", out JsonElement pedro) && pedro.ValueKind != JsonValueKind.Null);

        Assert.Equal(luis, await McpTestClient.FindPersonByExternalIdAsync(client, "TEST-001", ct));

        Assert.Equal(batchesBefore + 1, await testDb.CountAsync("""SELECT count(DISTINCT "BatchId") FROM "AuditEntries" """, ct));
        Assert.Equal(2, await testDb.CountAsync("""SELECT count(*) FROM "Persons" """, ct));

        long[] counts = await testDb.CountRecordRowsAsync(ct, withAudit: true);
        string other = """[{"ref": "x", "nameAsWritten": "X", "personId": "00000000-0000-0000-0000-000000000001", "person": {"nameAsWritten": "X"}}]""";
        await McpTestClient.AssertRefusedAsync(client, "add_citation", NamesBundle(other, locator: "\"no. 2\""), "invalid_name", ct);
        await McpTestClient.AssertRefusedAsync(client, "add_citation", NamesBundle("""[null]""", locator: "\"no. 4\""), "invalid_bundle", ct);
        await McpTestClient.AssertRefusedAsync(client, "add_citation", NamesBundle("""[{"ref": ""}]""", locator: "\"no. 5\""), "invalid_text", ct);
        await McpTestClient.AssertRefusedAsync(client, "add_citation", NamesBundle("""[{"ref": "a"}, {"ref": "a"}]""", locator: "\"no. 6\""), "duplicate_ref", ct);
        Assert.Equal(counts, await testDb.CountRecordRowsAsync(ct, withAudit: true));
    }

    private static string CitationBundle(string locator, string names, string? facts = null, string? relationships = null) =>
        $$$"""
            {
              "source": {"title": "Register C"},
              "citation": {"locator": "{{{locator}}}"},
              "names": {{{names}}}{{{(facts is null ? "" : ", \"facts\": " + facts)}}}{{{(relationships is null ? "" : ", \"relationships\": " + relationships)}}}
            }
            """;

    private static async Task<T> InTreeAsync<T>(KapwaApiFactory factory, Func<KapwaDbContext, Task<T>> read)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
        return await read(db);
    }

    [Fact]
    public async Task A_bundle_states_facts_and_relationships_that_each_cite_the_citation()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);

        JsonElement result = await McpTestClient.CallOkAsync(
            client,
            "add_citation",
            CitationBundle(
                "1",
                """[{"ref": "ana", "nameAsWritten": "Ana", "person": {"nameAsWritten": "Ana"}}, {"ref": "rosa", "nameAsWritten": "Rosa", "person": {"nameAsWritten": "Rosa"}}]""",
                """[{"type": "baptism", "date": "1890", "participants": [{"name": "ana", "role": "child"}]}]""",
                """[{"kind": "parent_child", "from": "rosa", "to": "ana"}]"""),
            ct);

        Guid citationId = result.GetProperty("citationId").GetGuid();
        Guid factId = result.GetProperty("facts")[0].GetProperty("factId").GetGuid();
        Guid relationshipId = result.GetProperty("relationships")[0].GetProperty("relationshipId").GetGuid();
        Assert.True(result.GetProperty("facts")[0].GetProperty("created").GetBoolean());
        Assert.True(result.GetProperty("relationships")[0].GetProperty("created").GetBoolean());

        await InTreeAsync(factory, async db =>
        {
            Fact fact = await db.Facts.SingleAsync(ct);
            Assert.Equal(factId, fact.Id);
            Assert.Equal("baptism", fact.Type);
            Assert.Equal("1890", fact.Date);
            Assert.Single(await db.FactParticipants.Where(p => p.FactId == fact.Id).ToListAsync(ct));
            Relationship relationship = await db.Relationships.SingleAsync(ct);
            Assert.Equal(relationshipId, relationship.Id);
            Assert.Equal("birth", relationship.RelationshipType);
            Assert.Null(relationship.Status);

            List<CitationLink> links = await db.CitationLinks.OrderBy(l => l.Id).ToListAsync(ct);
            Assert.Equal(2, links.Count);
            Assert.All(links, l => Assert.Equal(citationId, l.CitationId));
            Assert.All(links, l => Assert.True(l.CreatedTarget));
            Assert.Single(links, l => l.FactId == factId);
            Assert.Single(links, l => l.RelationshipId == relationshipId);
            return 0;
        });
    }

    [Fact]
    public async Task A_load_states_a_military_service_and_a_later_one_fills_only_its_blanks()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid laur = await McpTestClient.CreatePlaceAsync(client, "Laur", null, ct);

        JsonElement first = await McpTestClient.CallOkAsync(
            client,
            "add_citation",
            CitationBundle(
                "1",
                """[{"ref": "ana", "person": {"nameAsWritten": "Ana"}}]""",
                $$$"""
                [{"type": "military_service", "militaryForce": "Luzon Guerrilla Army Forces", "unit": "Squadron 203",
                  "date": "bet 1 Nov 1943 and 15 Jan 1945", "placeId": "{{{laur}}}", "participants": [{"name": "ana", "role": "subject"}]}]
                """),
            ct);
        Guid factId = first.GetProperty("facts")[0].GetProperty("factId").GetGuid();
        Guid ana = first.GetProperty("names")[0].GetProperty("personId").GetGuid();

        async Task AssertReadAsync(Guid citationId, string? rank)
        {
            JsonElement fact = Assert.Single((await McpTestClient.GetPersonAsync(client, ana, ct)).GetProperty("facts").EnumerateArray());
            JsonElement citation = await McpTestClient.CallOkAsync(client, "get_citation", $$$"""{"citationId": "{{{citationId}}}"}""", ct);
            JsonElement cited = Assert.Single(citation.GetProperty("cites").EnumerateArray()).GetProperty("fact");
            foreach (JsonElement read in new[] { fact, cited })
            {
                Assert.Equal("Luzon Guerrilla Army Forces", TestReads.UntrustedText(read, "militaryForce"));
                Assert.Equal("Squadron 203", TestReads.UntrustedText(read, "unit"));
                Assert.Equal(rank, TestReads.UntrustedText(read, "rank"));
                Assert.Equal("bet 1 Nov 1943 and 15 Jan 1945", read.GetProperty("date").GetProperty("normalized").GetString());
                Assert.Equal(laur, read.GetProperty("place").GetProperty("id").GetGuid());
            }
        }

        await AssertReadAsync(first.GetProperty("citationId").GetGuid(), null);

        JsonElement second = await McpTestClient.CallOkAsync(
            client,
            "add_citation",
            CitationBundle(
                "2",
                $$$"""[{"ref": "ana", "personId": "{{{ana}}}"}]""",
                $$$"""[{"factId": "{{{factId}}}", "unit": "Squadron 200", "rank": "Private"}]"""),
            ct);
        Assert.Equal(["rank"], second.GetProperty("facts")[0].GetProperty("filled").EnumerateArray().Select(f => f.GetString()));
        await AssertReadAsync(second.GetProperty("citationId").GetGuid(), "Private");
        JsonElement service = Assert.Single((await McpTestClient.GetPersonAsync(client, ana, ct)).GetProperty("facts").EnumerateArray());
        Assert.Equal(2, service.GetProperty("citations").GetArrayLength());

        Guid birth = await McpTestClient.AddFactAsync(client, "birth", "child", ana, "1920", ct);
        await McpTestClient.AssertRefusedAsync(
            client,
            "add_citation",
            CitationBundle("3", $$$"""[{"ref": "ana", "personId": "{{{ana}}}"}]""", $$$"""[{"factId": "{{{birth}}}", "rank": "Private"}]"""),
            "invalid_value",
            ct);
    }

    [Fact]
    public async Task A_fact_that_points_at_an_existing_one_adds_a_citation_and_fills_only_its_blanks()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid ana = await McpTestClient.CreatePersonAsync(client, "Ana", ct);
        Guid loon = await McpTestClient.CreatePlaceAsync(client, "Loon", null, ct);
        Guid birth = (await McpTestClient.CallOkAsync(
            client,
            "create_fact",
            $$$"""{"type": "death", "date": "abt 1891", "participants": [{"personId": "{{{ana}}}", "role": "subject"}]}""",
            ct)).GetProperty("factId").GetGuid();

        JsonElement result = await McpTestClient.CallOkAsync(
            client,
            "add_citation",
            CitationBundle(
                "1",
                $$$"""[{"ref": "ana", "personId": "{{{ana}}}"}]""",
                $$$"""
                [{"factId": "{{{birth}}}", "date": "1890", "placeId": "{{{loon}}}", "value": "x"}]
                """),
            ct);

        Assert.Equal([birth], result.GetProperty("facts").EnumerateArray().Select(f => f.GetProperty("factId").GetGuid()));
        Assert.All(result.GetProperty("facts").EnumerateArray(), f => Assert.False(f.GetProperty("created").GetBoolean()));
        await InTreeAsync(factory, async db =>
        {
            Fact fact = await db.Facts.SingleAsync(ct);
            Assert.Equal("abt 1891", fact.Date);
            Assert.Equal(loon, fact.PlaceId);
            Assert.Equal("x", fact.Value);
            CitationLink link = await db.CitationLinks.SingleAsync(ct);
            Assert.Equal(birth, link.FactId);
            Assert.False(link.CreatedTarget);
            return 0;
        });
    }

    [Fact]
    public async Task Two_citations_that_state_one_relationship_cite_one_row()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid ana = await McpTestClient.CreatePersonAsync(client, "Ana", ct);
        Guid rosa = await McpTestClient.CreatePersonAsync(client, "Rosa", ct);
        string names = $$$"""[{"ref": "ana", "personId": "{{{ana}}}"}, {"ref": "rosa", "personId": "{{{rosa}}}"}]""";

        JsonElement first = await McpTestClient.CallOkAsync(
            client, "add_citation", CitationBundle("1", names, relationships: """[{"kind": "parent_child", "from": "rosa", "to": "ana"}]"""), ct);
        JsonElement second = await McpTestClient.CallOkAsync(
            client,
            "add_citation",
            CitationBundle("2", names, relationships: """[{"kind": "parent_child", "from": "rosa", "to": "ana"}, {"kind": "parent_child", "from": "ana", "to": "rosa"}]"""),
            ct);

        Guid shared = first.GetProperty("relationships")[0].GetProperty("relationshipId").GetGuid();
        Assert.True(first.GetProperty("relationships")[0].GetProperty("created").GetBoolean());
        Assert.Equal(shared, second.GetProperty("relationships")[0].GetProperty("relationshipId").GetGuid());
        Assert.False(second.GetProperty("relationships")[0].GetProperty("created").GetBoolean());
        Guid reverse = second.GetProperty("relationships")[1].GetProperty("relationshipId").GetGuid();
        Assert.NotEqual(shared, reverse);
        Assert.True(second.GetProperty("relationships")[1].GetProperty("created").GetBoolean());

        await InTreeAsync(factory, async db =>
        {
            Assert.Equal(2, await db.Relationships.CountAsync(ct));
            Relationship row = await db.Relationships.SingleAsync(r => r.Id == shared, ct);
            Assert.Equal(rosa, row.FromPersonId);
            Assert.Equal(ana, row.ToPersonId);
            Assert.Equal(2, await db.CitationLinks.CountAsync(l => l.RelationshipId == shared, ct));
            Assert.Equal(1, await db.CitationLinks.CountAsync(l => l.RelationshipId == reverse, ct));
            return 0;
        });
    }

    [Fact]
    public async Task A_marriage_needs_two_different_spouses_and_every_other_fact_one_person()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        TestDb testDb = new(connectionString);
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid ana = await McpTestClient.CreatePersonAsync(client, "Ana", ct);
        Guid luis = await McpTestClient.CreatePersonAsync(client, "Luis", ct);
        string names = $$$"""[{"ref": "ana", "personId": "{{{ana}}}"}, {"ref": "ana2", "personId": "{{{ana}}}"}, {"ref": "luis", "personId": "{{{luis}}}"}, {"ref": "nobody"}]""";
        long[] before = await testDb.CountRecordRowsAsync(ct, withAudit: true);

        async Task RefusedAsync(string facts, string code, string locator)
        {
            await McpTestClient.AssertRefusedAsync(client, "add_citation", CitationBundle(locator, names, facts), code, ct);
            Assert.Equal(before, await testDb.CountRecordRowsAsync(ct, withAudit: true));
        }

        await RefusedAsync("""[{"type": "marriage", "participants": [{"name": "ana", "role": "spouse"}]}]""", "invalid_participants", "1");
        await RefusedAsync("""[{"type": "marriage", "participants": [{"name": "ana", "role": "spouse"}, {"name": "ana2", "role": "spouse"}]}]""", "invalid_participants", "2");
        await RefusedAsync("""[{"type": "marriage", "participants": [{"name": "ana", "role": "spouse"}, {"name": "luis", "role": "child"}]}]""", "invalid_participants", "3");
        await RefusedAsync("""[{"type": "baptism", "participants": [{"name": "ana", "role": "child"}, {"name": "luis", "role": "child"}]}]""", "invalid_participants", "4");
        await RefusedAsync("""[{"type": "baptism", "participants": [{"name": "nobody", "role": "child"}]}]""", "participant_not_linked", "5");
        await RefusedAsync("""[{"type": "baptism", "participants": [{"name": "ghost", "role": "child"}]}]""", "unknown_ref", "6");
        await RefusedAsync($$$"""[{"type": "baptism", "factId": "{{{Guid.NewGuid()}}}", "participants": [{"name": "ana", "role": "child"}]}]""", "invalid_fact", "7");
        await RefusedAsync("""[{"type": "baptism"}]""", "invalid_participants", "8");
        await RefusedAsync("""[{"value": "x"}]""", "invalid_fact", "9");
        Guid twice = Guid.NewGuid();
        await RefusedAsync($$$"""[{"factId": "{{{twice}}}"}, {"factId": "{{{twice}}}"}]""", "already_cited", "10");
        await RefusedAsync($$$"""[{"factId": "{{{Guid.NewGuid()}}}"}]""", "record_not_found", "11");
        await McpTestClient.AssertRefusedAsync(
            client,
            "add_citation",
            CitationBundle("12", names, "[]", """[{"kind": "parent_child", "from": "luis", "to": "ana"}, {"kind": "parent_child", "from": "luis", "to": "ana"}]"""),
            "already_cited",
            ct);
        Assert.Equal(before, await testDb.CountRecordRowsAsync(ct, withAudit: true));
        await RefusedAsync("""[null]""", "invalid_bundle", "13");
        await RefusedAsync("""[{"type": "baptism", "participants": [null]}]""", "invalid_participants", "14");
        await RefusedAsync("""[{"type": "wedding", "participants": [{"name": "ana", "role": "child"}]}]""", "unknown_type", "17");
        await RefusedAsync("""[{"type": "baptism", "participants": [{"name": "ana", "role": "mayor"}]}]""", "unknown_role", "18");

        JsonElement marriage = await McpTestClient.CallOkAsync(
            client,
            "add_citation",
            CitationBundle("19", names, """[{"type": "marriage", "participants": [{"name": "ana", "role": "spouse"}, {"name": "luis", "role": "spouse"}]}]"""),
            ct);
        Guid factId = marriage.GetProperty("facts")[0].GetProperty("factId").GetGuid();
        await InTreeAsync(factory, async db =>
        {
            List<FactParticipant> participants = await db.FactParticipants.Where(p => p.FactId == factId).ToListAsync(ct);
            Assert.Equal([ana, luis], participants.Select(p => p.PersonId).Order());
            Assert.All(participants, p => Assert.Equal("spouse", p.Role));
            return 0;
        });
    }

    [Fact]
    public async Task A_fact_an_item_points_at_takes_its_notes_only_when_it_has_none()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid zeta = await McpTestClient.CreatePersonAsync(client, "Zeta", ct);
        JsonElement birth = await McpTestClient.CallOkAsync(
            client,
            "create_fact",
            $$$"""{"type": "birth", "date": "abt 1891", "participants": [{"personId": "{{{zeta}}}", "role": "child"}]}""",
            ct);
        Guid factId = birth.GetProperty("factId").GetGuid();

        async Task PointAsync(string locator, string notes) => await McpTestClient.CallOkAsync(
            client,
            "add_citation",
            $$$"""
            {
              "source": {"title": "Register P"},
              "citation": {"locator": "{{{locator}}}"},
              "names": [{"ref": "z", "nameAsWritten": "Zeta", "personId": "{{{zeta}}}"}],
              "facts": [{"factId": "{{{factId}}}", "factNotes": "{{{notes}}}"}]
            }
            """,
            ct);

        async Task<string?> NotesAsync()
        {
            JsonElement read = await McpTestClient.GetPersonAsync(client, zeta, ct);
            JsonElement fact = Assert.Single(read.GetProperty("facts").EnumerateArray());
            return fact.TryGetProperty("untrusted", out JsonElement untrusted) && untrusted.TryGetProperty("notes", out JsonElement notes) ? notes.GetString() : null;
        }

        Assert.Null(await NotesAsync());
        await PointAsync("1", "x");
        Assert.Equal("x", await NotesAsync());
        await PointAsync("2", "y");
        Assert.Equal("x", await NotesAsync());
    }

    [Fact]
    public async Task A_couple_relationship_is_refused_and_a_relationship_needs_no_kind()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid ana = await McpTestClient.CreatePersonAsync(client, "Ana", ct);
        Guid rosa = await McpTestClient.CreatePersonAsync(client, "Rosa", ct);
        string names = $$$"""[{"ref": "ana", "personId": "{{{ana}}}"}, {"ref": "rosa", "personId": "{{{rosa}}}"}]""";

        await McpTestClient.AssertRefusedAsync(
            client, "add_citation", CitationBundle("1", names, relationships: """[{"kind": "couple", "from": "rosa", "to": "ana"}]"""), "invalid_value", ct);
        Assert.Empty((await McpTestClient.GetPersonAsync(client, rosa, ct)).GetProperty("relationships").EnumerateArray());

        await McpTestClient.CallOkAsync(
            client, "add_citation", CitationBundle("1", names, relationships: """[{"from": "rosa", "to": "ana"}]"""), ct);
        JsonElement parent = Assert.Single((await McpTestClient.GetPersonAsync(client, rosa, ct)).GetProperty("relationships").EnumerateArray());
        Assert.Equal("parent", parent.GetProperty("role").GetString());
        JsonElement child = Assert.Single((await McpTestClient.GetPersonAsync(client, ana, ct)).GetProperty("relationships").EnumerateArray());
        Assert.Equal("child", child.GetProperty("role").GetString());

        await McpTestClient.CallOkAsync(
            client, "add_citation", CitationBundle("2", names, relationships: """[{"kind": "parent_child", "from": "rosa", "to": "ana"}]"""), ct);
        await InTreeAsync(factory, async db =>
        {
            Assert.Equal(1, await db.Relationships.CountAsync(ct));
            Assert.Equal(2, await db.CitationLinks.CountAsync(l => l.RelationshipId != null, ct));
            return 0;
        });
    }

    [Fact]
    public async Task Add_citation_keeps_a_role_given_on_a_name()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);

        string bundle = new JsonObject
        {
            ["source"] = new JsonObject { ["title"] = "Register R" },
            ["citation"] = new JsonObject { ["locator"] = "no. 1" },
            ["names"] = new JsonArray(
                new JsonObject { ["ref"] = "a", ["nameAsWritten"] = "Ana" },
                new JsonObject { ["ref"] = "p", ["nameAsWritten"] = "Fr. Lopez", ["notes"] = "priest", ["role"] = "officiant" }),
        }.ToJsonString();

        JsonElement loaded = await McpTestClient.CallOkAsync(client, "add_citation", bundle, ct);
        JsonElement read = await McpTestClient.CallOkAsync(client, "get_citation", $$$"""{"citationId": "{{{loaded.GetProperty("citationId").GetGuid()}}}"}""", ct);
        JsonElement[] names = read.GetProperty("names").EnumerateArray().OrderBy(n => n.GetProperty("position").GetInt32()).ToArray();
        Assert.False(names[0].TryGetProperty("role", out JsonElement none) && none.ValueKind == JsonValueKind.String);
        Assert.Equal("officiant", names[1].GetProperty("role").GetString());
        Assert.Equal("priest", names[1].GetProperty("untrusted").GetProperty("notes").GetString());
    }

    private static string ExternalIdJson(string value) => $$$"""{"system": "familysearch", "value": "{{{value}}}"}""";

    private static string NewNamed(string reference, string name, string value) =>
        $$$"""{"ref": "{{{reference}}}", "person": {"nameAsWritten": "{{{name}}}", "externalId": {{{ExternalIdJson(value)}}}}}""";

    private static string LinkedNamed(string reference, Guid personId, string value) =>
        $$$"""{"ref": "{{{reference}}}", "personId": "{{{personId}}}", "externalId": {{{ExternalIdJson(value)}}}}""";

    private static async Task<Guid[]> LoadNamesAsync(McpClient client, CancellationToken ct, params string[] names)
    {
        JsonElement loaded = await McpTestClient.CallOkAsync(
            client, "add_citation", $$$"""{"source": {"title": "Register"}, "citation": {}, "names": [{{{string.Join(", ", names)}}}]}""", ct);
        return [.. loaded.GetProperty("names").EnumerateArray().Select(n => n.GetProperty("personId").GetGuid())];
    }

    private static async Task<Guid> CreateCarrierAsync(McpClient client, string name, string value, CancellationToken ct) =>
        (await McpTestClient.CallOkAsync(
            client, "create_person", $$$"""{"nameAsWritten": "{{{name}}}", "externalId": {{{ExternalIdJson(value)}}}}""", ct))
            .GetProperty("personId").GetGuid();

    private static Task<long> CarriersAsync(TestDb testDb, Guid personId, string value) =>
        testDb.CountAsync($"""SELECT count(*) FROM "ExternalIds" WHERE "PersonId" = '{personId}' AND "Value" = '{value}' """, TestContext.Current.CancellationToken);

    [Fact]
    public async Task A_new_person_is_created_whoever_carries_their_external_ID()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        TestDb testDb = new(connectionString);
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid ana = await CreateCarrierAsync(client, "Ana", "PJJW-YBJ", ct);
        JsonElement before = await McpTestClient.GetPersonAsync(client, ana, ct);

        Guid made = Assert.Single(await LoadNamesAsync(client, ct, NewNamed("a", "Anita", "PJJW-YBJ")));

        Assert.NotEqual(ana, made);
        Assert.Equal(1, await CarriersAsync(testDb, made, "PJJW-YBJ"));
        Assert.Equal(before.GetRawText(), (await McpTestClient.GetPersonAsync(client, ana, ct)).GetRawText());
    }

    [Fact]
    public async Task An_external_ID_beside_a_person_is_added_when_they_lack_it_whoever_else_carries_it()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        TestDb testDb = new(connectionString);
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        await CreateCarrierAsync(client, "Ana", "PJJW-YBJ", ct);
        Guid rosa = await McpTestClient.CreatePersonAsync(client, "Rosa", ct);

        Assert.Equal([rosa], await LoadNamesAsync(client, ct, LinkedNamed("a", rosa, "PJJW-YBJ")));
        Assert.Equal(1, await CarriersAsync(testDb, rosa, "PJJW-YBJ"));

        Assert.Equal([rosa], await LoadNamesAsync(client, ct, LinkedNamed("a", rosa, "PJJW-YBJ")));
        Assert.Equal(1, await CarriersAsync(testDb, rosa, "PJJW-YBJ"));
        Assert.Equal(2, await testDb.CountAsync("""SELECT count(*) FROM "ExternalIds" """, ct));
    }

    [Fact]
    public async Task Names_of_one_call_that_give_the_same_external_ID_are_one_person()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        TestDb testDb = new(connectionString);
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid rosa = await McpTestClient.CreatePersonAsync(client, "Rosa", ct);

        Guid[] made = await LoadNamesAsync(client, ct, NewNamed("a", "Luis", "PJJW-YBJ"), NewNamed("b", "Luys", "PJJW-YBJ"));
        Assert.Equal(made[0], made[1]);
        Assert.Equal(1, await CarriersAsync(testDb, made[0], "PJJW-YBJ"));
        Assert.Equal(2, await testDb.CountAsync("""SELECT count(*) FROM "Persons" """, ct));

        Assert.Equal(
            [rosa, rosa],
            await LoadNamesAsync(client, ct, NewNamed("a", "Rosita", "LZ6M-QX4"), LinkedNamed("b", rosa, "LZ6M-QX4")));
        Assert.Equal(1, await CarriersAsync(testDb, rosa, "LZ6M-QX4"));
        Assert.Equal(2, await testDb.CountAsync("""SELECT count(*) FROM "Persons" """, ct));
    }

    [Fact]
    public async Task A_name_gives_the_person_it_links_an_external_ID()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        TestDb testDb = new(connectionString);

        Guid ana = await McpTestClient.CreatePersonAsync(client, "Ana Reyes", ct);
        Guid other = await McpTestClient.CreatePersonAsync(client, "Rosa Cruz", ct);

        static string Load(string names) => $$$"""{"source": {"title": "Register"}, "citation": {}, "names": [{{{names}}}]}""";
        static string Named(Guid id, string value) =>
            $$$"""{"ref": "a", "nameAsWritten": "Ana", "personId": "{{{id}}}", "externalId": {"system": "familysearch", "value": "{{{value}}}"}}""";

        // A second name that gives the same ID through person is the same person.
        JsonElement loaded = await McpTestClient.CallOkAsync(
            client,
            "add_citation",
            Load(Named(ana, "PJJW-YBJ") + """, {"ref": "b", "person": {"nameAsWritten": "Anita", "externalId": {"system": "familysearch", "value": "PJJW-YBJ"}}}"""),
            ct);
        Assert.Equal([ana, ana], loaded.GetProperty("names").EnumerateArray().Select(n => n.GetProperty("personId").GetGuid()));
        Assert.Equal(ana, await McpTestClient.FindPersonByExternalIdAsync(client, "PJJW-YBJ", ct));
        Guid batchId = loaded.GetProperty("batchId").GetGuid();
        Assert.Equal(1, await testDb.CountAsync($"""SELECT count(*) FROM "AuditEntries" WHERE "BatchId" = '{batchId}' AND "RecordType" = 'external_id' """, ct));

        await McpTestClient.CallOkAsync(client, "add_citation", Load(Named(ana, "PJJW-YBJ")), ct);
        Assert.Equal(1, await testDb.CountAsync("""SELECT count(*) FROM "ExternalIds" """, ct));

        long[] counts = await testDb.CountRecordRowsAsync(ct, withAudit: true);
        await McpTestClient.AssertRefusedAsync(client, "add_citation", Load(Named(other, "not an id")), "invalid_value", ct);
        await McpTestClient.AssertRefusedAsync(
            client, "add_citation", Load("""{"ref": "a", "externalId": {"system": "familysearch", "value": "LZ6M-QX4"}}"""), "invalid_name", ct);
        Assert.Equal(counts, await testDb.CountRecordRowsAsync(ct, withAudit: true));

        // Another person can be given the same ID.
        await McpTestClient.CallOkAsync(client, "add_citation", Load(Named(other, "PJJW-YBJ")), ct);
        Assert.Equal(2, await testDb.CountAsync("""SELECT count(*) FROM "ExternalIds" """, ct));
    }

    [Fact]
    public async Task A_fact_is_put_at_a_place_the_call_creates()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        TestDb testDb = new(connectionString);

        Guid ana = await McpTestClient.CreatePersonAsync(client, "Ana Reyes", ct);
        Guid maribojoc = await McpTestClient.CreatePlaceAsync(client, "Maribojoc", null, ct);

        string Load(params string[] places) =>
            $$$"""
            {"source": {"title": "Register"}, "citation": {}, "names": [{"ref": "a", "nameAsWritten": "Ana", "personId": "{{{ana}}}"}],
             "facts": [{{{string.Join(", ", places.Select(p => $$$"""{"type": "residence", "participants": [{"name": "a", "role": "subject"}], {{{p}}}}"""))}}}]}
            """;
        static string New(string[] names, Guid? parentPlaceId) =>
            "\"newPlace\": " + JsonSerializer.Serialize(new { names, parentPlaceId });

        JsonElement loaded = await McpTestClient.CallOkAsync(
            client,
            "add_citation",
            Load(New(["Jandig", "Tinago"], maribojoc), New(["jandig", "Tinago"], maribojoc), New(["Jandig"], maribojoc)),
            ct);

        Guid[] made = [.. loaded.GetProperty("facts").EnumerateArray().Select(f => f.GetProperty("newPlaceId").GetGuid())];
        Assert.Equal(made[0], made[1]);
        Assert.NotEqual(made[0], made[2]);
        Assert.All(loaded.GetProperty("facts").EnumerateArray(), f => Assert.Empty(f.GetProperty("filled").EnumerateArray()));
        Guid batchId = loaded.GetProperty("batchId").GetGuid();
        Assert.Equal(2, await testDb.CountAsync($"""SELECT count(*) FROM "AuditEntries" WHERE "BatchId" = '{batchId}' AND "RecordType" = 'place' """, ct));
        JsonElement tinago = await McpTestClient.CallOkAsync(client, "get_place", $$$"""{"placeId": "{{{made[0]}}}"}""", ct);
        Assert.Equal([made[2], maribojoc], tinago.GetProperty("ancestors").EnumerateArray().Select(a => a.GetProperty("id").GetGuid()));
        Assert.Equal(2, tinago.GetProperty("facts").GetArrayLength());

        long[] counts = await testDb.CountRecordRowsAsync(ct, withAudit: true);
        string[] tooMany = [.. Enumerable.Range(0, 13).Select(i => $"Place {i}")];
        foreach ((string place, string code) in new[]
        {
            (New([], null), "invalid_value"),
            (New(tooMany, null), "invalid_value"),
            (New(["Jandig", " "], null), "invalid_text"),
            (New(["Jandig"], Guid.NewGuid()), "record_not_found"),
            (New(["Jandig"], null) + $", \"placeId\": \"{maribojoc}\"", "invalid_value"),
        })
        {
            await McpTestClient.AssertRefusedAsync(client, "add_citation", Load(place), code, ct);
        }

        Assert.Equal(counts, await testDb.CountRecordRowsAsync(ct, withAudit: true));
    }

    [Fact]
    public async Task A_load_says_what_it_filled()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        TestDb testDb = new(connectionString);

        Guid ana = await McpTestClient.CreatePersonAsync(client, "Ana Reyes", ct);
        Guid birth = await McpTestClient.AddFactAsync(client, "birth", "child", ana, "1890", ct);

        string load = $$$"""
            {"source": {"title": "Register"}, "citation": {}, "names": [{"ref": "a", "nameAsWritten": "Ana", "personId": "{{{ana}}}"}],
             "facts": [{"factId": "{{{birth}}}", "date": "1891", "newPlace": {"names": ["Maribojoc"]}, "factNotes": "From her age."}]}
            """;

        JsonElement first = Assert.Single((await McpTestClient.CallOkAsync(client, "add_citation", load, ct)).GetProperty("facts").EnumerateArray());
        Assert.False(first.GetProperty("created").GetBoolean());
        Assert.Equal(["placeId", "notes"], first.GetProperty("filled").EnumerateArray().Select(f => f.GetString()));
        Assert.True(first.TryGetProperty("newPlaceId", out _));

        JsonElement again = Assert.Single((await McpTestClient.CallOkAsync(client, "add_citation", load, ct)).GetProperty("facts").EnumerateArray());
        Assert.Empty(again.GetProperty("filled").EnumerateArray());
        Assert.False(again.TryGetProperty("newPlaceId", out _));
        Assert.Equal(1, await testDb.CountAsync("""SELECT count(*) FROM "Places" """, ct));
    }
}
