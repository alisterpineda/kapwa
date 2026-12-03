import { readableDate } from '../core/dates';
import { EntrySaveFact, EntrySaveName, EntrySaveRelationship, EntrySaveRequest, NewCitationFields, NewSource } from '../core/models';
import { factBoxes, factPeople, maritalStatuses, roleFor } from '../core/vocabulary';
import { textOrNull } from '../edit/save-state';

const externalIdSystem = 'familysearch';

/** Which source the entry is under: none yet, one found in the tree, or a new one described on the form. */
export interface SourceChoice {
  mode: 'none' | 'existing' | 'new';
  /** The ID of the chosen source, when `mode` is `existing`. */
  id: string | null;
  /** What the source box holds: the title of the chosen or new source, or the text searched for. */
  title: string;
  repositoryName: string;
  notes: string;
}

/** The locator boxes as typed. */
export interface LocatorForm {
  book: string;
  folio: string;
  folioSide: string;
  entryNumber: string;
  film: string;
  imageNumber: string;
  url: string;
  accessDate: string;
  recordId: string;
  notes: string;
}

/** The people in the tree whose name is the same text as the one typed in a row. */
export interface NameMatch {
  /** How many people have it. */
  count: number;
  /** The one person, when `count` is 1. */
  personId: string | null;
  personName: string;
}

/** A name written in the entry, as typed. */
export interface NameRow {
  /** Tells the row apart from the others while rows come and go. */
  key: number;
  nameAsWritten: string;
  description: string;
  /** Whether the row is a name only, linked to a person in the tree, or makes a new person when saved. */
  link: 'none' | 'person' | 'new';
  personId: string | null;
  /** The name of the linked person, for showing. */
  personName: string;
  /** The sex of the person a `new` row makes. */
  sex: string;
  /** Who the tree search found with this row's name, while the question is still open. */
  match: NameMatch | null;
  /** The name for which the user answered that it is not the person found. */
  declined: string | null;
}

export function emptyName(key: number): NameRow {
  return { key, nameAsWritten: '', description: '', link: 'none', personId: null, personName: '', sex: 'unknown', match: null, declined: null };
}

/** The key for the next row or line of a list: one above the highest in use. */
export function nextKey(items: readonly { key: number }[]): number {
  return items.reduce((top, item) => Math.max(top, item.key), -1) + 1;
}

function isEmptyName(row: NameRow): boolean {
  return row.nameAsWritten.trim() === '' && row.description.trim() === '' && row.link === 'none';
}

/** The rows with an empty one after them, so there is always a row to type the next name in. */
export function withTrailingEmptyName(rows: NameRow[]): NameRow[] {
  const last = rows[rows.length - 1];
  if (last && isEmptyName(last)) {
    return rows;
  }
  return [...rows, emptyName(nextKey(rows))];
}

/** A fact the entry states, as typed. */
export interface FactLine {
  /** Tells the line apart from the others while lines come and go. */
  key: number;
  type: string;
  /** The keys of the name rows the fact is about: one or more, or for a marriage two, with -1 for a place not yet chosen. */
  people: number[];
  value: string;
  dateAsWritten: string;
  date: string;
  placeAsWritten: string;
  placeId: string | null;
  /** The name of the chosen place, for showing. */
  placeName: string;
  quote: string;
  /** The ID of a fact the person already has, when the line cites it instead of stating a new one. */
  existingFactId: string | null;
}

/** A new line for a fact of this type, about no one yet. */
export function emptyFact(key: number, type: string): FactLine {
  return {
    key,
    type,
    people: factPeople(type) === 'pair' ? [-1, -1] : [],
    value: type === 'marital_status' ? maritalStatuses[0] : '',
    dateAsWritten: '',
    date: '',
    placeAsWritten: '',
    placeId: null,
    placeName: '',
    quote: '',
    existingFactId: null,
  };
}

/** The name rows a fact can be about: those linked to a person or marked as a new one, and written. */
export function namedPeople(rows: NameRow[]): NameRow[] {
  return rows.filter((row) => row.nameAsWritten.trim() !== '' && row.link !== 'none');
}

/** The keys of the name rows a fact or relationship can be about. */
function openKeys(rows: NameRow[]): Set<number> {
  return new Set(namedPeople(rows).map((row) => row.key));
}

/** The person in the tree the name row with this key is linked to, or null for a new person or a name that makes none. */
export function linkedPersonId(rows: NameRow[], key: number): string | null {
  const row = rows.find((r) => r.key === key);
  return row && row.link === 'person' ? row.personId : null;
}

