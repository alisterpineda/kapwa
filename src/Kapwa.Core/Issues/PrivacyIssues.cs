using Kapwa.Core.Reads;
using Kapwa.Core.Writes;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Issues;

// What leads a reader to a living person while some audience sees them masked. A private record has no issue of its own,
// and neither has a citation or file under a private source, since no masked audience reads them.
internal static class PrivacyIssues
{
    private const string Names = "names";
    private const string Backs = "backs";
    private const string Title = "title";
    private const string Notes = "notes";
    private const string Body = "text";
    private const string FileName = "file_name";

    // Who is living, and who is on each fact, relationship and association. OwnersOfFact leaves out those on a fact as a
    // parent, since it is not their own.
    private sealed record Ties(
        Guid[] LivingIds,
        HashSet<Guid> Living,
        ILookup<Guid, Guid> InFact,
        ILookup<Guid, Guid> OwnersOfFact,
        Dictionary<Guid, (Guid Parent, Guid Child)> Relationships,
        Dictionary<Guid, (Guid From, Guid To)> Associations)
    {
        public IEnumerable<Guid> EndsOfRelationship(Guid id) =>
            Relationships.TryGetValue(id, out (Guid Parent, Guid Child) ends) ? [ends.Parent, ends.Child] : [];

        public IEnumerable<Guid> EndsOfAssociation(Guid id) =>
            Associations.TryGetValue(id, out (Guid From, Guid To) ends) ? [ends.From, ends.To] : [];
    }

    // One row's text that others can read, and the record whose page shows it, which may be the row itself. Values are looked
    // through together.
    private sealed record Text(string Detail, RecordRef Row, RecordRef Record, params string?[] Values);

    public static async Task<List<Issue>> FindAsync(KapwaDbContext db, IQueryable<Guid> livingQuery, bool sourceFiles, CancellationToken ct)
    {
        Guid[] livingIds = [.. await livingQuery.ToListAsync(ct)];
        if (livingIds.Length == 0)
        {
            return [];
        }

        Ties ties = await TiesAsync(db, livingIds, ct);
        var names = await db.CitationNames.AsNoTracking()
            .Where(n => n.PersonId != null)
            .Select(n => new { n.CitationId, PersonId = n.PersonId!.Value })
            .ToListAsync(ct);
        ILookup<Guid, Guid> livingNamedOn = names
            .Where(n => ties.Living.Contains(n.PersonId))
            .ToLookup(n => n.CitationId, n => n.PersonId);
        List<Guid> openCitations = await ReadQueries.OpenCitations(db).Select(c => c.Id).ToListAsync(ct);

        List<Issue> issues = [.. await CitationsAsync(db, ties, openCitations, livingNamedOn, ct)];
        issues.AddRange(await MemosAsync(db, ties, livingNamedOn, ct));
        if (sourceFiles)
        {
            issues.AddRange(await PhotoOriginalsAsync(db, ties.Living, ct));
        }

        // The people a record is already reported for linking to are not reported on it again for their names.
        Dictionary<RecordRef, HashSet<Guid>> reported = issues
            .Where(i => i.Kind is IssueKinds.CitationAboutLiving or IssueKinds.MemoAboutLiving)
            .ToDictionary(i => i.Record, i => i.PersonIds.ToHashSet());
        issues.AddRange(await NamesInTextAsync(db, ties, openCitations.ToHashSet(), sourceFiles, reported, ct));
        return issues;
    }

    // Whether the issue is about a source file, so that it is found only when source files are looked at.
    public static bool IsOfSourceFile(Issue issue) => issue.Records.Any(r => r.Type == RecordTypes.Media);

    // Whether the issue is about a memo, which an audience that reads no memos never sees.
    public static bool IsOfMemo(Issue issue) => issue.Record.Type == RecordTypes.Memo;

