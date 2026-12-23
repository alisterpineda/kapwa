using Kapwa.Core;
using Kapwa.Core.Model;
using Kapwa.Core.Services;
using Kapwa.Core.Writes;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Kapwa.Tests.Integration.Core;

public class PersonMergeBatchTests(PostgresFixture postgres)
{
    [Fact]
    public async Task A_person_is_merged_only_once_nothing_is_left_on_them_and_their_row_is_audited_as_a_merge()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using ServiceProvider provider = TestServices.Build(database.ConnectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        UserService users = scope.ServiceProvider.GetRequiredService<UserService>();
        string id = Guid.NewGuid().ToString("N");
        await users.CreateAsync($"owner-{id}", ct);
        Actor actor = await TestActors.ForUserAsync(scope.ServiceProvider, $"owner-{id}", ct);

        Task<Guid> Run(Func<TreeWrites, CancellationToken, Task> work) => TestWrites.RunAsync(scope.ServiceProvider, actor, work, ct);

        Task RefusedAsync(string code, Func<TreeWrites, CancellationToken, Task> work) =>
            WriteAssert.RejectedAsync(scope.ServiceProvider, actor, work, code, ct);

        Guid named = Guid.Empty;
        Guid bare = Guid.Empty;
        Guid kept = Guid.Empty;
        Guid link = Guid.Empty;
        await Run(async (writes, ct) =>
        {
            named = await writes.CreatePersonAsync("unknown", null, ct);
            await writes.CreatePersonNameAsync(named, "Maria Santos", 0, null, null, ct);
            bare = await writes.CreatePersonAsync("unknown", null, ct);
            kept = await writes.CreatePersonAsync("female", null, ct);
            Guid note = await writes.CreateResearchNoteAsync(new ResearchNoteValues("Who was Maria?"), ct);
            link = await writes.CreateResearchNoteLinkAsync(note, new ResearchNoteTarget(PersonId: bare), ct);
        });

        await RefusedAsync("record_in_use", (writes, ct) => writes.MergePersonAsync(named, kept, ct));
        await RefusedAsync("record_in_use", (writes, ct) => writes.MergePersonAsync(bare, kept, ct));
        await RefusedAsync("invalid_merge", (writes, ct) => writes.MergePersonAsync(bare, bare, ct));

        await Run((writes, ct) => writes.DeleteAsync("research_note_link", link, ct));
        Guid mergedBatchId = await Run((writes, ct) => writes.MergePersonAsync(bare, kept, ct));

        await RefusedAsync("person_merged", (writes, ct) => writes.MergePersonAsync(bare, kept, ct));
        await RefusedAsync("person_merged", (writes, ct) => writes.CreatePersonNameAsync(bare, "Maria Santos", 0, null, null, ct));

        await using KapwaDbContext read = database.CreateDbContext();
        AuditEntry audit = await read.AuditEntries.SingleAsync(e => e.BatchId == mergedBatchId, ct);
        Assert.Equal(AuditOperationType.Merge, audit.OperationType);
        Assert.Contains("mergedIntoPersonId", audit.After);
        Assert.Contains("deletedAt", audit.After);
        Assert.False(await read.Persons.AnyAsync(p => p.Id == bare, ct));
        Person row = await read.Persons.IgnoreQueryFilters().SingleAsync(p => p.Id == bare, ct);
        Assert.Equal(kept, row.MergedIntoPersonId);
        Assert.NotNull(row.DeletedAt);
    }

