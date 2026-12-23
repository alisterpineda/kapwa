using Kapwa.Core.Model;
using Kapwa.Core.Reads;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Writes;

public partial class TreeWrites
{
    public async Task<Guid> CreatePersonAsync(string sex, string? notes, CancellationToken ct)
    {
        RequireRun();
        CheckPerson(sex, notes);

        Person person = new() { CreatedAt = clock.GetUtcNow(), Sex = sex, Notes = notes };
        db.Persons.Add(person);
        await db.SaveChangesAsync(ct);
        return person.Id;
    }

    public async Task UpdatePersonAsync(Guid personId, string sex, string? notes, CancellationToken ct)
    {
        RequireRun();
        CheckPerson(sex, notes);

        Person person = await LoadAsync<Person>(personId, ct);
        person.Sex = sex;
        person.Notes = notes;
        MarkUpdated(person);
        await db.SaveChangesAsync(ct);
    }

    // Sets the person's photo, or clears it when the key is null.
    public async Task SetPersonPhotoAsync(Guid personId, string? key, Guid? fromMediaId, Guid? fromCitationImageId, PhotoFrameView? frame, CancellationToken ct)
    {
        RequireRun();

        Person person = await LoadAsync<Person>(personId, ct);
        person.PhotoKey = key;
        person.PhotoFromMediaId = key is null ? null : fromMediaId;
        person.PhotoFromCitationImageId = key is null ? null : fromCitationImageId;
        person.PhotoFrameLeft = key is null ? null : frame?.Left;
        person.PhotoFrameTop = key is null ? null : frame?.Top;
        person.PhotoFrameWidth = key is null ? null : frame?.Width;
        person.PhotoFrameHeight = key is null ? null : frame?.Height;
        MarkUpdated(person);
        await db.SaveChangesAsync(ct);
    }

    public async Task UpdatePersonNameAsync(Guid personNameId, string nameAsWritten, int order, string? sortKey, string? type, CancellationToken ct)
    {
        RequireRun();
        CheckPersonName(nameAsWritten, order, sortKey, type);

        PersonName name = await LoadAsync<PersonName>(personNameId, ct);
        SetPersonNameText(name, nameAsWritten, sortKey);
        name.Order = order;
        name.Type = type;
        MarkUpdated(name);
        await db.SaveChangesAsync(ct);
    }

    public async Task<Guid> CreatePersonNameAsync(Guid person, string nameAsWritten, int order, string? sortKey, string? type, CancellationToken ct)
    {
        RequireRun();
        CheckPersonName(nameAsWritten, order, sortKey, type);

        Guid personId = await ResolveAsync<Person>(person, ct);
        PersonName name = new() { CreatedAt = clock.GetUtcNow(), PersonId = personId, NameAsWritten = nameAsWritten, Order = order, Type = type };
        SetPersonNameText(name, nameAsWritten, sortKey);
        db.PersonNames.Add(name);
        await db.SaveChangesAsync(ct);
        return name.Id;
    }

    public async Task<Guid> CreateNamePartAsync(Guid personName, int position, string type, string value, CancellationToken ct)
    {
        RequireRun();
        CheckMember(type, Vocabulary.NamePartTypes, "invalid_value", "The name part type");
        CheckRequiredText(value, TextLimits.Short, "A name part needs a value.");
        CheckNotNegative(position, "The position");

        Guid nameId = await ResolveAsync<PersonName>(personName, ct);
        NamePart part = new() { CreatedAt = clock.GetUtcNow(), PersonNameId = nameId, Position = position, Type = type, Value = value, SearchText = TextNormalizer.Normalize(value) };
        db.NameParts.Add(part);
        await db.SaveChangesAsync(ct);
        return part.Id;
    }

    // A move that takes a person's last name is refused at the end of the run unless the person is deleted in it too.
    public async Task MovePersonNameAsync(Guid personNameId, Guid person, int order, CancellationToken ct)
    {
        RequireRun();
        CheckNotNegative(order, "The order");

        PersonName name = await LoadAsync<PersonName>(personNameId, ct);
        Guid personId = await ResolveAsync<Person>(person, ct);
        run.PersonsWhoLostAName.Add(name.PersonId);
        name.PersonId = personId;
        name.Order = order;
        MarkUpdated(name);
        await db.SaveChangesAsync(ct);
    }

    public async Task MergePersonAsync(Guid personId, Guid into, CancellationToken ct)
    {
        RequireRun();

        Person person = await LoadAsync<Person>(personId, ct);
        Guid intoId = await ResolveAsync<Person>(into, ct);
        if (intoId == person.Id)
        {
            throw new WriteRejectedException("invalid_merge", "A person cannot be merged into themselves.");
        }

        if (await PersonInUseAsync(person) || await db.ResearchNoteLinks.AnyAsync(l => l.PersonId == person.Id, ct))
        {
            throw new WriteRejectedException("record_in_use", "The person is still used by other records and cannot be merged.");
        }

        person.MergedIntoPersonId = intoId;
        person.DeletedAt = clock.GetUtcNow();
        MarkUpdated(person);
        await db.SaveChangesAsync(ct);
    }

    // For a caller that reads about a person before writing: refuses a merged person with the person to use, and a missing
    // one with the message.
    internal async Task RequirePersonAsync(Guid personId, string message, CancellationToken ct)
    {
        if (await db.Persons.AnyAsync(p => p.Id == personId, ct))
        {
            return;
        }

        await RefuseMergedPersonAsync(personId, ct);
        throw new WriteRejectedException("record_not_found", message);
    }

    private static void CheckPerson(string sex, string? notes)
    {
        CheckMember(sex, Vocabulary.Sexes, "invalid_value", "The sex");
        CheckText(notes, TextLimits.Notes);
    }

    private static void CheckPersonName(string nameAsWritten, int order, string? sortKey, string? type)
    {
        CheckRequiredText(nameAsWritten, TextLimits.Short, "A person needs a name as written.");

        CheckNotNegative(order, "The order");
        CheckText(sortKey, TextLimits.Short);
        CheckOptionalMember(type, Vocabulary.NameTypes, "invalid_value", "The name type");
    }

    // Writes a name's spelling with the text it is searched by; the sort key is the normalized spelling unless one is given.
    private static void SetPersonNameText(PersonName name, string nameAsWritten, string? sortKey)
    {
        name.NameAsWritten = nameAsWritten;
        name.SearchText = TextNormalizer.Normalize(nameAsWritten);
        name.SortKey = sortKey ?? name.SearchText;
    }
}