    private static async Task<Ties> TiesAsync(KapwaDbContext db, Guid[] livingIds, CancellationToken ct)
    {
        var participants = await db.FactParticipants.AsNoTracking()
            .Select(p => new { p.FactId, p.PersonId })
            .ToListAsync(ct);
        var owners = await ReadQueries.OwnFactParticipants(db)
            .Select(p => new { p.FactId, p.PersonId })
            .ToListAsync(ct);
        return new Ties(
            livingIds,
            [.. livingIds],
            participants.ToLookup(p => p.FactId, p => p.PersonId),
            owners.ToLookup(p => p.FactId, p => p.PersonId),
            await db.Relationships.AsNoTracking()
                .Select(r => new { r.Id, r.FromPersonId, r.ToPersonId })
                .ToDictionaryAsync(r => r.Id, r => (r.FromPersonId, r.ToPersonId), ct),
            await db.Associations.AsNoTracking()
                .Select(a => new { a.Id, a.FromPersonId, a.ToPersonId })
                .ToDictionaryAsync(a => a.Id, a => (a.FromPersonId, a.ToPersonId), ct));
    }

    // One issue for a citation: the living people it names, or else those whose facts, relationships and associations it backs.
    private static async Task<IEnumerable<Issue>> CitationsAsync(
        KapwaDbContext db, Ties ties, List<Guid> openCitations, ILookup<Guid, Guid> livingNamedOn, CancellationToken ct)
    {
        var links = await db.CitationLinks.AsNoTracking()
            .Select(l => new { l.CitationId, l.FactId, l.RelationshipId, l.AssociationId })
            .ToListAsync(ct);
        var backed = links
            .SelectMany(
                l => l.FactId is { } fact ? ties.OwnersOfFact[fact]
                    : l.RelationshipId is { } relationship ? ties.EndsOfRelationship(relationship)
                    : ties.EndsOfAssociation(l.AssociationId!.Value),
                (l, person) => (
                    l.CitationId,
                    Person: person,
                    Record: Target(l.FactId, l.RelationshipId, l.AssociationId)!))
            .Where(l => ties.Living.Contains(l.Person))
            .ToList();
        ILookup<Guid, Guid> livingBackedBy = backed.ToLookup(l => l.CitationId, l => l.Person);
        ILookup<Guid, RecordRef> backedRecords = backed.ToLookup(l => l.CitationId, l => l.Record);

        return openCitations
            .Where(c => livingNamedOn.Contains(c) || livingBackedBy.Contains(c))
            .Select(c => Found(
                IssueKinds.CitationAboutLiving,
                livingNamedOn.Contains(c) ? Names : Backs,
                new(RecordTypes.Citation, c),
                livingNamedOn.Contains(c) ? livingNamedOn[c] : livingBackedBy[c],
                livingNamedOn.Contains(c) ? [] : backedRecords[c],
                c));
    }

    // A memo's links to a person, a fact they are on or a relationship of theirs, and to a citation naming them. A private
    // citation counts too, since the memo's own text still shows.
    private static async Task<IEnumerable<Issue>> MemosAsync(
        KapwaDbContext db, Ties ties, ILookup<Guid, Guid> livingNamedOn, CancellationToken ct)
    {
        var about = await ReadQueries.MemoLinksAbout(db, ties.LivingIds)
            .AsNoTracking()
            .Select(l => new { l.MemoId, l.PersonId, l.FactId, l.RelationshipId })
            .ToListAsync(ct);
        var cited = await db.MemoLinks.AsNoTracking()
            .Where(l => l.CitationId != null)
            .Select(l => new { l.MemoId, CitationId = l.CitationId!.Value })
            .ToListAsync(ct);
        // A link to a person leads nowhere beyond that person, so it has no record of its own.
        var led = about
            .SelectMany(
                l => l.PersonId is { } person ? [person]
                    : l.FactId is { } fact ? ties.InFact[fact]
                    : ties.EndsOfRelationship(l.RelationshipId!.Value),
                (l, person) => (
                    l.MemoId,
                    Person: person,
                    Record: Target(l.FactId, l.RelationshipId, null)))
            .Where(l => ties.Living.Contains(l.Person))
            .Concat(cited.SelectMany(
                l => livingNamedOn[l.CitationId],
                (l, person) => (l.MemoId, Person: person, Record: (RecordRef?)new(RecordTypes.Citation, l.CitationId))))
            .ToList();
        ILookup<Guid, Guid> peopleOfMemo = led.ToLookup(l => l.MemoId, l => l.Person);
        ILookup<Guid, RecordRef> recordsOfMemo = led
            .Where(l => l.Record is not null)
            .ToLookup(l => l.MemoId, l => l.Record!);

        List<Guid> openMemos = await db.Memos.AsNoTracking().Where(m => !m.IsPrivate).Select(m => m.Id).ToListAsync(ct);
        return openMemos
            .Where(peopleOfMemo.Contains)
            .Select(memo => Found(
                IssueKinds.MemoAboutLiving, null, new(RecordTypes.Memo, memo), peopleOfMemo[memo], recordsOfMemo[memo], memo));
    }

