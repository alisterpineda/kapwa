using Kapwa.Core.Evidence;
using Kapwa.Core.Model;
using Kapwa.Core.Reads;
using Kapwa.Core.Writes;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

// Applies a patch to a stored citation: it reads what is stored, lays the patch over it as a save that lists only the rows the patch
// names, and runs that save, all in one batch. The browser's save and this one share one engine.
public class CitationPatchService(TreeWriter writer, CitationSaveService saves, TreeWrites writes, KapwaDbContext db)
{
    // The ref a stored name takes in the save, which a name the patch adds may not use.
    internal const string StoredRefPrefix = "stored:";

    private static readonly string[] CitationClears = ["locator", "notes", "date", "transcription"];
    private static readonly string[] CopyClears = ["locator", "url"];
    private static readonly string[] NameClears = ["notes", "role"];
    private static readonly string[] ImageClears = ["name", "repositoryName"];

    // Answers the run's batch ID, or null when the patch changed nothing.
    public async Task<Guid?> UpdateAsync(Actor actor, Guid citationId, CitationPatch patch, CancellationToken ct)
    {
        if (patch is null)
        {
            throw new WriteRejectedException("invalid_value", "The changes are required.");
        }

        return await writer.RunAsync(
            actor,
            async ct =>
            {
                Citation citation = await db.Citations.AsNoTracking().FirstOrDefaultAsync(c => c.Id == citationId, ct)
                    ?? throw new WriteRejectedException("record_not_found", "The citation does not exist.");
                Dictionary<Guid, CitationName> names = await db.CitationNames.AsNoTracking()
                    .Where(n => n.CitationId == citationId)
                    .ToDictionaryAsync(n => n.Id, ct);
                Dictionary<Guid, StoredCopy> copies = await db.CitationHoldings.AsNoTracking()
                    .Where(c => c.CitationId == citationId)
                    .Join(db.Holdings, c => c.HoldingId, h => h.Id, (c, h) => new StoredCopy(c.Id, h.RepositoryId, c.Locator, c.Url))
                    .ToDictionaryAsync(c => c.Id, ct);

                Dictionary<Guid, CitationImage> images = await db.CitationImages.AsNoTracking()
                    .Where(i => i.CitationId == citationId)
                    .ToDictionaryAsync(i => i.Id, ct);
                CheckImages(patch, images);

                List<CitationSaveName> nameRows = MergeNames(patch, names);
                List<CitationSaveFact> facts = MergeFacts(patch, names, nameRows);
                List<CitationSaveRelationship> relationships = MergeRelationships(patch, names, nameRows);
                CitationSave save = new(
                    null,
                    null,
                    MergeCitation(citation, patch, copies),
                    nameRows,
                    facts,
                    relationships,
                    new CitationSaveRemovals(patch.RemoveNameIds, patch.RemoveLinkIds, patch.RemoveLinkIdsWithFactOrRelationship, patch.RemoveCopyIds, patch.RemoveTranslationLanguages));
                await saves.UpdateAsync(actor, citationId, save, ct);
                await ChangeImagesAsync(patch, citationId, ct);
                foreach (Guid imageId in patch.RemoveImageIds ?? [])
                {
                    await writes.DeleteAsync(RecordTypes.CitationImage, imageId, ct);
                }
            },
            ct);
    }

    // Refuses an image change or removal that names a null item, an image that is not the citation's, an image twice, or a value both
    // given and cleared, before anything is written.
    private static void CheckImages(CitationPatch patch, Dictionary<Guid, CitationImage> stored)
    {
        HashSet<Guid> changed = [];
        foreach (CitationImageChange? change in patch.ChangeImages ?? [])
        {
            if (change is null)
            {
                throw new WriteRejectedException("invalid_value", "An image to change must not be null.");
            }

            if (!stored.ContainsKey(change.Id))
            {
                throw new WriteRejectedException("record_not_found", "An image to change is not an image of this citation.");
            }

            if (!changed.Add(change.Id))
            {
                throw new WriteRejectedException("invalid_value", "An image is changed more than once.");
            }

            HashSet<string> cleared = PatchValues.Cleared(change.Clear, ImageClears);
            if (cleared.Contains("name") && change.Name is not null)
            {
                throw new WriteRejectedException("invalid_value", "name is both given and cleared.");
            }

            if (cleared.Contains("repositoryName") && change.RepositoryName is not null)
            {
                throw new WriteRejectedException("invalid_value", "repositoryName is both given and cleared.");
            }
        }

        HashSet<Guid> removed = [];
        foreach (Guid id in patch.RemoveImageIds ?? [])
        {
            if (!stored.ContainsKey(id))
            {
                throw new WriteRejectedException("record_not_found", "An image to remove is not an image of this citation.");
            }

            if (!removed.Add(id) || changed.Contains(id))
            {
                throw new WriteRejectedException("invalid_value", "An image is changed or removed more than once.");
            }
        }
    }

