using System.Text.Json;

using Kapwa.Core;
using Kapwa.Core.Model;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using ModelContextProtocol.Client;

using Xunit;

namespace Kapwa.Tests.Integration.Mcp;

public class UpdatePersonNameTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Update_person_adds_a_name_after_the_others_and_changes_only_what_a_name_change_gives()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);

        Guid person = (await McpTestClient.CallOkAsync(
            client,
            "create_person",
            """{"nameAsWritten": "Tomasa Molinsa", "nameParts": [{"type": "given", "value": "Tomasa"}, {"type": "paternal_surname", "value": "Molinsa"}]}""",
            ct)).GetProperty("personId").GetGuid();
        Guid nameId = Assert.Single((await GetPersonAsync(client, person, ct)).GetProperty("names").EnumerateArray()).GetProperty("id").GetGuid();

        await McpTestClient.CallOkAsync(
            client, "update_person", $$$"""{"personId": "{{{person}}}", "changeNames": [{"id": "{{{nameId}}}", "nameAsWritten": "Tomasa Molina"}]}""", ct);
        JsonElement name = Assert.Single((await GetPersonAsync(client, person, ct)).GetProperty("names").EnumerateArray());
        Assert.Equal("Tomasa Molina", name.GetProperty("untrusted").GetProperty("nameAsWritten").GetString());
        Assert.Equal(2, name.GetProperty("parts").GetArrayLength());
        Assert.Equal("molinsa, tomasa", name.GetProperty("sortKey").GetString());

        await McpTestClient.CallOkAsync(
            client,
            "update_person",
            $$$"""{"personId": "{{{person}}}", "changeNames": [{"id": "{{{nameId}}}", "nameParts": [{"type": "given", "value": "Tomasa"}, {"type": "paternal_surname", "value": "Molina"}]}]}""",
            ct);
        name = Assert.Single((await GetPersonAsync(client, person, ct)).GetProperty("names").EnumerateArray());
        Assert.Equal("molina, tomasa", name.GetProperty("sortKey").GetString());
        Assert.Equal(0, name.GetProperty("order").GetInt32());
        Assert.Equal("Tomasa Molina", name.GetProperty("untrusted").GetProperty("nameAsWritten").GetString());

        await McpTestClient.CallOkAsync(
            client, "update_person", $$$"""{"personId": "{{{person}}}", "changeNames": [{"id": "{{{nameId}}}", "clear": ["nameParts"], "type": "birth"}]}""", ct);
        name = Assert.Single((await GetPersonAsync(client, person, ct)).GetProperty("names").EnumerateArray());
        Assert.Empty(name.GetProperty("parts").EnumerateArray());
        Assert.Equal("tomasa molina", name.GetProperty("sortKey").GetString());
        Assert.Equal("birth", name.GetProperty("type").GetString());

        await McpTestClient.CallOkAsync(
            client, "update_person", $$$"""{"personId": "{{{person}}}", "changeNames": [{"id": "{{{nameId}}}", "nameParts": [{"type": "surname", "value": "Molina"}]}]}""", ct);
        name = Assert.Single((await GetPersonAsync(client, person, ct)).GetProperty("names").EnumerateArray());
        Assert.Equal("birth", name.GetProperty("type").GetString());
        Assert.Equal("molina", name.GetProperty("sortKey").GetString());

        await McpTestClient.CallOkAsync(
            client, "update_person", $$$"""{"personId": "{{{person}}}", "changeNames": [{"id": "{{{nameId}}}", "clear": ["nameParts", "type"]}]}""", ct);
        name = Assert.Single((await GetPersonAsync(client, person, ct)).GetProperty("names").EnumerateArray());
        Assert.False(name.TryGetProperty("type", out JsonElement cleared) && cleared.ValueKind != JsonValueKind.Null);


        await McpTestClient.CallOkAsync(
            client,
            "update_person",
            $$$"""{"personId": "{{{person}}}", "addNames": [{"nameAsWritten": "Tomasa Molinsa", "nameParts": [{"type": "given", "value": "Tomasa"}, {"type": "paternal_surname", "value": "Molinsa"}]}]}""",
            ct);
        JsonElement[] names = (await GetPersonAsync(client, person, ct)).GetProperty("names").EnumerateArray().ToArray();
        Assert.Equal(2, names.Length);
        Assert.Equal(nameId, names[0].GetProperty("id").GetGuid());
        JsonElement added = names[1];
        Assert.Equal(1, added.GetProperty("order").GetInt32());
        Assert.Equal("Tomasa Molinsa", added.GetProperty("untrusted").GetProperty("nameAsWritten").GetString());
        Assert.Equal(["given", "paternal_surname"], added.GetProperty("parts").EnumerateArray().Select(p => p.GetProperty("type").GetString()).ToArray());
        Assert.Equal("molinsa, tomasa", added.GetProperty("sortKey").GetString());
    }

    [Fact]
    public async Task Update_person_refuses_a_name_that_is_not_the_persons_or_is_changed_twice()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);

        Guid person = await McpTestClient.CreatePersonAsync(client, "Ana Reyes", ct);
        Guid other = await McpTestClient.CreatePersonAsync(client, "Luis Cruz", ct);
        Guid nameId = await FirstNameIdAsync(client, person, ct);
        Guid otherNameId = await FirstNameIdAsync(client, other, ct);

        Task RefuseAsync(string changeNames, string code) =>
            McpTestClient.AssertRefusedAsync(client, "update_person", $$$"""{"personId": "{{{person}}}", "changeNames": {{{changeNames}}}}""", code, ct);

        await RefuseAsync($$$"""[{"id": "{{{otherNameId}}}", "nameAsWritten": "X"}]""", "record_not_found");
        await RefuseAsync($$$"""[{"id": "{{{nameId}}}", "nameAsWritten": "X"}, {"id": "{{{nameId}}}", "nameAsWritten": "Y"}]""", "invalid_value");
        await RefuseAsync($$$"""[{"id": "{{{otherNameId}}}", "nameAsWritten": "X"}, {"id": "{{{otherNameId}}}", "nameAsWritten": "Y"}]""", "invalid_value");
        await McpTestClient.AssertRefusedAsync(
            client, "update_person", $$$"""{"personId": "{{{person}}}", "removeNameIds": ["{{{otherNameId}}}", "{{{otherNameId}}}"]}""", "invalid_value", ct);
        await RefuseAsync(
            $$$"""[{"id": "{{{nameId}}}", "nameParts": [{"type": "given", "value": "Ana"}], "clear": ["nameParts"]}]""", "invalid_value");
        await RefuseAsync($$$"""[{"id": "{{{nameId}}}", "type": "married", "clear": ["type"]}]""", "invalid_value");
        await RefuseAsync($$$"""[{"id": "{{{nameId}}}", "type": "stage"}]""", "invalid_value");

        Assert.Equal(
            "Ana Reyes",
            Assert.Single((await GetPersonAsync(client, person, ct)).GetProperty("names").EnumerateArray()).GetProperty("untrusted").GetProperty("nameAsWritten").GetString());
        Assert.Equal(
            "Luis Cruz",
            Assert.Single((await GetPersonAsync(client, other, ct)).GetProperty("names").EnumerateArray()).GetProperty("untrusted").GetProperty("nameAsWritten").GetString());
    }

    [Fact]
    public async Task Update_person_removes_and_reorders_names_and_keeps_one_name()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);

        Guid person = await McpTestClient.CreatePersonAsync(client, "Alma", ct);
        Guid other = await McpTestClient.CreatePersonAsync(client, "Zeno", ct);
        await McpTestClient.CallOkAsync(
            client, "update_person", $$$"""{"personId": "{{{person}}}", "addNames": [{"nameAsWritten": "Berta"}, {"nameAsWritten": "Quillon"}]}""", ct);
        Guid[] ids = await NameIdsAsync(client, person, ct);
        Guid a = ids[0], b = ids[1], c = ids[2];
        Guid otherName = await FirstNameIdAsync(client, other, ct);

        await McpTestClient.CallOkAsync(client, "update_person", $$$"""{"personId": "{{{person}}}", "nameOrder": ["{{{c}}}", "{{{a}}}", "{{{b}}}"]}""", ct);
        Assert.Equal([c, a, b], await NameIdsAsync(client, person, ct));
        JsonElement found = await McpTestClient.CallOkAsync(client, "search", """{"kind": "person", "query": "Berta"}""", ct);
        JsonElement hit = Assert.Single(found.GetProperty("results").EnumerateArray());
        Assert.Equal(person, hit.GetProperty("id").GetGuid());
        Assert.Equal("Quillon", hit.GetProperty("untrusted").GetProperty("nameAsWritten").GetString());

        await McpTestClient.AssertRefusedAsync(
            client, "update_person", $$$"""{"personId": "{{{person}}}", "nameOrder": ["{{{a}}}", "{{{b}}}"]}""", "invalid_value", ct);
        await McpTestClient.AssertRefusedAsync(
            client, "update_person", $$$"""{"personId": "{{{person}}}", "nameOrder": ["{{{c}}}", "{{{a}}}", "{{{otherName}}}"]}""", "invalid_value", ct);
        await McpTestClient.AssertRefusedAsync(
            client, "update_person", $$$"""{"personId": "{{{person}}}", "nameOrder": ["{{{c}}}", "{{{c}}}", "{{{a}}}"]}""", "invalid_value", ct);
        Assert.Equal([c, a, b], await NameIdsAsync(client, person, ct));

        await McpTestClient.CallOkAsync(client, "update_person", $$$"""{"personId": "{{{person}}}", "removeNameIds": ["{{{a}}}"]}""", ct);
        Assert.Equal([c, b], await NameIdsAsync(client, person, ct));

        await McpTestClient.AssertRefusedAsync(
            client, "update_person", $$$"""{"personId": "{{{person}}}", "removeNameIds": ["{{{c}}}", "{{{b}}}"]}""", "name_required", ct);
        Assert.Equal([c, b], await NameIdsAsync(client, person, ct));

        await McpTestClient.CallOkAsync(
            client,
            "update_person",
            $$$"""{"personId": "{{{person}}}", "removeNameIds": ["{{{c}}}", "{{{b}}}"], "addNames": [{"nameAsWritten": "Dora"}]}""",
            ct);
        JsonElement name = Assert.Single((await GetPersonAsync(client, person, ct)).GetProperty("names").EnumerateArray());
        Assert.Equal("Dora", name.GetProperty("untrusted").GetProperty("nameAsWritten").GetString());
    }

    [Fact]
    public async Task One_update_person_call_writes_one_batch_and_a_refused_part_writes_nothing()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);

        Guid person = await McpTestClient.CreatePersonAsync(client, "Alma", ct);
        Guid other = await McpTestClient.CreatePersonAsync(client, "Zeno", ct);
        await McpTestClient.CallOkAsync(
            client, "update_person", $$$"""{"personId": "{{{person}}}", "addNames": [{"nameAsWritten": "Berta"}, {"nameAsWritten": "Quillon"}, {"nameAsWritten": "Rosa"}]}""", ct);
        Guid[] ids = await NameIdsAsync(client, person, ct);
        Guid otherName = await FirstNameIdAsync(client, other, ct);

        string Call(Guid removed) => $$$"""
            {"personId": "{{{person}}}", "sex": "female",
             "changeNames": [{"id": "{{{ids[1]}}}", "nameAsWritten": "Berta Lim"}],
             "removeNameIds": ["{{{removed}}}"],
             "nameOrder": ["{{{ids[2]}}}", "{{{ids[1]}}}", "{{{ids[0]}}}"],
             "addNames": [{"nameAsWritten": "Sol"}]}
            """;

        long before = await AuditCountAsync(factory, ct);
        HashSet<Guid> rowsBefore = await AuditIdsAsync(factory, ct);
        await McpTestClient.AssertRefusedAsync(client, "update_person", Call(otherName), "record_not_found", ct);
        Assert.Equal(before, await AuditCountAsync(factory, ct));
        Assert.Equal(ids, await NameIdsAsync(client, person, ct));
        Assert.Equal("unknown", (await GetPersonAsync(client, person, ct)).GetProperty("sex").GetString());

        JsonElement done = await McpTestClient.CallOkAsync(client, "update_person", Call(ids[3]), ct);
        Guid batchId = done.GetProperty("batchId").GetGuid();
        using IServiceScope scope = factory.Services.CreateScope();
        KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
        List<AuditEntry> rows = [.. (await db.AuditEntries.ToListAsync(ct)).Where(r => !rowsBefore.Contains(r.Id))];
        Assert.NotEmpty(rows);
        Assert.All(rows, r => Assert.Equal(batchId, r.BatchId));

        JsonElement[] names = (await GetPersonAsync(client, person, ct)).GetProperty("names").EnumerateArray().ToArray();
        Assert.Equal(
            ["Quillon", "Berta Lim", "Alma", "Sol"],
            names.Select(n => n.GetProperty("untrusted").GetProperty("nameAsWritten").GetString()).ToArray());
        Assert.Equal("female", (await GetPersonAsync(client, person, ct)).GetProperty("sex").GetString());
    }

    private static async Task<long> AuditCountAsync(KapwaApiFactory factory, CancellationToken ct)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
        return await db.AuditEntries.LongCountAsync(ct);
    }

    // The IDs of every audit row written so far: a row's sequence restarts in each batch, so only its ID tells a call's rows apart.
    private static async Task<HashSet<Guid>> AuditIdsAsync(KapwaApiFactory factory, CancellationToken ct)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
        return [.. await db.AuditEntries.Select(r => r.Id).ToListAsync(ct)];
    }

    private static Task<JsonElement> GetPersonAsync(McpClient client, Guid personId, CancellationToken ct) =>
        McpTestClient.CallOkAsync(client, "get_person", $$$"""{"personId": "{{{personId}}}"}""", ct);

    private static async Task<Guid[]> NameIdsAsync(McpClient client, Guid personId, CancellationToken ct) =>
        (await GetPersonAsync(client, personId, ct)).GetProperty("names").EnumerateArray().Select(n => n.GetProperty("id").GetGuid()).ToArray();

    private static async Task<Guid> FirstNameIdAsync(McpClient client, Guid personId, CancellationToken ct) =>
        (await NameIdsAsync(client, personId, ct))[0];
}