    // The source files a living person's photo was framed from, which anyone who may open source files can see whole.
    private static async Task<IEnumerable<Issue>> PhotoOriginalsAsync(KapwaDbContext db, HashSet<Guid> living, CancellationToken ct)
    {
        var framed = await db.Persons.AsNoTracking()
            .Where(p => p.PhotoFromMediaId != null)
            .Select(p => new { p.Id, MediaId = p.PhotoFromMediaId!.Value })
            .ToListAsync(ct);
        ILookup<Guid, Guid> peopleOfFile = framed.Where(p => living.Contains(p.Id)).ToLookup(p => p.MediaId, p => p.Id);
        var files = await ReadQueries.SourceFiles(db)
            .Where(f => !f.Source.IsPrivate && db.Persons.Any(p => p.PhotoFromMediaId == f.Media.Id))
            .Select(f => new { f.Media.Id, f.Media.SourceId })
            .ToListAsync(ct);
        return files
            .Where(f => peopleOfFile.Contains(f.Id))
            .Select(f => Found(
                IssueKinds.PhotoOriginal,
                null,
                new(RecordTypes.Source, f.SourceId),
                peopleOfFile[f.Id],
                [new(RecordTypes.Media, f.Id)],
                f.Id));
    }

    // One issue for each text that writes a living person's full name.
    private static async Task<IEnumerable<Issue>> NamesInTextAsync(
        KapwaDbContext db,
        Ties ties,
        HashSet<Guid> openCitations,
        bool sourceFiles,
        Dictionary<RecordRef, HashSet<Guid>> reported,
        CancellationToken ct)
    {
        LivingNameFinder finder = await FinderAsync(db, ties.Living, ct);
        List<Text> texts = await TextsAsync(db, ties, openCitations, sourceFiles, ct);
        List<Issue> issues = [];
        foreach (Text text in texts)
        {
            IEnumerable<Guid> named = finder.PeopleIn(text.Values);
            if (reported.TryGetValue(text.Record, out HashSet<Guid>? already))
            {
                named = named.Where(id => !already.Contains(id));
            }

            Guid[] people = [.. named];
            if (people.Length > 0)
            {
                IEnumerable<RecordRef> row = text.Row == text.Record ? [] : [text.Row];
                issues.Add(Found(IssueKinds.LivingNameInText, text.Detail, text.Record, people, row, text.Detail, text.Row.Id));
            }
        }

        return issues;
    }

    private static async Task<LivingNameFinder> FinderAsync(KapwaDbContext db, HashSet<Guid> living, CancellationToken ct)
    {
        var names = await db.PersonNames.AsNoTracking()
            .Select(n => new { n.Id, n.PersonId, n.NameAsWritten })
            .ToListAsync(ct);
        var parts = await db.NameParts.AsNoTracking()
            .OrderBy(p => p.Position)
            .Select(p => new { p.PersonNameId, p.Type, p.Value })
            .ToListAsync(ct);
        ILookup<Guid, (string Type, string Value)> partsOf = parts.ToLookup(p => p.PersonNameId, p => (p.Type, p.Value));
        return new LivingNameFinder(names
            .Where(n => living.Contains(n.PersonId))
            .Select(n => new LivingName(n.PersonId, n.NameAsWritten, [.. partsOf[n.Id]])));
    }

