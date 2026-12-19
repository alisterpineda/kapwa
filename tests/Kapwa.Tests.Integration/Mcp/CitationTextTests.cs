using System.Text.Json;

using ModelContextProtocol.Client;

using Xunit;

namespace Kapwa.Tests.Integration.Mcp;

public class CitationTextTests(PostgresFixture postgres)
{
    private const string Transcription = "Die 3 Maii\nbaptizavi Josephum";

    private static (string Language, string Text, bool Changed)[] TranslationsOf(JsonElement citation) =>
        [.. citation.GetProperty("translations").EnumerateArray().Select(t =>
            (t.GetProperty("language").GetString()!, t.GetProperty("untrusted").GetProperty("text").GetString()!, t.GetProperty("transcriptionChanged").GetBoolean()))];

    private static string Citation(string translations) =>
        $$"""
        {
          "source": {"title": "Register T"},
          "citation": {"locator": "no. 1", "transcription": {{JsonSerializer.Serialize(Transcription)}}, "translations": {{translations}}},
          "names": []
        }
        """;

    [Fact]
    public async Task An_agent_loads_changes_and_clears_a_citations_texts()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);

        JsonElement loaded = await McpTestClient.CallOkAsync(
            client,
            "add_citation",
            Citation("""[{"language": "en", "text": "On the 3rd of May"}, {"language": "es", "text": "El 3 de mayo"}]"""),
            ct);
        Guid citationId = loaded.GetProperty("citationId").GetGuid();

        async Task<JsonElement> UpdateAsync(object arguments) =>
            await McpTestClient.CallOkAsync(client, "update_citation", JsonSerializer.Serialize(arguments), ct);

        JsonElement read = await McpTestClient.CallOkAsync(client, "get_citation", JsonSerializer.Serialize(new { citationId }), ct);
        Assert.Equal(Transcription, read.GetProperty("untrusted").GetProperty("transcription").GetString());
        Assert.Equal([("en", "On the 3rd of May", false), ("es", "El 3 de mayo", false)], TranslationsOf(read));

        // Changing only the notes leaves the texts as they were.
        JsonElement noted = await UpdateAsync(new { citationId, notes = "checked against the film" });
        Assert.Equal(Transcription, noted.GetProperty("untrusted").GetProperty("transcription").GetString());
        Assert.Equal([("en", "On the 3rd of May", false), ("es", "El 3 de mayo", false)], TranslationsOf(noted));

        // A new transcription puts both translations out of date.
        const string changed = "Die 4 Maii\nbaptizavi Josephum";
        JsonElement retyped = await UpdateAsync(new { citationId, transcription = changed });
        Assert.Equal(changed, retyped.GetProperty("untrusted").GetProperty("transcription").GetString());
        Assert.Equal([("en", "On the 3rd of May", true), ("es", "El 3 de mayo", true)], TranslationsOf(retyped));

        // Giving a translation again, with its stored text, says it matches.
        JsonElement matched = await UpdateAsync(new { citationId, setTranslations = new[] { new { language = "es", text = "El 3 de mayo" } } });
        Assert.Equal([("en", "On the 3rd of May", true), ("es", "El 3 de mayo", false)], TranslationsOf(matched));

        JsonElement removed = await UpdateAsync(new { citationId, removeTranslationLanguages = new[] { "en" } });
        Assert.Equal([("es", "El 3 de mayo", false)], TranslationsOf(removed));

        await McpTestClient.AssertRefusedAsync(
            client,
            "update_citation",
            JsonSerializer.Serialize(new { citationId, clear = new[] { "transcription" } }),
            "translation_needs_transcription",
            ct);
        await McpTestClient.AssertRefusedAsync(
            client,
            "update_citation",
            JsonSerializer.Serialize(new { citationId, transcription = changed, clear = new[] { "transcription" } }),
            "invalid_value",
            ct);

        await UpdateAsync(new { citationId, removeTranslationLanguages = new[] { "es" } });
        JsonElement emptied = await UpdateAsync(new { citationId, clear = new[] { "transcription" } });
        Assert.False(emptied.GetProperty("untrusted").TryGetProperty("transcription", out JsonElement left) && left.ValueKind != JsonValueKind.Null);
        Assert.Empty(TranslationsOf(emptied));
    }

    [Fact]
    public async Task A_citation_with_translations_but_no_transcription_or_a_language_twice_is_not_loaded()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);

        await McpTestClient.AssertRefusedAsync(
            client,
            "add_citation",
            """
            {
              "source": {"title": "Register T"},
              "citation": {"locator": "no. 1", "translations": [{"language": "en", "text": "On the 3rd of May"}]},
              "names": []
            }
            """,
            "translation_needs_transcription",
            ct);
        await McpTestClient.AssertRefusedAsync(
            client,
            "add_citation",
            Citation("""[{"language": "EN", "text": "a"}, {"language": "en", "text": "b"}]"""),
            "invalid_value",
            ct);
        await McpTestClient.AssertRefusedAsync(
            client,
            "add_citation",
            Citation("""[{"language": "pt-BR", "text": "a"}]"""),
            "invalid_language",
            ct);

        JsonElement found = await McpTestClient.CallOkAsync(client, "search", """{"kind": "citation", "query": "Register"}""", ct);
        Assert.Empty(found.GetProperty("results").EnumerateArray());
    }
}