/** The ref each written name row is saved under, by the row's key. */
export function nameRefs(rows: NameRow[]): Map<number, string> {
  const refs = new Map<number, string>();
  for (const row of rows.filter((r) => r.nameAsWritten.trim() !== '')) {
    refs.set(row.key, `n${refs.size}`);
  }
  return refs;
}

/** The name rows a fact line is about that can still be about: a row since cleared or unlinked is dropped. */
function peopleOf(line: FactLine, rows: NameRow[]): number[] {
  const open = openKeys(rows);
  return line.people.filter((key) => open.has(key));
}

/** A line naming a child and the parents the entry states. */
export interface FamilyLine {
  /** Tells the line apart from the others while lines come and go. */
  key: number;
  /** The key of the child's name row, or -1 when none is chosen. */
  child: number;
  /** The keys of the parents' name rows, or -1 for a parent not chosen. The second may stay empty. */
  parents: [number, number];
  /** The kind of parent-child relationship, as the tree stores it. */
  type: string;
  quote: string;
}

/** A line naming a married couple. */
export interface CoupleLine {
  /** Tells the line apart from the others while lines come and go. */
  key: number;
  /** The keys of the two people's name rows, or -1 for one not chosen. */
  people: [number, number];
  quote: string;
}

export function emptyFamily(key: number): FamilyLine {
  return { key, child: -1, parents: [-1, -1], type: 'birth', quote: '' };
}

export function emptyCouple(key: number): CoupleLine {
  return { key, people: [-1, -1], quote: '' };
}

/** The parents a family line names that can still be named: a row since cleared or unlinked is dropped. */
export function familyParents(line: FamilyLine, rows: NameRow[]): number[] {
  const open = openKeys(rows);
  return line.parents.filter((key) => open.has(key));
}

/** The child a family line names, or -1 when that name row is gone. */
export function familyChild(line: FamilyLine, rows: NameRow[]): number {
  return openKeys(rows).has(line.child) ? line.child : -1;
}

/** The two people a couple line names, each -1 when that name row is gone. */
export function couplePeople(line: CoupleLine, rows: NameRow[]): [number, number] {
  const open = openKeys(rows);
  return [open.has(line.people[0]) ? line.people[0] : -1, open.has(line.people[1]) ? line.people[1] : -1];
}

/**
 * The form with its name rows replaced. A fact line that cites a fact a person already has goes back to stating a new
 * fact when its name row no longer stands for that person, since the cited fact is the earlier person's.
 */
export function withNames(form: EntryForm, names: NameRow[]): EntryForm {
  const facts = form.facts.map((line) => {
    if (line.existingFactId === null) {
      return line;
    }
    const now = line.people.length === 1 ? linkedPersonId(names, line.people[0]) : null;
    return now !== null && now === linkedPersonId(form.names, line.people[0]) ? line : { ...line, existingFactId: null };
  });
  return { ...form, names, facts };
}

/** What the user removes from a stored entry when saving it. */
export interface FormRemovals {
  nameIds: string[];
  citationLinkIds: string[];
  citationLinkIdsWithConclusion: string[];
}

/** Everything the entry screen holds, as one plain object that is replaced on each change. */
export interface EntryForm {
  source: SourceChoice;
  locator: LocatorForm;
  names: NameRow[];
  facts: FactLine[];
  families: FamilyLine[];
  couples: CoupleLine[];
  removals: FormRemovals;
}

export function emptyForm(): EntryForm {
  return {
    source: { mode: 'none', id: null, title: '', repositoryName: '', notes: '' },
    locator: {
      book: '',
      folio: '',
      folioSide: '',
      entryNumber: '',
      film: '',
      imageNumber: '',
      url: '',
      accessDate: '',
      recordId: '',
      notes: '',
    },
    names: [emptyName(0)],
    facts: [],
    families: [],
    couples: [],
    removals: { nameIds: [], citationLinkIds: [], citationLinkIdsWithConclusion: [] },
  };
}

/** The entry number after this one: one higher when it is all digits, keeping its width, and empty otherwise. */
export function nextEntryNumber(entryNumber: string): string {
  const text = entryNumber.trim();
  return /^\d+$/.test(text) ? (BigInt(text) + 1n).toString().padStart(text.length, '0') : '';
}

/**
 * The form for the entry after one just saved: the same source (chosen by the ID the save returned, so a source the
 * save made is now an existing one), book, film, folio, side and image number, the next entry number, and nothing else.
 */