    // Everything a masked audience reads that is written freely. The notes of a person, fact, relationship or association
    // are among it only when no one living is among its own people, since a masked audience never reads the rest. One
    // exception is left out though it can be read: the notes of a fact with only living parents on it, which the reads of
    // a place and of a citation return.
    private static async Task<List<Text>> TextsAsync(
        KapwaDbContext db, Ties ties, HashSet<Guid> openCitations, bool sourceFiles, CancellationToken ct)
    {
        List<Text> texts = [];

        var sources = await db.Sources.AsNoTracking()
            .Where(s => !s.IsPrivate)
            .Select(s => new { s.Id, s.Title, s.Notes })
            .ToListAsync(ct);
        foreach (var source in sources)
        {
            RecordRef record = new(RecordTypes.Source, source.Id);
            texts.Add(new Text(Title, record, record, source.Title));
            texts.Add(new Text(Notes, record, record, source.Notes));
        }

        var holdings = await db.Holdings.AsNoTracking()
            .Where(h => h.Note != null && db.Sources.Any(s => s.Id == h.SourceId && !s.IsPrivate))
            .Select(h => new { h.Id, h.SourceId, h.Note })
            .ToListAsync(ct);
        texts.AddRange(holdings.Select(h => new Text(Notes, new(RecordTypes.Holding, h.Id), new(RecordTypes.Source, h.SourceId), h.Note)));

        if (sourceFiles)
        {
            var files = await ReadQueries.SourceFiles(db)
                .Where(f => !f.Source.IsPrivate)
                .Select(f => new { f.Media.Id, f.Media.SourceId, f.Media.Name, f.Media.OriginalFileName, f.Media.Notes })
                .ToListAsync(ct);
            foreach (var file in files)
            {
                RecordRef record = new(RecordTypes.Source, file.SourceId);
                RecordRef row = new(RecordTypes.Media, file.Id);
                texts.Add(new Text(FileName, row, record, file.Name, file.OriginalFileName));
                texts.Add(new Text(Notes, row, record, file.Notes));
            }
        }

        var citations = await ReadQueries.OpenCitations(db)
            .Where(c => c.Notes != null)
            .Select(c => new { c.Id, c.Notes })
            .ToListAsync(ct);
        texts.AddRange(citations.Select(c => Own(Notes, RecordTypes.Citation, c.Id, c.Notes)));

        var citationNames = await db.CitationNames.AsNoTracking()
            .Where(n => n.Notes != null)
            .Select(n => new { n.Id, n.CitationId, n.Notes })
            .ToListAsync(ct);
        texts.AddRange(citationNames
            .Where(n => openCitations.Contains(n.CitationId))
            .Select(n => new Text(Notes, new(RecordTypes.CitationName, n.Id), new(RecordTypes.Citation, n.CitationId), n.Notes)));

        var images = await db.CitationImages.AsNoTracking()
            .Select(i => new { i.Id, i.CitationId, i.Name, i.OriginalFileName })
            .ToListAsync(ct);
        texts.AddRange(images
            .Where(i => openCitations.Contains(i.CitationId))
            .Select(i => new Text(
                FileName, new(RecordTypes.CitationImage, i.Id), new(RecordTypes.Citation, i.CitationId), i.Name, i.OriginalFileName)));

        var repositories = await db.Repositories.AsNoTracking()
            .Where(r => r.Notes != null)
            .Select(r => new { r.Id, r.Notes })
            .ToListAsync(ct);
        texts.AddRange(repositories.Select(r => Own(Notes, RecordTypes.Repository, r.Id, r.Notes)));

        var places = await db.Places.AsNoTracking()
            .Where(p => p.Notes != null)
            .Select(p => new { p.Id, p.Notes })
            .ToListAsync(ct);
        texts.AddRange(places.Select(p => Own(Notes, RecordTypes.Place, p.Id, p.Notes)));

        var persons = await db.Persons.AsNoTracking()
            .Where(p => p.Notes != null)
            .Select(p => new { p.Id, p.Notes })
            .ToListAsync(ct);
        texts.AddRange(persons
            .Where(p => !ties.Living.Contains(p.Id))
            .Select(p => Own(Notes, RecordTypes.Person, p.Id, p.Notes)));

        var facts = await db.Facts.AsNoTracking()
            .Where(f => f.Notes != null)
            .Select(f => new { f.Id, f.Notes })
            .ToListAsync(ct);
        foreach (var fact in facts.Where(f => !ties.OwnersOfFact[f.Id].Any(ties.Living.Contains)))
        {
            // A fact with only parents on it is no one's own, so it is reported on one of them whose page shows it.
            IEnumerable<Guid> people = ties.OwnersOfFact.Contains(fact.Id)
                ? ties.OwnersOfFact[fact.Id]
                : ties.InFact[fact.Id].Where(id => !ties.Living.Contains(id));
            Guid[] ids = [.. people.Order().Take(1)];
            texts.AddRange(ids.Select(id => new Text(Notes, new(RecordTypes.Fact, fact.Id), new(RecordTypes.Person, id), fact.Notes)));
        }

        var relationships = await db.Relationships.AsNoTracking()
            .Where(r => r.Notes != null)
            .Select(r => new { r.Id, r.FromPersonId, r.ToPersonId, r.Notes })
            .ToListAsync(ct);
        texts.AddRange(relationships
            .Where(r => !ties.Living.Contains(r.FromPersonId) && !ties.Living.Contains(r.ToPersonId))
            .Select(r => new Text(Notes, new(RecordTypes.Relationship, r.Id), new(RecordTypes.Person, r.ToPersonId), r.Notes)));

        var associations = await db.Associations.AsNoTracking()
            .Where(a => a.Notes != null)
            .Select(a => new { a.Id, a.FromPersonId, a.ToPersonId, a.Notes })
            .ToListAsync(ct);
        texts.AddRange(associations
            .Where(a => !ties.Living.Contains(a.FromPersonId) && !ties.Living.Contains(a.ToPersonId))
            .Select(a => new Text(Notes, new(RecordTypes.Association, a.Id), new(RecordTypes.Person, a.FromPersonId), a.Notes)));

        var possibleMatches = await db.PossibleMatches.AsNoTracking()
            .Where(m => m.Notes != null)
            .Select(m => new { m.Id, m.FirstPersonId, m.SecondPersonId, m.Notes })
            .ToListAsync(ct);
        texts.AddRange(possibleMatches
            .Where(m => !ties.Living.Contains(m.FirstPersonId) && !ties.Living.Contains(m.SecondPersonId))
            .Select(m => new Text(Notes, new(RecordTypes.PossibleMatch, m.Id), new(RecordTypes.Person, m.FirstPersonId), m.Notes)));

        var memos = await db.Memos.AsNoTracking()
            .Where(m => !m.IsPrivate)
            .Select(m => new { m.Id, m.Title, m.Text })
            .ToListAsync(ct);
        foreach (var memo in memos)
        {
            RecordRef record = new(RecordTypes.Memo, memo.Id);
            texts.Add(new Text(Title, record, record, memo.Title));
            texts.Add(new Text(Body, record, record, memo.Text));
        }

        return texts;
    }