    // Applies the image changes after the save, so a copy the same call added can be named and a copy it removed is already cleared.
    private async Task ChangeImagesAsync(CitationPatch patch, Guid citationId, CancellationToken ct)
    {
        if (patch.ChangeImages is not { Count: > 0 } changes)
        {
            return;
        }

        List<CitationHoldingView> copies = (await ReadQueries.CopiesAsync(db, [citationId], ct))[citationId].ToList();
        foreach (CitationImageChange change in changes)
        {
            CitationImage image = await db.CitationImages.AsNoTracking().SingleAsync(i => i.Id == change.Id, ct);
            HashSet<string> cleared = PatchValues.Cleared(change.Clear, ImageClears);
            string? given = MediaService.CleanName(change.Name);
            string? name = cleared.Contains("name") ? null : given ?? image.Name;

            Guid? copyId = image.CitationHoldingId;
            if (cleared.Contains("repositoryName"))
            {
                copyId = null;
            }
            else if (change.RepositoryName is not null)
            {
                copyId = MediaService.CopyAt(copies, change.RepositoryName);
            }

            await writes.UpdateCitationImageAsync(change.Id, name, copyId, ct);
        }
    }

    private static NewCitation MergeCitation(Citation citation, CitationPatch patch, Dictionary<Guid, StoredCopy> stored)
    {
        HashSet<string> cleared = PatchValues.Cleared(patch.Clear, CitationClears);
        List<NewCitationRepository> copies = [];
        HashSet<Guid> changed = [];
        foreach (CitationCopyChange? change in patch.ChangeCopies ?? [])
        {
            if (change is null)
            {
                throw new WriteRejectedException("invalid_value", "A copy to change must not be null.");
            }

            if (!stored.TryGetValue(change.Id, out StoredCopy? copy))
            {
                throw new WriteRejectedException("record_not_found", "A copy to change is not a copy of this citation.");
            }

            if (!changed.Add(change.Id))
            {
                throw new WriteRejectedException("invalid_value", "A copy is changed more than once.");
            }

            HashSet<string> copyCleared = PatchValues.Cleared(change.Clear, CopyClears);
            copies.Add(new NewCitationRepository(
                RepositoryId: copy.RepositoryId,
                Locator: PatchValues.Overlay("locator", change.Locator, copy.Locator, copyCleared),
                Url: PatchValues.Overlay("url", change.Url, copy.Url, copyCleared),
                Id: copy.Id));
        }

        foreach (CitationCopyAdd? add in patch.AddCopies ?? [])
        {
            if (add is null)
            {
                throw new WriteRejectedException("invalid_value", "A copy to add must not be null.");
            }

            copies.Add(new NewCitationRepository(RepositoryName: add.RepositoryName, Locator: add.Locator, Url: add.Url));
        }

        return new NewCitation(
            PatchValues.Overlay("locator", patch.Locator, citation.Locator, cleared),
            PatchValues.Overlay("notes", patch.Notes, citation.Notes, cleared),
            PatchValues.Overlay("date", patch.Date, citation.Date, cleared),
            copies.Count > 0 ? copies : null,
            PatchValues.Overlay("transcription", patch.Transcription, citation.Transcription, cleared),
            patch.SetTranslations);
    }

    // One save row for each stored name the patch changes, with its stored values under the change, then one for each name it adds.
    private static List<CitationSaveName> MergeNames(CitationPatch patch, Dictionary<Guid, CitationName> stored)
    {
        List<CitationSaveName> rows = [];
        HashSet<Guid> changed = [];
        foreach (CitationNameChange? change in patch.ChangeNames ?? [])
        {
            if (change is null)
            {
                throw new WriteRejectedException("invalid_value", "A name to change must not be null.");
            }

            if (!stored.TryGetValue(change.Id, out CitationName? name))
            {
                throw new WriteRejectedException("record_not_found", "A name to change is not a name of this citation.");
            }

            if (!changed.Add(change.Id))
            {
                throw new WriteRejectedException("invalid_value", "A name is changed more than once.");
            }

            rows.Add(ChangedName(change, name));
        }

        foreach (CitationNameAdd? add in patch.AddNames ?? [])
        {
            if (add is null)
            {
                throw new WriteRejectedException("invalid_value", "A name to add must not be null.");
            }

            if (add.Ref?.StartsWith(StoredRefPrefix, StringComparison.Ordinal) == true)
            {
                throw new WriteRejectedException("invalid_value", $"A name ref must not start with {StoredRefPrefix}.");
            }

            rows.Add(new CitationSaveName(add.Ref!, null, add.NameAsWritten, add.Notes, add.PersonId, add.Person, add.Role));
        }

        return rows;
    }

