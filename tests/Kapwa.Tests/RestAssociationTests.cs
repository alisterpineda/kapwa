using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Kapwa.Core;
using Kapwa.Core.Model;
using Kapwa.Core.Services;
using Kapwa.Core.Writes;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using static Kapwa.Tests.LivingSettings;

using Xunit;

namespace Kapwa.Tests;

public class RestAssociationTests(PostgresFixture postgres)
{
    [Fact]
    public async Task A_citation_link_cites_exactly_one_of_a_fact_a_relationship_or_an_association()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset now = DateTimeOffset.UtcNow;
        Person from = new() { Sex = Vocabulary.Male, CreatedAt = now };
        Person to = new() { Sex = Vocabulary.Male, CreatedAt = now };
        Source source = new() { Title = "Source A", CreatedAt = now };
        Citation citation = new() { SourceId = source.Id, Locator = "no. 1", CreatedAt = now };
        Relationship relationship = new() { FromPersonId = from.Id, ToPersonId = to.Id, RelationshipType = Vocabulary.ParentChild, CreatedAt = now };
        Association association = new() { FromPersonId = from.Id, ToPersonId = to.Id, Role = "employer", CreatedAt = now };

        await using (KapwaDbContext db = database.CreateDbContext())
        {
            db.Persons.AddRange(from, to);
            db.Sources.Add(source);
            db.Citations.Add(citation);
            await db.SaveChangesAsync(ct);
            db.Relationships.Add(relationship);
            db.Associations.Add(association);
            await db.SaveChangesAsync(ct);
        }