    [Fact]
    public async Task Each_row_on_a_person_moves_to_another_and_a_move_onto_a_row_that_is_there_is_refused()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using ServiceProvider provider = TestServices.Build(database.ConnectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        UserService users = scope.ServiceProvider.GetRequiredService<UserService>();
        string id = Guid.NewGuid().ToString("N");
        await users.CreateAsync($"owner-{id}", ct);
        Actor actor = await TestActors.ForUserAsync(scope.ServiceProvider, $"owner-{id}", ct);

        Task<Guid> Run(Func<TreeWrites, CancellationToken, Task> work) => TestWrites.RunAsync(scope.ServiceProvider, actor, work, ct);

        Task RefusedAsync(string code, Func<TreeWrites, CancellationToken, Task> work) =>
            WriteAssert.RejectedAsync(scope.ServiceProvider, actor, work, code, ct);

        Guid a = Guid.Empty;
        Guid b = Guid.Empty;
        Guid c = Guid.Empty;
        Guid name = Guid.Empty;
        Guid lastName = Guid.Empty;
        Guid fact = Guid.Empty;
        Guid citedFact = Guid.Empty;
        Guid participant = Guid.Empty;
        Guid relationship = Guid.Empty;
        Guid association = Guid.Empty;
        Guid externalId = Guid.Empty;
        Guid sharedExternalId = Guid.Empty;
        Guid citation = Guid.Empty;
        Guid citationName = Guid.Empty;
        Guid unlinkedName = Guid.Empty;
        Guid citationLink = Guid.Empty;
        Guid note = Guid.Empty;
        Guid noteLink = Guid.Empty;
        Guid sourceNoteLink = Guid.Empty;
        await Run(async (writes, ct) =>
        {
            a = await writes.CreatePersonAsync("unknown", null, ct);
            b = await writes.CreatePersonAsync("unknown", null, ct);
            c = await writes.CreatePersonAsync("unknown", null, ct);
            name = await writes.CreatePersonNameAsync(a, "Maria Santos", 0, null, null, ct);
            lastName = await writes.CreatePersonNameAsync(a, "Maria Santos y Cruz", 1, null, null, ct);
            await writes.CreatePersonNameAsync(b, "Maria Santos", 0, null, null, ct);
            fact = await writes.CreateFactAsync("baptism", null, null, null, 0, null, ct);
            citedFact = await writes.CreateFactAsync("burial", null, null, null, 0, null, ct);
            participant = await writes.CreateFactParticipantAsync(fact, a, Vocabulary.Subject, null, ct);
            relationship = await writes.CreateRelationshipAsync(c, a, "birth", null, 0, null, ct);
            association = await writes.CreateAssociationAsync(a, c, "friend", 0, null, ct);
            externalId = await writes.CreateExternalIdAsync(a, Vocabulary.FamilySearch, "LZ6M-QX4", ct);
            sharedExternalId = await writes.CreateExternalIdAsync(a, Vocabulary.FamilySearch, "KWCB-7TR", ct);
            await writes.CreateExternalIdAsync(b, Vocabulary.FamilySearch, "KWCB-7TR", ct);
            Guid source = await writes.CreateSourceAsync(new SourceValues("Parish register"), ct);
            citation = await writes.CreateCitationAsync(source, new CitationValues("p. 1", null, null, null), ct);
            citationName = await writes.CreateCitationNameAsync(citation, 0, "Maria", null, null, a, ct);
            unlinkedName = await writes.CreateCitationNameAsync(citation, 1, "Juan", null, null, null, ct);
            citationLink = await writes.CreateCitationLinkAsync(citation, 0, fact, null, true, ct);
            await writes.CreateCitationLinkAsync(citation, 1, citedFact, null, false, ct);
            note = await writes.CreateResearchNoteAsync(new ResearchNoteValues("Who was Maria?"), ct);
            noteLink = await writes.CreateResearchNoteLinkAsync(note, new ResearchNoteTarget(PersonId: a), ct);
            await writes.CreateResearchNoteLinkAsync(note, new ResearchNoteTarget(PersonId: c), ct);
            sourceNoteLink = await writes.CreateResearchNoteLinkAsync(note, new ResearchNoteTarget(SourceId: source), ct);
        });

        await RefusedAsync("already_cited", (writes, ct) => writes.MoveCitationLinkAsync(citationLink, citedFact, null, null, ct));
        await RefusedAsync("invalid_value", (writes, ct) => writes.MoveCitationLinkAsync(citationLink, fact, relationship, null, ct));
        await RefusedAsync("already_linked", (writes, ct) => writes.MoveResearchNoteLinkAsync(noteLink, new ResearchNoteTarget(PersonId: c), ct));
        await RefusedAsync("invalid_value", (writes, ct) => writes.MoveResearchNoteLinkAsync(noteLink, new ResearchNoteTarget(CitationId: citation), ct));
        await RefusedAsync("invalid_value", (writes, ct) => writes.MoveResearchNoteLinkAsync(sourceNoteLink, new ResearchNoteTarget(PersonId: b), ct));
        await RefusedAsync("external_id_exists", (writes, ct) => writes.MoveExternalIdAsync(sharedExternalId, b, ct));
        await RefusedAsync("invalid_relationship", (writes, ct) => writes.MoveRelationshipAsync(relationship, c, c, 0, ct));
        await RefusedAsync("invalid_association", (writes, ct) => writes.MoveAssociationAsync(association, c, c, ct));
        await RefusedAsync("not_linked", (writes, ct) => writes.MoveCitationNameAsync(unlinkedName, b, ct));

        await Run((writes, ct) => writes.MovePersonNameAsync(name, b, 1, ct));
        await RefusedAsync("name_required", (writes, ct) => writes.MovePersonNameAsync(lastName, b, 2, ct));

        Guid movedBatchId = await Run(async (writes, ct) =>
        {
            await writes.MoveFactParticipantAsync(participant, b, ct);
            await writes.MoveRelationshipAsync(relationship, c, b, 3, ct);
            await writes.MoveAssociationAsync(association, b, c, ct);
            await writes.MoveExternalIdAsync(externalId, b, ct);
            await writes.MoveCitationNameAsync(citationName, b, ct);
            await writes.MoveCitationLinkAsync(citationLink, null, relationship, null, ct);
            await writes.MoveResearchNoteLinkAsync(noteLink, new ResearchNoteTarget(PersonId: b), ct);
        });

        await using KapwaDbContext read = database.CreateDbContext();
        PersonName movedName = await read.PersonNames.SingleAsync(n => n.Id == name, ct);
        Assert.Equal((b, 1), (movedName.PersonId, movedName.Order));
        Assert.Equal(b, (await read.FactParticipants.SingleAsync(p => p.Id == participant, ct)).PersonId);
        Relationship movedRelationship = await read.Relationships.SingleAsync(r => r.Id == relationship, ct);
        Assert.Equal((c, b, 3), (movedRelationship.FromPersonId, movedRelationship.ToPersonId, movedRelationship.Order));
        Association movedAssociation = await read.Associations.SingleAsync(e => e.Id == association, ct);
        Assert.Equal((b, c), (movedAssociation.FromPersonId, movedAssociation.ToPersonId));
        Assert.Equal(b, (await read.ExternalIds.SingleAsync(e => e.Id == externalId, ct)).PersonId);
        Assert.Equal(b, (await read.CitationNames.SingleAsync(n => n.Id == citationName, ct)).PersonId);
        CitationLink movedLink = await read.CitationLinks.SingleAsync(l => l.Id == citationLink, ct);
        Assert.Equal((citation, 0, null, relationship, true), (movedLink.CitationId, movedLink.Position, movedLink.FactId, movedLink.RelationshipId, movedLink.CreatedTarget));
        Assert.Equal(b, (await read.ResearchNoteLinks.SingleAsync(l => l.Id == noteLink, ct)).PersonId);
        AuditEntry relinked = await read.AuditEntries.SingleAsync(e => e.BatchId == movedBatchId && e.RecordId == citationName, ct);
        Assert.Equal(AuditOperationType.Update, relinked.OperationType);
    }
}