    // A stored name with a change laid over it. A link is refused while the name is linked to another person, unless the change also
    // unlinks it; a link to the person it already has changes nothing.
    private static CitationSaveName ChangedName(CitationNameChange change, CitationName name)
    {
        if (change.LinkPersonId is not null && change.LinkPerson is not null)
        {
            throw new WriteRejectedException("invalid_value", "A name to change gives both linkPersonId and linkPerson; give one or neither.");
        }

        if (change.NameAsWritten is not null && string.IsNullOrWhiteSpace(change.NameAsWritten))
        {
            throw new WriteRejectedException("invalid_value", "A name must not be blank.");
        }

        bool links = change.LinkPersonId is not null || change.LinkPerson is not null;
        if (links && !change.Unlink && name.PersonId is { } current && change.LinkPersonId != current)
        {
            throw new WriteRejectedException("already_linked", "The citation name is already linked to another person.");
        }

        Guid? personId = change.LinkPersonId ?? (change.LinkPerson is not null || change.Unlink ? null : name.PersonId);
        HashSet<string> cleared = PatchValues.Cleared(change.Clear, NameClears);
        return new CitationSaveName(
            StoredRef(name.Id),
            name.Id,
            change.NameAsWritten ?? name.NameAsWritten,
            PatchValues.Overlay("notes", change.Notes, name.Notes, cleared),
            personId,
            change.LinkPerson,
            PatchValues.Overlay("role", change.Role, name.Role, cleared));
    }

    // One save row for each fact the patch adds. It never names a stored fact line, so the save never rewrites a fact this citation
    // already cites; a fact cited by FactId takes nothing else, since a citation never changes what it cites.
    private static List<CitationSaveFact> MergeFacts(CitationPatch patch, Dictionary<Guid, CitationName> stored, List<CitationSaveName> nameRows)
    {
        List<CitationSaveFact> rows = [];
        IReadOnlyList<CitationFactAdd> facts = patch.AddFacts ?? [];
        for (int index = 0; index < facts.Count; index++)
        {
            CitationFactAdd? fact = facts[index]
                ?? throw new WriteRejectedException("invalid_value", "A fact to add must not be null.");
            if (fact.FactId is { } factId)
            {
                if (fact.Type is not null || fact.Participants is { Count: > 0 } || fact.Value is not null || fact.Date is not null
                    || fact.PlaceId is not null || fact.Notes is not null)
                {
                    throw new WriteRejectedException(
                        "invalid_value", $"Fact {index} cites a fact by factId, which takes nothing else; change the fact itself with update_fact.");
                }

                rows.Add(new CitationSaveFact(null, null, null, factId, null, null, null));
                continue;
            }

            List<CitationSaveParticipant>? participants = fact.Participants?
                .Select(p => p is null
                    ? throw new WriteRejectedException("invalid_value", $"A participant of fact {index} must not be null.")
                    : new CitationSaveParticipant(NameRef(p.Name, p.CitationNameId, $"A participant of fact {index}", stored, nameRows), p.Role))
                .ToList();
            rows.Add(new CitationSaveFact(null, fact.Type, participants, null, fact.Value, fact.Date, fact.PlaceId, fact.Notes));
        }

        return rows;
    }

    private static List<CitationSaveRelationship> MergeRelationships(CitationPatch patch, Dictionary<Guid, CitationName> stored, List<CitationSaveName> nameRows)
    {
        List<CitationSaveRelationship> rows = [];
        IReadOnlyList<CitationRelationshipAdd> relationships = patch.AddRelationships ?? [];
        for (int index = 0; index < relationships.Count; index++)
        {
            CitationRelationshipAdd? relationship = relationships[index]
                ?? throw new WriteRejectedException("invalid_value", "A relationship to add must not be null.");
            rows.Add(new CitationSaveRelationship(
                null,
                NameRef(relationship.From, relationship.FromCitationNameId, $"The parent of relationship {index}", stored, nameRows),
                NameRef(relationship.To, relationship.ToCitationNameId, $"The child of relationship {index}", stored, nameRows),
                relationship.RelationshipType,
                relationship.Status,
                relationship.Notes));
        }

        return rows;
    }

    // The save ref of a person a fact or relationship names: the ref of a name the call adds, or the ref of a stored name. A stored
    // name the call does not change gets a row with its stored values, so the save writes nothing to it and the ref resolves to its person.
    private static string NameRef(string? reference, Guid? citationNameId, string what, Dictionary<Guid, CitationName> stored, List<CitationSaveName> nameRows)
    {
        if ((reference is null) == (citationNameId is null))
        {
            throw new WriteRejectedException("invalid_value", $"{what} gives exactly one of a name ref and a citationNameId.");
        }

        if (reference is not null)
        {
            return reference.StartsWith(StoredRefPrefix, StringComparison.Ordinal)
                ? throw new WriteRejectedException("invalid_value", $"{what} names a stored name by ref; give its citationNameId.")
                : reference;
        }

        Guid nameId = citationNameId!.Value;
        string storedRef = StoredRef(nameId);
        if (!nameRows.Any(r => r.Ref == storedRef))
        {
            if (!stored.TryGetValue(nameId, out CitationName? name))
            {
                throw new WriteRejectedException("record_not_found", $"{what} names a name that is not a name of this citation.");
            }

            nameRows.Add(new CitationSaveName(storedRef, nameId, name.NameAsWritten, name.Notes, name.PersonId, null, name.Role));
        }

        return storedRef;
    }

    internal static string StoredRef(Guid nameId) => StoredRefPrefix + nameId;

    private sealed record StoredCopy(Guid Id, Guid RepositoryId, string? Locator, string? Url);
}
