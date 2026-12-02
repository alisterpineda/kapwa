using System.Text.Json;
using System.Text.Json.Nodes;

using Kapwa.Core.Model;

using ModelContextProtocol.Client;

using Xunit;

namespace Kapwa.Tests;

public class McpMarriageEntryTests(PostgresFixture postgres)
{
    private static JsonElement[] Items(JsonElement array) => array.EnumerateArray().ToArray();

    [Fact]
    public async Task Loading_a_marriage_entry_twice_gives_one_marriage_fact_with_all_participants_and_no_new_rows()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid treeId = await McpTestClient.CreateTreeAsync(client, ct);
        TestDb testDb = new(connectionString);

        JsonElement first = (await TestEntries.LoadMarriageAsync(client, treeId, ct)).Bundle;
        Assert.True(first.GetProperty("created").GetBoolean());
        Dictionary<string, Guid> persons = Items(first.GetProperty("recordPersons"))
            .ToDictionary(r => r.GetProperty("ref").GetString()!, r => r.GetProperty("id").GetGuid());
        Assert.Equal(9, persons.Count);

        async Task<JsonElement> GetPersonAsync(string externalValue)
        {
            JsonElement found = await McpTestClient.CallOkAsync(
                client,
                "find_or_create_person",
                $$$"""{"treeId": "{{{treeId}}}", "externalId": {"system": "familysearch", "value": "{{{externalValue}}}"}, "person": {"nameAsWritten": "unused"}}""",
                ct);
            Assert.False(found.GetProperty("created").GetBoolean());
            Guid id = found.GetProperty("personId").GetGuid();
            return await McpTestClient.CallOkAsync(client, "get_person", $$$"""{"treeId": "{{{treeId}}}", "personId": "{{{id}}}"}""", ct);
        }

        JsonElement groom = await GetPersonAsync("PJJW-YBJ");
        Guid groomId = groom.GetProperty("id").GetGuid();
        Guid groomFatherId = (await GetPersonAsync("PJJW-24N")).GetProperty("id").GetGuid();
        Guid groomMotherId = (await GetPersonAsync("PJJW-K7R")).GetProperty("id").GetGuid();
        JsonElement bride = await GetPersonAsync("PJJW-BX7");
        Guid brideId = bride.GetProperty("id").GetGuid();

        JsonElement[] facts = Items(groom.GetProperty("facts"));
        Assert.Equal(["birth", "marriage", "residence"], facts.Select(f => f.GetProperty("type").GetString()!).ToArray());

        JsonElement marriage = Assert.Single(facts, f => f.GetProperty("type").GetString() == "marriage");
        JsonElement[] participants = Items(marriage.GetProperty("participants"));
        Assert.Equal(5, participants.Length);
        JsonElement[] principals = participants.Where(p => p.GetProperty("principal").GetBoolean()).ToArray();
        Assert.Equal(2, principals.Length);
        Assert.All(principals, p => Assert.Equal("spouse", p.GetProperty("role").GetString()));
        Assert.Equal(new[] { groomId, brideId }.Order(), principals.Select(p => p.GetProperty("personId").GetGuid()).Order());
        Assert.Single(participants, p => p.GetProperty("role").GetString() == "officiant");
        Assert.Equal(2, participants.Count(p => p.GetProperty("role").GetString() == "witness"));
        Assert.False(marriage.GetProperty("unsourced").GetBoolean());
        Assert.Equal("supports", Assert.Single(Items(marriage.GetProperty("support"))).GetProperty("stance").GetString());
        Assert.Equal("Maribojoc", marriage.GetProperty("place").GetProperty("untrusted").GetProperty("name").GetString());
        JsonElement marriageDate = marriage.GetProperty("date");
        Assert.Equal("1914-11-17", marriageDate.GetProperty("sortDate").GetString());
        Assert.Equal("exact", marriageDate.GetProperty("qualifier").GetString());

        JsonElement birth = Assert.Single(facts, f => f.GetProperty("type").GetString() == "birth");
        Assert.True(birth.GetProperty("unsourced").GetBoolean());
        Assert.Empty(Items(birth.GetProperty("support")));
        Assert.Equal("about", birth.GetProperty("date").GetProperty("qualifier").GetString());
        Assert.Single(facts, f => f.GetProperty("type").GetString() == "residence");

        JsonElement[] relationships = Items(groom.GetProperty("relationships"));
        Assert.Equal(3, relationships.Length);
        Assert.All(relationships, r => Assert.False(r.GetProperty("unsourced").GetBoolean()));
        JsonElement couple = Assert.Single(relationships, r => r.GetProperty("kind").GetString() == "couple");
        Assert.Equal("spouse", couple.GetProperty("role").GetString());
        Assert.Equal(brideId, couple.GetProperty("otherPerson").GetProperty("personId").GetGuid());
        JsonElement[] parents = relationships.Where(r => r.GetProperty("kind").GetString() == "parent_child").ToArray();
        Assert.Equal(2, parents.Length);
        Assert.All(parents, r => Assert.Equal("child", r.GetProperty("role").GetString()));
        Assert.Equal(
            new[] { groomFatherId, groomMotherId }.Order(),
            parents.Select(r => r.GetProperty("otherPerson").GetProperty("personId").GetGuid()).Order());

        JsonElement externalId = Assert.Single(Items(groom.GetProperty("externalIds")));
        Assert.Equal("familysearch", externalId.GetProperty("system").GetString());
        Assert.Equal("PJJW-YBJ", externalId.GetProperty("untrusted").GetProperty("value").GetString());
        JsonElement name = Assert.Single(Items(groom.GetProperty("names")));
        Assert.Equal(
            [("given", "Antonio"), ("paternal_surname", "Alagon")],
            Items(name.GetProperty("parts")).Select(p => (p.GetProperty("type").GetString()!, p.GetProperty("untrusted").GetProperty("value").GetString()!)).ToArray());

        JsonElement brideMarriage = Assert.Single(Items(bride.GetProperty("facts")), f => f.GetProperty("type").GetString() == "marriage");
        Assert.Equal(marriage.GetProperty("id").GetGuid(), brideMarriage.GetProperty("id").GetGuid());

        long[] before = await testDb.CountRecordRowsAsync(ct, withAudit: true);
        JsonElement second = (await TestEntries.LoadMarriageAsync(client, treeId, ct)).Bundle;
        Assert.Equal(before, await testDb.CountRecordRowsAsync(ct, withAudit: true));
        Assert.False(second.GetProperty("created").GetBoolean());
        JsonElement[] secondPersons = Items(second.GetProperty("recordPersons"));
        Assert.Equal(9, secondPersons.Length);
        Assert.All(secondPersons, r => Assert.Equal(JsonValueKind.String, r.GetProperty("personId").ValueKind));

        JsonElement groomAgain = await McpTestClient.CallOkAsync(client, "get_person", $$$"""{"treeId": "{{{treeId}}}", "personId": "{{{groomId}}}"}""", ct);
        JsonElement[] factsAgain = Items(groomAgain.GetProperty("facts"));
        Assert.Single(factsAgain, f => f.GetProperty("type").GetString() == "marriage");
        Assert.Single(factsAgain, f => f.GetProperty("type").GetString() == "birth");
    }
}