export function nextEntryForm(saved: EntryForm, sourceId: string): EntryForm {
  const blank = emptyForm();
  const { book, folio, folioSide, film, imageNumber, entryNumber } = saved.locator;
  return {
    ...blank,
    source: { ...blank.source, mode: 'existing', id: sourceId, title: saved.source.title },
    locator: { ...blank.locator, book, folio, folioSide, film, imageNumber, entryNumber: nextEntryNumber(entryNumber) },
  };
}

/** The messages that block a save, each under the key of the part of the form it belongs to. */
export type Problems = Record<string, string>;

export const noSourceMessage = 'Choose a source or add a new one.';
export const nameNeededMessage = 'Type the name, or clear this row.';
export const nameUnansweredMessage = 'Answer whether this is the same person.';
export const noWhoMessage = 'Choose who this fact is about.';
export const marriagePeopleMessage = 'A marriage needs two different people.';
export const dateFormsMessage = 'Use a date like 1917-10-14, 1917-10, 1917, 14 Oct 1917 or abt 1917.';
export const noFamilyMessage = 'Choose the child and at least one parent.';
export const noCoupleMessage = 'Choose both people.';
export const samePersonTwiceMessage = 'A person cannot be on one line twice.';
export const noLocatorMessage = 'Give a FamilySearch record ID, or all of film, image number and entry number.';

export function problems(form: EntryForm): Problems {
  const found: Problems = {};
  if (form.source.mode === 'none' || (form.source.mode === 'new' && textOrNull(form.source.title) === null)) {
    found['source'] = noSourceMessage;
  }
  const l = form.locator;
  const hasRecordId = textOrNull(l.recordId) !== null;
  const hasPlace = [l.film, l.imageNumber, l.entryNumber].every((text) => textOrNull(text) !== null);
  if (!hasRecordId && !hasPlace) {
    found['locator'] = noLocatorMessage;
  }
  for (const row of form.names) {
    if (row.nameAsWritten.trim() === '' && (row.description.trim() !== '' || row.link !== 'none')) {
      found[nameKey(row)] = nameNeededMessage;
    } else if (row.link === 'none' && row.match !== null && row.match.count === 1) {
      found[nameKey(row)] = nameUnansweredMessage;
    }
  }
  for (const line of form.facts) {
    const people = peopleOf(line, form.names);
    if (factPeople(line.type) === 'pair') {
      if (people.length !== 2 || people[0] === people[1]) {
        found[factKey(line)] = marriagePeopleMessage;
      }
    } else if (people.length === 0) {
      found[factKey(line)] = noWhoMessage;
    }
    if (line.existingFactId === null && factBoxes(line.type).includes('date') && textOrNull(line.date) !== null && readableDate(line.date.trim()) === null) {
      found[factDateKey(line)] = dateFormsMessage;
    }
  }
  for (const line of form.families) {
    const child = familyChild(line, form.names);
    const parents = familyParents(line, form.names);
    if (child === -1 || parents.length === 0) {
      found[familyKey(line)] = noFamilyMessage;
    } else if ((parents.length === 2 && parents[0] === parents[1]) || parents.includes(child)) {
      found[familyKey(line)] = samePersonTwiceMessage;
    }
  }
  for (const line of form.couples) {
    const [first, second] = couplePeople(line, form.names);
    if (first === -1 || second === -1) {
      found[coupleKey(line)] = noCoupleMessage;
    } else if (first === second) {
      found[coupleKey(line)] = samePersonTwiceMessage;
    }
  }
  return found;
}

/** The key under which `problems` reports a family line. */
export function familyKey(line: FamilyLine): string {
  return `family:${line.key}`;
}

/** The key under which `problems` reports a couple line. */
export function coupleKey(line: CoupleLine): string {
  return `couple:${line.key}`;
}

/** The key under which `problems` reports who a fact line is about. */
export function factKey(line: FactLine): string {
  return `fact:${line.key}`;
}

/** The key under which `problems` reports a fact line's date. */
export function factDateKey(line: FactLine): string {
  return `fact:${line.key}:date`;
}

/** The key under which `problems` reports a name row. */
export function nameKey(row: NameRow): string {
  return `name:${row.key}`;
}

/** The item with the quote typed for it, when one was. */
function withQuote<T extends { quote?: string }>(item: T, text: string): T {
  const quote = textOrNull(text);
  if (quote !== null) {
    item.quote = quote;
  }
  return item;
}

