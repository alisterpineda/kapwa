using System.Text.Json;

using Kapwa.Core;
using Kapwa.Core.Model;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using ModelContextProtocol.Client;

using Xunit;

namespace Kapwa.Tests.Integration.Mcp;

public class GetCitationTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Get_citation_returns_the_ids_an_edit_needs_and_refuses_an_unknown_citation()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        LoadedCitation loaded = await TestCitations.LoadBaptismAsync(client, ct);

        JsonElement read = await McpTestClient.CallOkAsync(client, "get_citation", JsonSerializer.Serialize(new { citationId = loaded.CitationId }), ct);

        Assert.Equal(loaded.CitationId, read.GetProperty("id").GetGuid());

        JsonElement[] copies = read.GetProperty("repositories").EnumerateArray().ToArray();
        Assert.NotEmpty(copies);
        using (IServiceScope scope = factory.Services.CreateScope())
        {
            KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
            List<CitationHolding> stored = await db.CitationHoldings.Where(h => h.CitationId == loaded.CitationId).ToListAsync(ct);
            Assert.Equal(stored.Count, copies.Length);
            foreach (JsonElement copy in copies)
            {
                CitationHolding row = Assert.Single(stored, h => h.Id == copy.GetProperty("id").GetGuid());
                Assert.Equal(row.HoldingId, copy.GetProperty("holdingId").GetGuid());
            }
        }

        JsonElement[] names = read.GetProperty("names").EnumerateArray().ToArray();
        Assert.Equal(loaded.Names.Count, names.Length);
        foreach (JsonElement name in names)
        {
            Guid nameId = name.GetProperty("id").GetGuid();
            Assert.Contains(nameId, loaded.Names.Values);
            string reference = loaded.Names.Single(n => n.Value == nameId).Key;
            if (loaded.Persons.TryGetValue(reference, out Guid personId))
            {
                Assert.Equal(personId, name.GetProperty("person").GetProperty("personId").GetGuid());
            }
            else
            {
                Assert.True(!name.TryGetProperty("person", out JsonElement person) || person.ValueKind == JsonValueKind.Null);
            }
        }

        JsonElement[] cites = read.GetProperty("cites").EnumerateArray().ToArray();
        JsonElement[] factLinks = loaded.Bundle.GetProperty("facts").EnumerateArray().ToArray();
        JsonElement[] relationshipLinks = loaded.Bundle.GetProperty("relationships").EnumerateArray().ToArray();
        Assert.Equal(factLinks.Length + relationshipLinks.Length, cites.Length);
        foreach (JsonElement fact in factLinks)
        {
            JsonElement cite = Assert.Single(cites, c => c.GetProperty("citationLinkId").GetGuid() == fact.GetProperty("citationLinkId").GetGuid());
            Assert.Equal(fact.GetProperty("factId").GetGuid(), cite.GetProperty("targetId").GetGuid());
        }

        foreach (JsonElement relationship in relationshipLinks)
        {
            JsonElement cite = Assert.Single(cites, c => c.GetProperty("citationLinkId").GetGuid() == relationship.GetProperty("citationLinkId").GetGuid());
            Assert.Equal(relationship.GetProperty("relationshipId").GetGuid(), cite.GetProperty("targetId").GetGuid());
        }

        await McpTestClient.AssertRefusedAsync(client, "get_citation", JsonSerializer.Serialize(new { citationId = Guid.NewGuid() }), "citation_not_found", ct);
    }
}