    // The fact, relationship or association a link is to, or null when it is to something else.
    private static RecordRef? Target(Guid? factId, Guid? relationshipId, Guid? associationId) =>
        factId is { } fact ? new(RecordTypes.Fact, fact)
        : relationshipId is { } relationship ? new(RecordTypes.Relationship, relationship)
        : associationId is { } association ? new(RecordTypes.Association, association)
        : null;

    // Text a record holds itself, such as its own notes.
    private static Text Own(string detail, string type, Guid id, string? value)
    {
        RecordRef record = new(type, id);
        return new Text(detail, record, record, value);
    }

    // Leads are the records through which the record exposes the people, beside the record and the people themselves.
    private static Issue Found(
        string kind,
        string? detail,
        RecordRef record,
        IEnumerable<Guid> people,
        IEnumerable<RecordRef> leads,
        params object[] keyParts)
    {
        Guid[] ids = [.. people.Distinct().Order()];
        return new Issue(
            Issue.KeyOf(kind, keyParts),
            kind,
            Issue.FingerprintOf([detail, .. ids.Select(id => id.ToString())]),
            record,
            [
                record,
                .. ids.Select(id => new RecordRef(RecordTypes.Person, id)),
                .. leads.Distinct().OrderBy(r => r.Type, StringComparer.Ordinal).ThenBy(r => r.Id),
            ],
            detail);
    }
}
