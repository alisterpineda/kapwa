import { readPreference, removePreference, writePreference } from '../core/preferences';
import { existingPlace } from '../edit/place-choice';
import { CitationForm, emptyFact, emptyFamily, emptyForm, emptyMatch, emptyName, emptyRepositoryRow, emptyStoredRelationship } from './citation-form';

/** What was typed on the screen and left unsaved, with when it was kept. */
export interface CitationDraft {
  form: CitationForm;
  /** Milliseconds since the epoch. */
  savedAt: number;
}

/** The place a draft is kept: one for a new citation, and one for each stored citation. */
export function draftKey(citationId: string | null): string {
  return `${keyPrefix}${citationId ?? 'new'}`;
}

const keyPrefix = 'kapwa.citationDraft.';

/** Where drafts were kept before; one found there is moved to its place under the prefix of today. */
const oldKeyPrefix = 'kapwa.entryDraft.';

/** What is kept under the key, after moving there what an older screen kept for it when the key holds nothing. */
function keptText(key: string): string | null {
  const text = readPreference(key);
  if (text !== null || !key.startsWith(keyPrefix)) {
    return text;
  }
  const oldKey = oldKeyPrefix + key.slice(keyPrefix.length);
  const old = readPreference(oldKey);
  if (old !== null) {
    writePreference(key, old);
    removePreference(oldKey);
  }
  return old;
}

export function saveDraft(key: string, form: CitationForm): void {
  const draft: CitationDraft = { form, savedAt: Date.now() };
  writePreference(key, JSON.stringify(draft));
}

/** The draft kept under the key, or null when there is none or what is kept cannot be read. */
export function readDraft(key: string): CitationDraft | null {
  const text = keptText(key);
  if (text === null) {
    return null;
  }
  try {
    const draft = JSON.parse(text) as Partial<CitationDraft> | null;
    withRepositoryRows(draft?.form);
    withRelationshipNotes(draft?.form);
    withCitedPersons(draft?.form);
    withoutCouples(draft?.form);
    withoutQuotes(draft?.form);
    withPlaceChoices(draft?.form);
    withNameNotes(draft?.form);
    if (draft && typeof draft.savedAt === 'number' && hasFormShape(draft.form)) {
      return { form: draft.form, savedAt: draft.savedAt };
    }
    return null;
  } catch {
    return null;
  }
}

/** The text of a field of a kept object, trimmed, or an empty string when it is not text. */
function trimmedText(kept: Record<string, unknown>, field: string): string {
  const value = kept[field];
  return typeof value === 'string' ? value.trim() : '';
}

/** The place in the register an old draft's book, folio, side and entry number made, as one line: `bk. 2, f. 84v, no. 461`. */
function placeInSource(old: Record<string, unknown>): string {
  const folio = trimmedText(old, 'folio');
  const side = trimmedText(old, 'folioSide');
  const sideLetter = side === 'recto' ? 'r' : side === 'verso' ? 'v' : '';
  const parts = [
    trimmedText(old, 'book') && `bk. ${trimmedText(old, 'book')}`,
    folio ? `f. ${folio}${sideLetter}` : side,
    trimmedText(old, 'entryNumber') && `no. ${trimmedText(old, 'entryNumber')}`,
  ];
  return parts.filter((part) => part !== '').join(', ');
}

/**
 * A draft kept when the form had book, folio, film and the like, and a repository on a new source, gets what it typed as
 * the form has it now: the place in the source as one line, and each repository as a row. An old draft's film, image
 * number and link, or FamilySearch record ID, go into a FamilySearch row; a new source's repository into a row of its
 * own; the access date and the record date in the page's words, which have no box now, into the notes.
 */