function saveNames(rows: NameRow[], refs: Map<number, string>): EntrySaveName[] {
  return rows
    .filter((row) => refs.has(row.key))
    .map((row) => {
      const name: EntrySaveName = { ref: refs.get(row.key) ?? '', nameAsWritten: row.nameAsWritten.trim() };
      const description = textOrNull(row.description);
      if (description !== null) {
        name.description = description;
      }
      if (row.link === 'person' && row.personId) {
        name.personId = row.personId;
      } else if (row.link === 'new') {
        name.person = { nameAsWritten: name.nameAsWritten ?? '', sex: row.sex };
      }
      return name;
    });
}

function saveFacts(form: EntryForm, refs: Map<number, string>): EntrySaveFact[] {
  const facts: EntrySaveFact[] = [];
  for (const line of form.facts) {
    const role = roleFor(line.type);
    const groups = factPeople(line.type) === 'pair' ? [peopleOf(line, form.names)] : peopleOf(line, form.names).map((key) => [key]);
    for (const group of groups) {
      if (line.existingFactId !== null && group.length === 1) {
        facts.push(withQuote<EntrySaveFact>({ factId: line.existingFactId }, line.quote));
        continue;
      }
      const fact: EntrySaveFact = {
        type: line.type,
        participants: group.map((key) => ({ name: refs.get(key) ?? '', role })),
      };
      const boxes = factBoxes(line.type);
      const set = <K extends 'value' | 'dateAsWritten' | 'date' | 'placeAsWritten'>(key: K): void => {
        const text = boxes.includes(key) ? textOrNull(line[key]) : null;
        if (text !== null) {
          fact[key] = text;
        }
      };
      set('value');
      set('dateAsWritten');
      set('date');
      set('placeAsWritten');
      if (boxes.includes('place') && line.placeId) {
        fact.placeId = line.placeId;
      }
      facts.push(withQuote(fact, line.quote));
    }
  }
  return facts;
}

function saveRelationships(form: EntryForm, refs: Map<number, string>): EntrySaveRelationship[] {
  const relationships: EntrySaveRelationship[] = [];
  for (const line of form.families) {
    const child = familyChild(line, form.names);
    for (const parent of familyParents(line, form.names)) {
      const relationship: EntrySaveRelationship = {
        kind: 'parent_child',
        from: refs.get(parent) ?? '',
        to: refs.get(child) ?? '',
        relationshipType: line.type,
      };
      relationships.push(withQuote(relationship, line.quote));
    }
  }
  for (const line of form.couples) {
    const [first, second] = couplePeople(line, form.names);
    const relationship: EntrySaveRelationship = { kind: 'couple', from: refs.get(first) ?? '', to: refs.get(second) ?? '' };
    relationships.push(withQuote(relationship, line.quote));
  }
  return relationships;
}

function newSource(source: SourceChoice): NewSource {
  const repositoryName = textOrNull(source.repositoryName);
  const notes = textOrNull(source.notes);
  return { title: source.title.trim(), ...(repositoryName ? { repositoryName } : {}), ...(notes ? { notes } : {}) };
}

function citationFields(locator: LocatorForm): NewCitationFields {
  const fields: NewCitationFields = {};
  const set = <K extends Exclude<keyof NewCitationFields, 'externalId'>>(key: K, text: string): void => {
    const value = textOrNull(text);
    if (value !== null) {
      fields[key] = value;
    }
  };
  set('book', locator.book);
  set('folio', locator.folio);
  set('folioSide', locator.folioSide);
  set('entryNumber', locator.entryNumber);
  set('film', locator.film);
  set('imageNumber', locator.imageNumber);
  set('url', locator.url);
  set('accessDate', locator.accessDate);
  set('notes', locator.notes);
  const recordId = textOrNull(locator.recordId);
  if (recordId !== null) {
    fields.externalId = { system: externalIdSystem, value: recordId };
  }
  return fields;
}

/** The request that saves a new entry. Call it only when `problems` finds none. */
export function toSaveRequest(form: EntryForm): EntrySaveRequest {
  const source = form.source;
  const refs = nameRefs(form.names);
  return {
    ...(source.mode === 'existing' && source.id ? { sourceId: source.id } : { source: newSource(source) }),
    citation: citationFields(form.locator),
    names: saveNames(form.names, refs),
    facts: saveFacts(form, refs),
    relationships: saveRelationships(form, refs),
  };
}
