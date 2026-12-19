using System.Text.Json;

using Kapwa.Core;
using Kapwa.Core.Model;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using ModelContextProtocol.Client;

using Xunit;

namespace Kapwa.Tests.Integration.Mcp;

public class AssociationToolTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Association_tools_create_cite_update_and_delete_an_association()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid owner = await McpTestClient.CreatePersonAsync(client, "Pedro Santos", ct);
        Guid enslaved = await McpTestClient.CreatePersonAsync(client, "Maria Cruz", ct);
        LoadedCitation loaded = await TestCitations.LoadBaptismAsync(client, ct);

        JsonElement created = await McpTestClient.CallOkAsync(client, "create_association", $$$"""
            {"fromPersonId": "{{{owner}}}", "toPersonId": "{{{enslaved}}}", "role": "enslaver", "notes": "Named as owner.",
              "citations": [{"citationId": "{{{loaded.CitationId}}}"}]}
            """, ct);
        Guid associationId = created.GetProperty("associationId").GetGuid();
        Assert.NotEqual(Guid.Empty, created.GetProperty("batchId").GetGuid());

        using (IServiceScope scope = factory.Services.CreateScope())
        {
            KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
            Association stored = await db.Associations.SingleAsync(a => a.Id == associationId, ct);
            Assert.Equal(owner, stored.FromPersonId);
            Assert.Equal(enslaved, stored.ToPersonId);
            Assert.Equal("enslaver", stored.Role);
            Assert.True((await db.CitationLinks.SingleAsync(l => l.AssociationId == associationId, ct)).CreatedTarget);
        }

        await McpTestClient.AssertRefusedAsync(client, "delete_association", $$$"""{"associationId": "{{{associationId}}}"}""", "record_in_use", ct);

        JsonElement citation = await McpTestClient.CallOkAsync(client, "get_citation", $$$"""{"citationId": "{{{loaded.CitationId}}}"}""", ct);
        Guid linkId = citation.GetProperty("cites").EnumerateArray()
            .Single(c => c.GetProperty("targetId").GetGuid() == associationId).GetProperty("citationLinkId").GetGuid();

        await McpTestClient.AssertRefusedAsync(client, "update_citation", $$$"""
            {"citationId": "{{{loaded.CitationId}}}", "removeLinkIdsWithFactOrRelationship": ["{{{linkId}}}"]}
            """, "invalid_value", ct);

        await McpTestClient.CallOkAsync(client, "update_association", $$$"""
            {"associationId": "{{{associationId}}}", "notes": "Named as owner in two records.", "removeCitationLinkIds": ["{{{linkId}}}"]}
            """, ct);

        using (IServiceScope scope = factory.Services.CreateScope())
        {
            KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
            Association stored = await db.Associations.SingleAsync(a => a.Id == associationId, ct);
            Assert.Equal("Named as owner in two records.", stored.Notes);
            Assert.Equal("enslaver", stored.Role);
            Assert.False(await db.CitationLinks.AnyAsync(l => l.AssociationId == associationId, ct));
        }

        await McpTestClient.CallOkAsync(client, "delete_association", $$$"""{"associationId": "{{{associationId}}}"}""", ct);
        using (IServiceScope scope = factory.Services.CreateScope())
        {
            KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
            Assert.False(await db.Associations.AnyAsync(a => a.Id == associationId, ct));
        }

        await McpTestClient.AssertRefusedAsync(client, "create_association", $$$"""
            {"fromPersonId": "{{{owner}}}", "toPersonId": "{{{enslaved}}}", "role": "boss"}
            """, "invalid_value", ct);
        await McpTestClient.AssertRefusedAsync(client, "create_association", $$$"""
            {"fromPersonId": "{{{owner}}}", "toPersonId": "{{{owner}}}", "role": "friend"}
            """, "invalid_association", ct);
    }
}