function withRepositoryRows(form: unknown): void {
  const kept = typeof form === 'object' && form !== null ? (form as Record<string, unknown>) : null;
  const locator = kept?.['locator'];
  if (kept === null || typeof locator !== 'object' || locator === null || 'repositories' in locator) {
    return;
  }
  const old = locator as Record<string, unknown>;
  const rows: unknown[] = [];
  const row = (fields: object) => rows.push({ ...emptyRepositoryRow(rows.length), ...fields });

  const source = typeof kept['source'] === 'object' && kept['source'] !== null ? (kept['source'] as Record<string, unknown>) : null;
  if (source !== null) {
    const name = trimmedText(source, 'repositoryName');
    // A draft kept before a new source had a holding had its name chosen as it stood.
    const chosen = 'repositoryChosen' in source ? source['repositoryChosen'] === true : !('holdingNote' in source);
    if (source['mode'] === 'new' && name !== '' && chosen) {
      row({ repositoryName: name, chosen: true });
    }
    for (const field of ['repositoryName', 'repositoryChosen', 'holdingNote', 'holdingUrl']) {
      delete source[field];
    }
  }

  const copyPlace = [trimmedText(old, 'film') && `film ${trimmedText(old, 'film')}`, trimmedText(old, 'imageNumber') && `image ${trimmedText(old, 'imageNumber')}`]
    .filter((part) => part !== '')
    .join(', ');
  const recordId = trimmedText(old, 'recordId');
  const link = recordId ? `https://www.familysearch.org/ark:/61903/${recordId}` : trimmedText(old, 'url');
  if (copyPlace !== '' || link !== '') {
    const at = rows.findIndex((item) => (item as { repositoryName: string }).repositoryName === 'FamilySearch');
    const copy = { repositoryName: 'FamilySearch', chosen: true, locator: copyPlace, url: link };
    if (at >= 0) {
      rows[at] = { ...(rows[at] as object), ...copy };
    } else {
      row(copy);
    }
  }

  const added = [
    trimmedText(old, 'accessDate') && `Accessed: ${trimmedText(old, 'accessDate')}`,
    trimmedText(old, 'dateAsWritten') && `Date as written: ${trimmedText(old, 'dateAsWritten')}`,
  ].filter((part) => part !== '');
  const notes = [trimmedText(old, 'notes'), added.join('\n')].filter((part) => part !== '');
  kept['locator'] = {
    locator: placeInSource(old),
    date: typeof old['date'] === 'string' ? old['date'] : '',
    notes: notes.join('\n\n'),
    repositories: rows,
  };
}

/** A draft kept before a relationship had notes gets blank notes on each of its stored relationships. */
function withRelationshipNotes(form: unknown): void {
  const stored = typeof form === 'object' && form !== null ? (form as Record<string, unknown>)['storedRelationships'] : null;
  if (!Array.isArray(stored)) {
    return;
  }
  for (const item of stored) {
    if (typeof item === 'object' && item !== null && !('notes' in item)) {
      (item as Record<string, unknown>)['notes'] = '';
    }
  }
}

/**
 * A draft kept when a citation name had a description gets it as the name's notes, in the same place among the row's
 * fields, so the row compares equal to the same row as read.
 */
function withNameNotes(form: unknown): void {
  const names = typeof form === 'object' && form !== null ? (form as Record<string, unknown>)['names'] : null;
  if (!Array.isArray(names)) {
    return;
  }
  names.forEach((item: unknown, at) => {
    if (typeof item === 'object' && item !== null && 'description' in item && !('notes' in item)) {
      names[at] = Object.fromEntries(Object.entries(item).map(([field, value]) => (field === 'description' ? ['notes', value] : [field, value])));
    }
  });
}

/**
 * A draft kept before fact lines carried person IDs gets its lines' names as people with no ID; restoring it over a
 * stored citation then takes each stored line's people from the citation as read. The people go where the names
 * were, so a line keeps the order of its fields and compares equal to the same line as read.
 */
function withCitedPersons(form: unknown): void {
  const facts = typeof form === 'object' && form !== null ? (form as Record<string, unknown>)['facts'] : null;
  if (!Array.isArray(facts)) {
    return;
  }
  facts.forEach((item: unknown, at) => {
    if (typeof item !== 'object' || item === null || 'citedPersons' in item) {
      return;
    }
    facts[at] = Object.fromEntries(
      Object.entries(item).map(([field, value]) =>
        field === 'personNames' && Array.isArray(value)
          ? ['citedPersons', value.filter((name) => typeof name === 'string').map((name) => ({ personId: null, name }))]
          : [field, value],
      ),
    );
  });
}

/** A draft kept when the form had couple lines loses them, and the couple relationships among its stored ones. */
function withoutCouples(form: unknown): void {
  if (typeof form !== 'object' || form === null) {
    return;
  }
  const kept = form as Record<string, unknown>;
  delete kept['couples'];
  if (Array.isArray(kept['storedRelationships'])) {
    kept['storedRelationships'] = kept['storedRelationships'].filter((item) => !(typeof item === 'object' && item !== null && (item as Record<string, unknown>)['kind'] === 'couple'));
  }
}