        await using (KapwaDbContext db = database.CreateDbContext())
        {
            db.CitationLinks.Add(new() { CitationId = citation.Id, RelationshipId = relationship.Id, AssociationId = association.Id, CreatedAt = now });
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(ct));
        }

        await using (KapwaDbContext db = database.CreateDbContext())
        {
            db.CitationLinks.Add(new() { CitationId = citation.Id, CreatedAt = now });
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(ct));
        }

        CitationLink link = new() { CitationId = citation.Id, AssociationId = association.Id, CreatedAt = now };
        await using (KapwaDbContext db = database.CreateDbContext())
        {
            db.CitationLinks.Add(link);
            await db.SaveChangesAsync(ct);
        }

        await using (KapwaDbContext db = database.CreateDbContext())
        {
            db.CitationLinks.Add(new() { CitationId = citation.Id, AssociationId = association.Id, CreatedAt = now });
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(ct));
        }

        await using (KapwaDbContext db = database.CreateDbContext())
        {
            Assert.Equal(association.Id, (await db.CitationLinks.SingleAsync(l => l.Id == link.Id, ct)).AssociationId);
        }
    }

    [Fact]
    public async Task An_association_is_created_cited_changed_and_deleted_and_keeps_its_people_and_citations_consistent()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User editor) = await TestTokens.MintAsync(factory, role: UserRole.Editor);
        (_, User admin) = await TestTokens.MintAsync(factory, role: UserRole.Admin);
        (_, User viewer) = await TestTokens.MintAsync(factory, role: UserRole.Viewer);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, editor.Id);
        using HttpClient adminWeb = await WebTestClient.SignedInAsync(factory, admin.Id);
        using HttpClient viewerWeb = await WebTestClient.SignedInAsync(factory, viewer.Id);
        Actor actor = new(editor.Id, editor.UserName!, "test");

        Guid a = Guid.Empty;
        Guid b = Guid.Empty;
        Guid c = Guid.Empty;
        Guid first = Guid.Empty;
        Guid second = Guid.Empty;
        await using (AsyncServiceScope scope = factory.Services.CreateAsyncScope())
        {
            IServiceProvider services = scope.ServiceProvider;
            TestCreates creates = new(services);
            async Task<Guid> LivingPersonAsync(string given)
            {
                Guid id = (await creates.PersonAsync(actor, new NewPerson($"{given} Santos", "male", [new NewNamePart("given", given), new NewNamePart("paternal_surname", "Santos")]), ct)).PersonId;
                await creates.FactAsync(actor, new NewFact("birth", [new NewFactParticipant(id, "child")], Date: "1975"), ct);
                return id;
            }

            a = await LivingPersonAsync("Ana");
            b = await LivingPersonAsync("Berto");
            c = await LivingPersonAsync("Carlo");
            await TestWrites.RunAsync(
                services,
                actor,
                async (writes, token) =>
                {
                    Guid source = await writes.CreateSourceAsync("Register", null, null, token);
                    first = await writes.CreateCitationAsync(source, "no. 1", null, "1975", token);
                    second = await writes.CreateCitationAsync(source, "no. 2", null, "1976", token);
                },
                ct);
        }

        // Created and audited.
        HttpResponseMessage created = await WebTestClient.SendJsonAsync(web, HttpMethod.Post, $"/api/persons/{a}/associations", new { toPersonId = b, role = "employer", notes = "Hired him" }, ct);
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        Guid associationId = (await created.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("id").GetGuid();
        await using (AsyncServiceScope scope = factory.Services.CreateAsyncScope())
        {
            KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
            AuditEntry entry = await db.AuditEntries.SingleAsync(e => e.RecordType == "association" && e.RecordId == associationId, ct);
            Assert.Equal(AuditOperationType.Create, entry.OperationType);
        }

        // Refused: an unknown role, and the same person on both ends.
        await AssertRefusedAsync(WebTestClient.SendJsonAsync(web, HttpMethod.Post, $"/api/persons/{a}/associations", new { toPersonId = b, role = "boss" }, ct), "invalid_value");
        await AssertRefusedAsync(WebTestClient.SendJsonAsync(web, HttpMethod.Post, $"/api/persons/{a}/associations", new { toPersonId = a, role = "friend" }, ct), "invalid_association");

        // Cited by a citation, once; a second add of the same citation leaves one link, and the writes refuse it as already cited.
        Task<HttpResponseMessage> Edit(object edit) => WebTestClient.SendJsonAsync(web, HttpMethod.Put, $"/api/associations/{associationId}", edit, ct);
        Assert.Equal(HttpStatusCode.NoContent, (await Edit(new { role = "employer", notes = "Hired him", addCitations = new[] { new { citationId = first } } })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Edit(new { role = "employer", notes = "Hired him", addCitations = new[] { new { citationId = first } } })).StatusCode);
        await using (AsyncServiceScope scope = factory.Services.CreateAsyncScope())
        {
            Assert.Equal(1, await scope.ServiceProvider.GetRequiredService<KapwaDbContext>().CitationLinks.CountAsync(l => l.AssociationId == associationId, ct));
            await WriteAssert.RejectedAsync(
                scope.ServiceProvider, actor, (writes, token) => writes.CreateCitationLinkAsync(first, 5, null, null, associationId, false, token), "already_cited", ct);
        }

        // The citation reads with the association it supports; a viewer, with living people hidden, gets none.
        JsonElement cites = (await WebTestClient.GetOkAsync(web, $"/api/citations/{first}", ct)).GetProperty("cites");
        JsonElement cited = Assert.Single(cites.EnumerateArray());
        Assert.Equal("association", cited.GetProperty("targetType").GetString());
        Assert.Equal(associationId, cited.GetProperty("targetId").GetGuid());
        Assert.Equal("employer", cited.GetProperty("association").GetProperty("role").GetString());
        Assert.Equal("Hired him", cited.GetProperty("association").GetProperty("untrusted").GetProperty("notes").GetString());
        Assert.Equal(2, cited.GetProperty("persons").GetArrayLength());
        Assert.Equal(HttpStatusCode.NoContent, (await PutLivingAsync(adminWeb, Audience("visible"), Audience("hidden"), ct)).StatusCode);
        Assert.Empty((await WebTestClient.GetOkAsync(viewerWeb, $"/api/citations/{first}", ct)).GetProperty("cites").EnumerateArray());
        Assert.Equal(HttpStatusCode.NoContent, (await PutLivingAsync(adminWeb, Audience("visible"), Audience("visible"), ct)).StatusCode);

        // Deleting the association removes its link.
        Assert.Equal(HttpStatusCode.NoContent, (await WebTestClient.SendJsonAsync(web, HttpMethod.Delete, $"/api/associations/{associationId}", null, ct)).StatusCode);
        Assert.Empty((await WebTestClient.GetOkAsync(web, $"/api/citations/{first}", ct)).GetProperty("cites").EnumerateArray());
        Assert.Equal(HttpStatusCode.NotFound, (await WebTestClient.SendJsonAsync(web, HttpMethod.Delete, $"/api/associations/{associationId}", null, ct)).StatusCode);

        // An association only the second citation cites is kept, unlinked, when the citation goes without it, and goes with the citation when asked.
        Guid kept = await CreateCitedAsync(b, c, second);
        Assert.Equal(HttpStatusCode.NoContent, (await WebTestClient.SendJsonAsync(web, HttpMethod.Delete, $"/api/citations/{second}", null, ct)).StatusCode);
        await using (AsyncServiceScope scope = factory.Services.CreateAsyncScope())
        {
            KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
            Assert.True(await db.Associations.AnyAsync(x => x.Id == kept, ct));
            Assert.False(await db.CitationLinks.AnyAsync(l => l.AssociationId == kept, ct));
        }

        Guid third = Guid.Empty;
        await using (AsyncServiceScope scope = factory.Services.CreateAsyncScope())
        {
            await TestWrites.RunAsync(
                scope.ServiceProvider,
                actor,
                async (writes, token) =>
                {
                    Guid source = await writes.CreateSourceAsync("Register 2", null, null, token);
                    third = await writes.CreateCitationAsync(source, "no. 3", null, "1977", token);
                },
                ct);
        }

        Guid removed = await CreateCitedAsync(a, c, third);
        Assert.Equal(HttpStatusCode.NoContent, (await WebTestClient.SendJsonAsync(web, HttpMethod.Delete, $"/api/citations/{third}?factsAndRelationships=remove", null, ct)).StatusCode);
        await using (AsyncServiceScope scope = factory.Services.CreateAsyncScope())
        {
            Assert.False(await scope.ServiceProvider.GetRequiredService<KapwaDbContext>().Associations.AnyAsync(x => x.Id == removed, ct));
        }

        // Deleting a person deletes their associations.
        Assert.Equal(HttpStatusCode.NoContent, (await WebTestClient.SendJsonAsync(web, HttpMethod.Delete, $"/api/persons/{b}", null, ct)).StatusCode);
        await using (AsyncServiceScope scope = factory.Services.CreateAsyncScope())
        {
            Assert.False(await scope.ServiceProvider.GetRequiredService<KapwaDbContext>().Associations.AnyAsync(x => x.Id == kept, ct));
        }

        async Task<Guid> CreateCitedAsync(Guid from, Guid to, Guid citation)
        {
            Guid id = await WebTestClient.CreateAsync(
                web, $"/api/persons/{from}/associations", new { toPersonId = to, role = "friend", citations = new[] { new { citationId = citation } } }, ct);
            return id;
        }

        async Task AssertRefusedAsync(Task<HttpResponseMessage> request, string code)
        {
            HttpResponseMessage response = await request;
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal(code, (await response.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
        }
    }
}
