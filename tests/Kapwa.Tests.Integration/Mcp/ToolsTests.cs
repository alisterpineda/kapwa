using System.Text.Json;
using System.Text.RegularExpressions;

using Kapwa.Core;
using Kapwa.Core.Model;

using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

using Xunit;

namespace Kapwa.Tests.Integration.Mcp;

public class ToolsTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Who_am_i_returns_the_user_and_client()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);

        (string firstToken, User firstUser) = await TestTokens.MintAsync(factory, "agent-a");
        await using (McpClient client = await McpTestClient.ConnectAsync(factory, firstToken))
        {
            CallToolResult result = await client.CallToolAsync("who_am_i", new Dictionary<string, object?>(), cancellationToken: ct);
            Assert.NotEqual(true, result.IsError);
            JsonElement content = result.StructuredContent!.Value;
            Assert.Equal(firstUser.Id, content.GetProperty("userId").GetGuid());
            Assert.Equal(firstUser.UserName, content.GetProperty("userName").GetString());
            Assert.Equal("agent-a", content.GetProperty("clientId").GetString());
            Assert.False(content.TryGetProperty("clientName", out _));
            Assert.False(content.TryGetProperty("scopes", out _));
        }

        (string secondToken, User secondUser) = await TestTokens.MintAsync(factory, "agent-b");
        await using (McpClient client = await McpTestClient.ConnectAsync(factory, secondToken))
        {
            CallToolResult result = await client.CallToolAsync("who_am_i", new Dictionary<string, object?>(), cancellationToken: ct);
            Assert.NotEqual(true, result.IsError);
            JsonElement content = result.StructuredContent!.Value;
            Assert.Equal(secondUser.Id, content.GetProperty("userId").GetGuid());
            Assert.Equal(secondUser.UserName, content.GetProperty("userName").GetString());
            Assert.Equal("agent-b", content.GetProperty("clientId").GetString());
            Assert.False(content.TryGetProperty("clientName", out _));
            Assert.False(content.TryGetProperty("scopes", out _));
        }
    }

    [Fact]
    public async Task Mcp_offers_exactly_the_expected_tools()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);

        IList<McpClientTool> tools = await client.ListToolsAsync(cancellationToken: ct);

        Assert.Equal([
            "add_citation", "attach_media", "create_association", "create_fact", "create_media_upload", "create_person",
            "create_place",
            "create_relationship", "create_research_note", "delete_association", "delete_citation", "delete_fact", "delete_relationship",
            "delete_research_note", "delete_source", "find_research_notes", "get_citation", "get_media", "get_people", "get_place",
            "get_research_note", "get_source", "search", "update_association", "update_citation", "update_fact", "update_person",
            "update_place", "update_relationship", "update_research_note", "update_source", "who_am_i",
        ], tools.Select(t => t.Name).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Attach_media_describes_no_repository_requirement()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);

        McpClientTool tool = (await client.ListToolsAsync(cancellationToken: ct)).Single(t => t.Name == "attach_media");

        Assert.DoesNotContain("repository_required", tool.Description + JsonSerializer.Serialize(tool.ProtocolTool.InputSchema));
    }

    [Fact]
    public async Task The_server_instructions_tell_an_agent_which_names_to_link_and_when_to_reuse_a_fact()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);

        Assert.NotNull(client.ServerInstructions);
        foreach (string rule in new[] { "who the person is in the record", "leave the name unlinked", "clear match", "do not disagree", "the facts and relationships are about", "matched by externalId is that person" })
        {
            Assert.Contains(rule, client.ServerInstructions, StringComparison.Ordinal);
        }

        IList<McpClientTool> tools = await client.ListToolsAsync(cancellationToken: ct);
        foreach (McpClientTool tool in tools)
        {
            string text = tool.Description + JsonSerializer.Serialize(tool.ProtocolTool.InputSchema);
            foreach (string rule in new[] { "leave the name unlinked", "sponsors", "do not disagree" })
            {
                Assert.DoesNotContain(rule, text, StringComparison.OrdinalIgnoreCase);
            }
        }

        JsonElement properties = Assert.Single(tools, t => t.Name == "add_citation").ProtocolTool.InputSchema.GetProperty("properties");
        foreach (string property in new[] { "names", "facts", "relationships" })
        {
            Assert.True(properties.TryGetProperty(property, out _), property);
        }
    }

    [Fact]
    public async Task The_fact_descriptions_name_the_types_that_take_a_value_or_have_versions()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);

        IList<McpClientTool> tools = await client.ListToolsAsync(cancellationToken: ct);

        string sentence = $"Only a fact of type {Vocabulary.ValueFactTypeTerms} takes a value";
        Assert.Contains(sentence, Assert.Single(tools, t => t.Name == "add_citation").Description, StringComparison.Ordinal);
        McpClientTool createFact = Assert.Single(tools, t => t.Name == "create_fact");
        string createFactText = createFact.Description + JsonSerializer.Serialize(createFact.ProtocolTool.InputSchema);
        Assert.Contains(sentence, createFactText, StringComparison.Ordinal);

        string[] each = [.. Vocabulary.FactTypeDefinitions.Where(d => d.Once && d.People == Vocabulary.Each).Select(d => d.Type)];
        Assert.DoesNotContain(Vocabulary.FactTypeDefinitions, d => d.Once && d.People == Vocabulary.Pair);
        string versions = $"A person has one {string.Join(", ", each[..^1])} and {each[^1]}, so a second fact of such a type about the same person is another version of the first";
        Assert.Contains(versions, createFactText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_create_fact_tool_says_a_couple_may_have_several_marriages()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);

        IList<McpClientTool> tools = await client.ListToolsAsync(cancellationToken: ct);

        McpClientTool createFact = Assert.Single(tools, t => t.Name == "create_fact");
        Assert.Contains("A couple may have several marriages, one per ceremony, each its own fact", createFact.Description, StringComparison.Ordinal);
        Assert.DoesNotContain("two spouses one marriage", createFact.Description, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task The_fact_tools_name_each_couple_type_its_role_and_the_marriage_kinds()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);

        IList<McpClientTool> tools = await client.ListToolsAsync(cancellationToken: ct);

        string both = $"exactly two, both spouse, for {Vocabulary.SpouseFactTypeTerms}, and both partner, for {Vocabulary.PartnerFactTypeTerms}";
        foreach (string name in new[] { "create_fact", "add_citation", "update_citation" })
        {
            McpClientTool tool = Assert.Single(tools, t => t.Name == name);
            string text = tool.Description + JsonSerializer.Serialize(tool.ProtocolTool.InputSchema);
            Assert.Contains(both, text, StringComparison.Ordinal);
            foreach (string type in Vocabulary.SpouseFactTypeTerms.Split(", ").Concat(Vocabulary.PartnerFactTypeTerms.Split(", ")))
            {
                Assert.Contains(type, text, StringComparison.Ordinal);
            }

            foreach (string kind in Vocabulary.MarriageKinds)
            {
                Assert.Contains(kind, text, StringComparison.Ordinal);
            }
        }

        string instructions = client.ServerInstructions ?? string.Empty;
        Assert.Contains("a civil union is a marriage of kind civil_union", instructions, StringComparison.Ordinal);
        Assert.Contains("whatever the record or the community calls a marriage", instructions, StringComparison.Ordinal);
        Assert.Contains(
            $"a fact of type {Vocabulary.SpouseFactTypeTerms} takes two spouses, and one of type {Vocabulary.PartnerFactTypeTerms} takes two partners",
            instructions,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_citation_tools_name_the_citation_name_roles()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);

        IList<McpClientTool> tools = await client.ListToolsAsync(cancellationToken: ct);
        JsonElement addCitation = Assert.Single(tools, t => t.Name == "add_citation").ProtocolTool.InputSchema.GetProperty("properties");
        JsonElement updateCitation = Assert.Single(tools, t => t.Name == "update_citation").ProtocolTool.InputSchema.GetProperty("properties");
        foreach (string names in new[]
        {
            addCitation.GetProperty("names").GetProperty("description").GetString()!,
            updateCitation.GetProperty("addNames").GetProperty("description").GetString()!,
            updateCitation.GetProperty("changeNames").GetProperty("description").GetString()!,
        })
        {
            Assert.Contains(Vocabulary.CitationNameRoleTerms, names, StringComparison.Ordinal);
            Assert.Contains("who the person was in the record", names, StringComparison.Ordinal);
        }

        Assert.Contains("the name's role, if any", Assert.Single(tools, t => t.Name == "get_people").Description, StringComparison.Ordinal);

        string instructions = client.ServerInstructions ?? string.Empty;
        Assert.Contains("Sponsors and godparents take the role godparent", instructions, StringComparison.Ordinal);
        Assert.Contains("keep the notes whole", instructions, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_server_instructions_say_how_to_write_a_transcription_and_its_translations()
    {
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);

        string instructions = client.ServerInstructions ?? string.Empty;
        foreach (string rule in new[] { "square brackets", "[illegible]", "Fran[cis]co", "line breaks", "registered language subtag", "its own words in quotes" })
        {
            Assert.Contains(rule, instructions, StringComparison.Ordinal);
        }

        Assert.DoesNotContain("the record's details in the citation's notes", instructions, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_server_instructions_say_where_reasoning_goes_and_to_link_everyone_a_research_note_names()
    {
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);

        string instructions = client.ServerInstructions ?? string.Empty;
        foreach (string rule in new[] { "find_research_notes", "naming the source in its title when the tree does not hold it", "why the match", "why it wins", "the conflict is open", "link every person a note names" })
        {
            Assert.Contains(rule, instructions, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task No_tool_description_or_schema_says_entry_but_for_the_entry_number()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);

        IList<McpClientTool> tools = await client.ListToolsAsync(cancellationToken: ct);

        List<string> found = [];
        foreach (McpClientTool tool in tools)
        {
            string text = (tool.Description + " " + tool.ProtocolTool.InputSchema.GetRawText())
                .Replace("entryNumber", "", StringComparison.OrdinalIgnoreCase)
                .Replace("entry number", "", StringComparison.OrdinalIgnoreCase);
            if (System.Text.RegularExpressions.Regex.IsMatch(text, "entr(y|ies)", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            {
                found.Add(tool.Name);
            }
        }

        Assert.True(found.Count == 0, string.Join(", ", found));
    }

    [Fact]
    public async Task The_server_instructions_say_where_copy_details_name_corrections_and_new_images_go()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);

        string instructions = client.ServerInstructions ?? string.Empty;
        foreach (string rule in new[]
        {
            "never in the source's or the citation's notes",
            "in the holding's note",
            "in the copy's locator",
            "update_person's changeNames",
            "update_person's addNames",
            "update_citation's removeImageIds",
            "delete_citation",
            "delete_source",
        })
        {
            Assert.Contains(rule, instructions, StringComparison.Ordinal);
        }

        IList<McpClientTool> tools = await client.ListToolsAsync(cancellationToken: ct);
        Assert.Contains("each holding with its ID", Assert.Single(tools, t => t.Name == "get_source").Description, StringComparison.Ordinal);

        static void AssertProperties(IList<McpClientTool> all, string tool, params string[] names)
        {
            JsonElement properties = Assert.Single(all, t => t.Name == tool).ProtocolTool.InputSchema.GetProperty("properties");
            foreach (string name in names)
            {
                Assert.True(properties.TryGetProperty(name, out _), $"{tool} has no {name}");
            }
        }

        AssertProperties(tools, "update_person", "sex", "addNames", "changeNames", "removeNameIds", "nameOrder");
        AssertProperties(tools, "update_source", "addHoldings", "changeHoldings", "removeHoldingIds");
        AssertProperties(tools, "update_citation", "changeImages", "removeImageIds");
    }

    [Fact]
    public async Task The_search_and_people_reads_are_described_briefly_and_name_associations()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);

        IList<McpClientTool> tools = await client.ListToolsAsync(cancellationToken: ct);
        string people = Assert.Single(tools, t => t.Name == "get_people").Description;
        string search = Assert.Single(tools, t => t.Name == "search").Description;

        Assert.InRange(people.Length, 1, 2500);
        Assert.InRange(search.Length, 1, 2500);
        Assert.Contains("associations lists", people, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_server_instructions_and_descriptions_name_only_tools_that_exist()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);

        IList<McpClientTool> tools = await client.ListToolsAsync(cancellationToken: ct);
        HashSet<string> names = [.. tools.Select(t => t.Name)];
        string text = client.ServerInstructions + string.Join(' ', tools.Select(t => t.Description + JsonSerializer.Serialize(t.ProtocolTool.InputSchema)));
        string[] named = [.. Regex.Matches(text, @"\b(?:add|attach|create|delete|get|update)_[a-z_]+\b").Select(m => m.Value).Distinct()];

        Assert.Contains("get_people", named);
        Assert.Empty(named.Except(names));
    }
}