/**
 * A draft kept when lines had quotes, and fact lines a date and a place as written, loses those fields, so a line compares
 * equal to the same line as read.
 */
function withoutQuotes(form: unknown): void {
  if (typeof form !== 'object' || form === null) {
    return;
  }
  const kept = form as Record<string, unknown>;
  const drop = (part: string, fields: string[]) => {
    if (Array.isArray(kept[part])) {
      for (const item of kept[part]) {
        if (typeof item === 'object' && item !== null) {
          for (const field of fields) {
            delete (item as Record<string, unknown>)[field];
          }
        }
      }
    }
  };
  drop('facts', ['quote', 'dateAsWritten', 'placeAsWritten']);
  drop('families', ['quote']);
  drop('storedRelationships', ['quote']);
}

/**
 * A draft kept when fact lines had a place ID and name gets the place as a choice of an existing place, in the field
 * the ID was in, so a line compares equal to the same line as read.
 */
function withPlaceChoices(form: unknown): void {
  const facts = typeof form === 'object' && form !== null ? (form as Record<string, unknown>)['facts'] : null;
  if (!Array.isArray(facts)) {
    return;
  }
  facts.forEach((item: unknown, at) => {
    if (typeof item !== 'object' || item === null || 'place' in item || !('placeId' in item)) {
      return;
    }
    const old = item as Record<string, unknown>;
    const id = typeof old['placeId'] === 'string' ? old['placeId'] : null;
    const name = typeof old['placeName'] === 'string' ? old['placeName'] : '';
    facts[at] = Object.fromEntries(
      Object.entries(old)
        .filter(([field]) => field !== 'placeName')
        .map(([field, value]) => (field === 'placeId' ? ['place', id === null ? null : existingPlace(id, name)] : [field, value])),
    );
  });
}

/**
 * Whether what was kept has every part of the form as the form has it now, and every row and line of those parts has
 * every field, so a draft from an older screen is not opened.
 */
function hasFormShape(kept: unknown): kept is CitationForm {
  if (typeof kept !== 'object' || kept === null) {
    return false;
  }
  const blank = emptyForm();
  const form = kept as Record<string, unknown>;
  const everyItem = (part: string, row: object, whenSet: Record<string, object> = {}) =>
    Array.isArray(form[part]) && (form[part] as unknown[]).every((item) => sameShape(item, row, whenSet));
  return (
    Object.entries(blank).every(([part, value]) =>
      Array.isArray(value) ? Array.isArray(form[part]) : typeof form[part] === 'object' && form[part] !== null && !Array.isArray(form[part]),
    ) &&
    sameShape(form['source'], blank.source) &&
    sameShape(form['locator'], blank.locator) &&
    (form['locator'] as { repositories: unknown[] }).repositories.every((row) => sameShape(row, emptyRepositoryRow(0))) &&
    everyItem('names', emptyName(0), { match: emptyMatch() }) &&
    everyItem('facts', emptyFact(0, 'birth')) &&
    everyItem('families', emptyFamily(0)) &&
    everyItem('storedRelationships', emptyStoredRelationship())
  );
}

/**
 * Whether `kept` has every field of `blank`: a list where it has a list, an object that has the fields of the blank
 * one, and the same type where it has a string, number or boolean. A field the blank holds as null is only checked
 * for being there, unless `whenSet` gives the blank its value must have the fields of when it is not null.
 */
function sameShape(kept: unknown, blank: object, whenSet: Record<string, object> = {}): boolean {
  if (typeof kept !== 'object' || kept === null || Array.isArray(kept)) {
    return false;
  }
  const row = kept as Record<string, unknown>;
  return Object.entries(blank).every(([field, value]) => {
    if (!(field in row)) {
      return false;
    }
    const have = row[field];
    if (value === null && field in whenSet) {
      return have === null || sameShape(have, whenSet[field]);
    }
    if (Array.isArray(value)) {
      return Array.isArray(have);
    }
    if (typeof value === 'object' && value !== null) {
      return sameShape(have, value);
    }
    return value === null || typeof have === typeof value;
  });
}

export function clearDraft(key: string): void {
  removePreference(key);
}
