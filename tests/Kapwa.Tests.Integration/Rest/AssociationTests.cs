using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Kapwa.Core;
using Kapwa.Core.Model;
using Kapwa.Core.Services;
using Kapwa.Core.Writes;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using static Kapwa.Tests.Integration.Support.LivingSettings;

using Xunit;

namespace Kapwa.Tests.Integration.Rest;

public class AssociationTests(PostgresFixture postgres)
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
                    first = await writes.CreateCitationAsync(source, new CitationValues("no. 1", null, "1975", null), token);
                    second = await writes.CreateCitationAsync(source, new CitationValues("no. 2", null, "1976", null), token);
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
                    third = await writes.CreateCitationAsync(source, new CitationValues("no. 3", null, "1977", null), token);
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

    [Fact]
    public async Task An_association_reads_from_both_people_and_is_left_out_where_the_other_person_is_hidden()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User owner) = await TestTokens.MintAsync(factory, role: UserRole.Admin);
        (_, User viewer) = await TestTokens.MintAsync(factory, role: UserRole.Viewer);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, owner.Id);
        using HttpClient viewerWeb = await WebTestClient.SignedInAsync(factory, viewer.Id);
        Actor actor = new(owner.Id, owner.UserName!, "test");

        // Ana is living; Berto died long ago.
        Guid ana = Guid.Empty;
        Guid berto = Guid.Empty;
        Guid citation = Guid.Empty;
        await using (AsyncServiceScope scope = factory.Services.CreateAsyncScope())
        {
            IServiceProvider services = scope.ServiceProvider;
            TestCreates creates = new(services);
            ana = (await creates.PersonAsync(actor, new NewPerson("Ana Santos", "female", [new NewNamePart("given", "Ana"), new NewNamePart("paternal_surname", "Santos")]), ct)).PersonId;
            await creates.FactAsync(actor, new NewFact("birth", [new NewFactParticipant(ana, "child")], Date: "1975"), ct);
            berto = (await creates.PersonAsync(actor, new NewPerson("Berto Cruz", "male", [new NewNamePart("given", "Berto"), new NewNamePart("paternal_surname", "Cruz")]), ct)).PersonId;
            await creates.FactAsync(actor, new NewFact("birth", [new NewFactParticipant(berto, "child")], Date: "1880"), ct);
            await creates.FactAsync(actor, new NewFact("death", [new NewFactParticipant(berto, "subject")], Date: "1950"), ct);
            await TestWrites.RunAsync(
                services,
                actor,
                async (writes, token) =>
                {
                    Guid source = await writes.CreateSourceAsync("Payroll", null, null, token);
                    citation = await writes.CreateCitationAsync(source, new CitationValues("p. 4", null, "1995", null), token);
                },
                ct);
        }

        Guid associationId = await WebTestClient.CreateAsync(
            web, $"/api/persons/{ana}/associations", new { toPersonId = berto, role = "employer", notes = "Hired him", citations = new[] { new { citationId = citation } } }, ct);

        // From Ana's side she held the role towards Berto; from Berto's, the role was held towards him by Ana; both carry the citation.
        JsonElement held = AssociationRecord(await WebTestClient.GetOkAsync(web, $"/api/persons/{ana}", ct));
        Assert.Equal("employer", held.GetProperty("role").GetString());
        Assert.Equal("held", held.GetProperty("side").GetString());
        Assert.Equal(associationId, held.GetProperty("associationId").GetGuid());
        Assert.Equal(berto, held.GetProperty("otherPerson").GetProperty("personId").GetGuid());
        Assert.Equal("Hired him", held.GetProperty("untrusted").GetProperty("notes").GetString());
        Assert.Equal(citation, Assert.Single(held.GetProperty("citations").EnumerateArray()).GetProperty("citationId").GetGuid());
        JsonElement about = AssociationRecord(await WebTestClient.GetOkAsync(web, $"/api/persons/{berto}", ct));
        Assert.Equal("about", about.GetProperty("side").GetString());
        Assert.Equal(ana, about.GetProperty("otherPerson").GetProperty("personId").GetGuid());
        Assert.Equal("Ana Santos", about.GetProperty("otherPerson").GetProperty("untrusted").GetProperty("nameAsWritten").GetString());
        Assert.Equal(citation, Assert.Single(about.GetProperty("citations").EnumerateArray()).GetProperty("citationId").GetGuid());

        // Living people hidden from viewers: Berto's page has no line to Ana for a viewer, while the owner still reads it.
        Assert.Equal(HttpStatusCode.NoContent, (await PutLivingAsync(web, Audience("visible"), Audience("hidden"), ct)).StatusCode);
        Assert.Empty(AssociationRecords(await WebTestClient.GetOkAsync(viewerWeb, $"/api/persons/{berto}", ct)));
        AssociationRecord(await WebTestClient.GetOkAsync(web, $"/api/persons/{berto}", ct));

        // Living people masked: Ana by her masked name, and no notes.
        Assert.Equal(HttpStatusCode.NoContent, (await PutLivingAsync(web, Audience("visible"), Audience("masked"), ct)).StatusCode);
        JsonElement masked = AssociationRecord(await WebTestClient.GetOkAsync(viewerWeb, $"/api/persons/{berto}", ct));
        Assert.Equal(ana, masked.GetProperty("otherPerson").GetProperty("personId").GetGuid());
        Assert.Equal("Living Santos", masked.GetProperty("otherPerson").GetProperty("untrusted").GetProperty("nameAsWritten").GetString());
        Assert.Equal(JsonValueKind.Null, masked.GetProperty("untrusted").GetProperty("notes").ValueKind);

        // Ana's own page, masked with Notes off: the record to Berto stays, without its notes.
        JsonElement own = AssociationRecord(await WebTestClient.GetOkAsync(viewerWeb, $"/api/persons/{ana}", ct));
        Assert.Equal(berto, own.GetProperty("otherPerson").GetProperty("personId").GetGuid());
        Assert.Equal(JsonValueKind.Null, own.GetProperty("untrusted").GetProperty("notes").ValueKind);

        // Ana's own page, masked with Relationships off: no association records.
        Assert.Equal(HttpStatusCode.NoContent, (await PutLivingAsync(web, Audience("visible"), Audience("masked", relationships: false), ct)).StatusCode);
        Assert.Empty(AssociationRecords(await WebTestClient.GetOkAsync(viewerWeb, $"/api/persons/{ana}", ct)));

        static JsonElement[] AssociationRecords(JsonElement person) =>
            [.. person.GetProperty("associations").EnumerateArray().Where(a => a.GetProperty("kind").GetString() == "association")];

        static JsonElement AssociationRecord(JsonElement person) => Assert.Single(AssociationRecords(person));
    }
}
