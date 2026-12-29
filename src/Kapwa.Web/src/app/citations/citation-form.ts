import { dateFormsMessage, readableDate } from '../core/dates';
export { dateFormsMessage };
import {
  CitationRepositoryRow,
  CitationView,
  CitedView,
  FactView,
  CitationSaveFact,
  CitationSaveName,
  CitationSaveRelationship,
  CitationSaveRemovals,
  CitationSaveRequest,
  NewCitationFields,
  NewSource,
  PersonView,
  FactDetails,
} from '../core/models';
import { label, unnamedPersonName } from '../core/labels';
import { turnedPrivacy } from '../core/privacy';
import { factBoxes, FactDetailBox, factDetailBoxes, factPeople, roleFor } from '../core/vocabulary';
import { Observable, map, of } from 'rxjs';
import { CreatePlaces, PlaceChoice, existingPlace, resolvePlaces } from '../edit/place-choice';
import { textOrNull } from '../edit/save-state';

/** Which source the citation is under: none yet, one found in the tree, or a new one described on the form. */
export interface SourceChoice {
  mode: 'none' | 'existing' | 'new';
  /** The ID of the chosen source, when `mode` is `existing`. */
  id: string | null;
  /** What the source box holds: the title of the chosen or new source, or the text searched for. */
  title: string;
  notes: string;
}

/** A row of the Repositories list as typed: a repository the source is held at, with this citation's place in that copy and its link. */
export interface RepositoryRow {
  /** Tells the row apart from the others while rows come and go. */
  key: number;
  /** The ID of the stored copy the row stands for, or null for a row written in this form. */
  id: string | null;
  /** The ID of the repository, when it was picked from the stored ones. */
  repositoryId: string | null;
  /** The repository's name: the text typed, or the name of the stored or chosen repository. */
  repositoryName: string;
  /** Whether the name was picked from the stored repositories or offered as a new one, not only typed. */
  chosen: boolean;
  /** Where in this copy the citation is. */
  locator: string;
  url: string;
  /** How many images the stored copy holds. */
  imageCount: number;
}

/** A row with every field blank. */
export function emptyRepositoryRow(key: number): RepositoryRow {
  return { key, id: null, repositoryId: null, repositoryName: '', chosen: false, locator: '', url: '', imageCount: 0 };
}

/** Whether a row names a repository: a stored copy, or a repository chosen or typed as new. Only such a row is saved as a copy. */
export function namesRepository(row: RepositoryRow): boolean {
  return row.id !== null || (row.chosen && row.repositoryName.trim() !== '');
}

/** The boxes of the citation's own details as typed: where in the source, record date, repositories and notes. */
export interface LocatorForm {
  /** Where in the source the citation is, in one line of free text. */
  locator: string;
  /** The date of the record, as the date grammar reads it. */
  date: string;
  notes: string;
  /** Whether the citation itself is private, whatever its source is. */
  isPrivate: boolean;
  /** The repositories whose copy of the record was read. */
  repositories: RepositoryRow[];
}

/** The people in the tree whose name is the same text as the one typed in a row. */
export interface NameMatch {
  /** How many people have it. */
  count: number;
  /** The one person, when `count` is 1. */
  personId: string | null;
  personName: string;
}

/** A match with every field blank. */
export function emptyMatch(): NameMatch {
  return { count: 0, personId: null, personName: '' };
}

/** A name written in the citation, as typed. */
export interface NameRow {
  /** Tells the row apart from the others while rows come and go. */
  key: number;
  /** The ID of the stored name the row stands for, or null for a row written in this form. */
  id: string | null;
  nameAsWritten: string;
  notes: string;
  /** Who the name was in the citation, a term of `citationNameRoles`, or empty for none. */
  role: string;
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
  /** Whether the user removed a stored row, which goes when the citation is saved. */
  removed: boolean;
}

export function emptyName(key: number): NameRow {
  return { key, id: null, nameAsWritten: '', notes: '', role: '', link: 'none', personId: null, personName: '', sex: 'unknown', match: null, declined: null, removed: false };
}

/** The key for the next row or line of a list: one above the highest in use. */
export function nextKey(items: readonly { key: number }[]): number {
  return items.reduce((top, item) => Math.max(top, item.key), -1) + 1;
}

function isEmptyName(row: NameRow): boolean {
  return row.id === null && row.nameAsWritten.trim() === '' && row.notes.trim() === '' && row.link === 'none';
}

/** The rows with an empty one after them, so there is always a row to type the next name in. */
export function withTrailingEmptyName(rows: NameRow[]): NameRow[] {
  const last = rows[rows.length - 1];
  if (last && isEmptyName(last)) {
    return rows;
  }
  return [...rows, emptyName(nextKey(rows))];
}

/** A person a stored line is about, with the name it is shown under. */
export interface CitedPerson {
  personId: string;
  name: string;
  /** The part the person plays in the fact, `parent` only when they are on it as nothing else; empty when not known. */
  role: string;
}

/** A fact the citation states, as typed. */
export interface FactLine {
  /** Tells the line apart from the others while lines come and go. */
  key: number;
  type: string;
  /** The keys of the name rows the fact is about: one or more, or for a pair type two, with -1 for a place not yet chosen. */
  people: number[];
  value: string;
  militaryForce: string;
  unit: string;
  rank: string;
  date: string;
  /** The place chosen, which may be new places that saving creates first. */
  place: PlaceChoice | null;
  /** The ID of a fact the person already has, when the line cites it instead of stating a new one. */
  existingFactId: string | null;
  /** The ID of the citation link the line stands for, or null for a line written in this form. */
  citationLinkId: string | null;
  /** What a stored line cites when that has since been deleted: a line that can only be removed. */
  deleted: 'fact' | 'relationship' | null;
  /** The people a stored line is about; a stored line's people are fixed. */
  citedPersons: CitedPerson[];
  /** The ID of the fact the stored line cites, or null for a line written in this form. */
  targetId: string | null;
  /** How many citations cite the fact the stored line cites, this one included. */
  citedByCount: number;
  /** Whether the user unlinked a stored line, which the save does; the fact or relationship it cites stays in the tree. */
  unlinked: boolean;
}

/** A new line for a fact of this type, about no one yet. */
export function emptyFact(key: number, type: string): FactLine {
  return {
    key,
    type,
    people: factPeople(type) === 'pair' ? [-1, -1] : [],
    value: '',
    militaryForce: '',
    unit: '',
    rank: '',
    date: '',
    place: null,
    existingFactId: null,
    citationLinkId: null,
    deleted: null,
    citedPersons: [],
    targetId: null,
    citedByCount: 0,
    unlinked: false,
  };
}

/** Whether the line is one the citation stores, as opposed to one written in this form. */
export function isStored(line: FactLine): boolean {
  return line.citationLinkId !== null;
}

/** The name of the person a row is linked to, for showing: a person with no name has their ID for one on the row. */
export function linkedName(row: NameRow): string {
  return row.personName === '' || row.personName === row.personId ? unnamedPersonName : row.personName;
}

/** What a select, checkbox or button calls a row: the written name, else the linked person's, or empty with neither. */
export function rowName(row: NameRow): string {
  if (row.nameAsWritten.trim() !== '') {
    return row.nameAsWritten;
  }
  return row.link === 'person' ? linkedName(row) : '';
}

/**
 * The name rows a fact can be about: those linked to a person or marked as a new one, and written. A stored row linked to
 * a person counts with no written name too.
 */
export function namedPeople(rows: NameRow[]): NameRow[] {
  return rows.filter((row) => row.link !== 'none' && (row.nameAsWritten.trim() !== '' || (row.id !== null && row.link === 'person')));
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
  for (const row of rows.filter((r) => !r.removed && (r.nameAsWritten.trim() !== '' || r.id !== null))) {
    refs.set(row.key, `n${refs.size}`);
  }
  return refs;
}

/** The name rows a fact line is about that can still be about: a row since cleared or unlinked is dropped. */
export function peopleOf(line: FactLine, rows: NameRow[]): number[] {
  const open = openKeys(rows);
  return line.people.filter((key) => open.has(key));
}

/** A line naming a child and the parents the citation states. */
export interface FamilyLine {
  /** Tells the line apart from the others while lines come and go. */
  key: number;
  /** The key of the child's name row, or -1 when none is chosen. */
  child: number;
  /** The keys of the parents' name rows, or -1 for a parent not chosen. The second may stay empty. */
  parents: [number, number];
  /** The kind of parent-child relationship, as the tree stores it. */
  type: string;
  /**
   * The ID of the relationship in the tree the line cites instead of stating a new one. Such a line names one parent, and
   * its people and type are the relationship's own.
   */
  existingRelationshipId: string | null;
  /** That relationship's status, which is shown and never sent. */
  status: string | null;
}

export function emptyFamily(key: number): FamilyLine {
  return { key, child: -1, parents: [-1, -1], type: 'birth', existingRelationshipId: null, status: null };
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

/** A parent-child relationship the tree holds between two people: what a line citing it takes from it. */
export interface HeldTie {
  id: string;
  relationshipType: string;
  status: string | null;
}

/** A parent and child as one key: each their person in the tree, or their name row for one not in it yet. */
function pairKey(names: NameRow[], parent: number, child: number): string {
  const who = (key: number) => linkedPersonId(names, key) ?? `row:${key}`;
  return `${who(parent)}>${who(child)}`;
}

/** The pairs of the stored relationships the form still cites. */
function storedPairs(form: CitationForm): string[] {
  return form.storedRelationships.filter((r) => !r.unlinked).map((r) => `${r.from.personId}>${r.to.personId}`);
}

/**
 * The form with each parent of this new family line whose tie to the child the tree already holds moved to a line of its
 * own, which cites that relationship. The other parents stay on the line, which goes when none is left. A parent whose
 * tie the form holds already, or whose pair with the child it already links or cites, stays too, so what a save finds
 * wrong with it is said on the line that can be changed. The same form when nothing moves: the line is gone, names no
 * child, repeats a person, or the tree holds none of its ties.
 */
export function withTiesLinked(form: CitationForm, key: number, tieOf: (child: number, parent: number) => HeldTie | null): CitationForm {
  const line = form.families.find((l) => l.key === key && l.existingRelationshipId === null);
  if (!line) {
    return form;
  }
  const child = familyChild(line, form.names);
  const parents = familyParents(line, form.names);
  if (child === -1 || new Set([child, ...parents]).size !== parents.length + 1) {
    return form;
  }
  const held = new Set<string | null>([
    ...form.storedRelationships.map((relationship) => relationship.relationshipId),
    ...form.families.map((l) => l.existingRelationshipId),
  ]);
  const paired = new Set([
    ...storedPairs(form),
    ...form.families
      .filter((l) => l.existingRelationshipId !== null)
      .flatMap((l) => familyParents(l, form.names).map((parent) => pairKey(form.names, parent, familyChild(l, form.names)))),
  ]);
  const linked: FamilyLine[] = [];
  const left: [number, number] = [line.parents[0], line.parents[1]];
  line.parents.forEach((parent, slot) => {
    const tie = parents.includes(parent) ? tieOf(child, parent) : null;
    if (tie && !held.has(tie.id) && !paired.has(pairKey(form.names, parent, child))) {
      held.add(tie.id);
      const at = nextKey(form.families) + linked.length;
      linked.push({ key: at, child, parents: [parent, -1], type: tie.relationshipType, existingRelationshipId: tie.id, status: tie.status });
      left[slot] = -1;
    }
  });
  if (linked.length === 0) {
    return form;
  }
  const rest = parents.length > linked.length ? [{ ...line, parents: left }] : [];
  return { ...form, families: form.families.flatMap((l) => (l.key === key ? [...linked, ...rest] : [l])) };
}

/**
 * The form with its name rows replaced. A line that cites a fact or relationship already in the tree is dropped when a
 * name row it was linked through no longer stands for the same person, since what it cites is the earlier person's.
 */
export function withNames(form: CitationForm, names: NameRow[]): CitationForm {
  const samePerson = (key: number) => {
    const now = linkedPersonId(names, key);
    return now !== null && now === linkedPersonId(form.names, key);
  };
  const facts = form.facts.filter((line) => line.existingFactId === null || (line.people.length === 1 && samePerson(line.people[0])));
  const families = form.families.filter(
    (line) => line.existingRelationshipId === null || [line.child, ...line.parents].filter((key) => key !== -1).every(samePerson),
  );
  return { ...form, names, facts, families };
}

/** A person a stored relationship joins, as the read names them. */
export interface StoredPerson {
  personId: string;
  name: string;
}

/** An association the stored citation supports, one per citation link. */
export interface StoredAssociation {
  citationLinkId: string;
  associationId: string;
  /** How many citations cite the association, this one included. */
  citedByCount: number;
}

/** A relationship the stored citation states, one per citation link. */
export interface StoredRelationship {
  citationLinkId: string;
  relationshipId: string;
  /** The parent. */
  from: StoredPerson;
  /** The child. */
  to: StoredPerson;
  relationshipType: string;
  status: string | null;
  /** The relationship's stored notes, which the edit dialog starts from. */
  notes: string;
  /** How many citations cite the relationship, this one included. */
  citedByCount: number;
  unlinked: boolean;
}

/** A stored relationship with every field blank. */
export function emptyStoredRelationship(): StoredRelationship {
  return {
    citationLinkId: '',
    relationshipId: '',
    from: { personId: '', name: '' },
    to: { personId: '', name: '' },
    relationshipType: '',
    status: null,
    notes: '',
    citedByCount: 0,
    unlinked: false,
  };
}

/** A translation of the transcription as typed. */
export interface TranslationRow {
  key: number;
  language: string;
  languageName: string;
  text: string;
  /** Whether the transcription changed after the stored translation was last saved. */
  changed: boolean;
  /** Whether the user said the translation still matches the transcription. */
  stillMatches: boolean;
}

/** The record's own words and their translations. */
export interface TextForm {
  transcription: string;
  translations: TranslationRow[];
}

/**
 * The tab to open on: the translation in the first of the browser's languages that the citation has one in, matched on
 * the letters before the first hyphen, or the transcription.
 */
export function openingTab(languages: string[], browserLanguages: readonly string[]): string {
  for (const browser of browserLanguages) {
    const base = browser.split('-')[0].toLowerCase();
    if (languages.includes(base)) {
      return base;
    }
  }
  return 'transcription';
}

/** Whether a text is empty after trimming. */
export function isBlank(text: string): boolean {
  return textOrNull(text) === null;
}

export function emptyTranslation(key: number, language = '', languageName = ''): TranslationRow {
  return { key, language, languageName, text: '', changed: false, stillMatches: false };
}

const textProblemPrefix = 'text:';

/** The key of `problems` for the text of a tab: `transcription`, or a translation's language. */
export function textProblemKey(tab: string): string {
  return textProblemPrefix + tab;
}

/** The tab a key of `problems` is about, or null when the key is not about a text. */
export function tabOfTextProblem(problemKey: string): string | null {
  return problemKey.startsWith(textProblemPrefix) ? problemKey.slice(textProblemPrefix.length) : null;
}

/** Everything the citation screen holds, as one plain object that is replaced on each change. */
export interface CitationForm {
  source: SourceChoice;
  locator: LocatorForm;
  text: TextForm;
  names: NameRow[];
  facts: FactLine[];
  families: FamilyLine[];
  /** The relationships the stored citation states. */
  storedRelationships: StoredRelationship[];
  /** The associations the stored citation supports, which the page does not edit but which deleting the citation can remove. */
  storedAssociations: StoredAssociation[];
}

export function emptyForm(): CitationForm {
  return {
    source: { mode: 'none', id: null, title: '', notes: '' },
    locator: { locator: '', date: '', notes: '', isPrivate: false, repositories: [] },
    text: { transcription: '', translations: [] },
    names: [emptyName(0)],
    facts: [],
    families: [],
    storedRelationships: [],
    storedAssociations: [],
  };
}

/**
 * The place in the source of the next citation: the last run of digits raised by one, keeping its width
 * (`no. 099` becomes `no. 100`), or the text as it is when it has no digits.
 */
export function nextLocator(text: string): string {
  const match = /(\d+)(\D*)$/.exec(text);
  if (!match) {
    return text;
  }
  const digits = match[1];
  const raised = (BigInt(digits) + 1n).toString().padStart(digits.length, '0');
  return text.slice(0, match.index) + raised + match[2];
}

/**
 * The form for the citation after one just saved: the same source (chosen by the ID the save returned, so a source the
 * save made is now an existing one), the place in the source raised by one, each repository with its place in that
 * copy but not its link, and nothing else.
 */
export function nextCitationForm(saved: CitationForm, sourceId: string): CitationForm {
  const blank = emptyForm();
  const repositories = saved.locator.repositories
    .filter(namesRepository)
    .map((row, key) => ({ ...emptyRepositoryRow(key), repositoryId: row.repositoryId, repositoryName: row.repositoryName, chosen: true, locator: row.locator }));
  return {
    ...blank,
    source: { ...blank.source, mode: 'existing', id: sourceId, title: saved.source.title },
    locator: { ...blank.locator, locator: nextLocator(saved.locator.locator), repositories },
  };
}

/** The messages that block a save, each under the key of the part of the form it belongs to. */
export type Problems = Record<string, string>;

export const noSourceMessage = 'Choose a source or add a new one.';
export const noRepositoryMessage = 'Choose a repository or add a new one.';
export const nameNeededMessage = 'Type the name, or clear this row.';
export const nameUnansweredMessage = 'Answer whether this is the same person.';
export const noWhoMessage = 'Choose who this fact is about.';
/** What a pair fact asks for, naming its type: "A divorce needs two different people." */
export function pairPeopleMessage(type: string): string {
  const name = label(type).toLowerCase();
  return `${/^[aeiou]/.test(name) ? 'An' : 'A'} ${name} needs two different people.`;
}
export const noFamilyMessage = 'Choose the child and at least one parent.';
export const samePersonTwiceMessage = 'A person cannot be on one line twice.';
export const alreadyCitedFactMessage = 'This citation already cites that fact on another line.';
export const alreadyStatedMessage = 'This citation already states that a parent here is this child\'s parent.';
export const translationNeedsTranscriptionMessage = 'A translation needs a transcription.';
export const blankTranslationMessage = 'Write the translation or remove it.';
export const nameInUseMessage = 'A fact or relationship not saved yet still uses this name.';

export function problems(form: CitationForm): Problems {
  const found: Problems = {};
  if (form.source.mode === 'none' || (form.source.mode === 'new' && textOrNull(form.source.title) === null)) {
    found['source'] = noSourceMessage;
  }
  if (form.locator.repositories.some((row) => row.id === null && textOrNull(row.repositoryName) !== null && !row.chosen)) {
    found['repositories'] = noRepositoryMessage;
  }
  const l = form.locator;
  if (textOrNull(l.date) !== null && readableDate(l.date.trim()) === null) {
    found['recordDate'] = dateFormsMessage;
  }
  if (form.text.translations.length > 0 && isBlank(form.text.transcription)) {
    found[textProblemKey('transcription')] = translationNeedsTranscriptionMessage;
  }
  for (const row of form.text.translations) {
    if (isBlank(row.text)) {
      found[textProblemKey(row.language)] = blankTranslationMessage;
    }
  }
  for (const row of form.names) {
    if (row.removed) {
      continue;
    }
    if (row.id === null && row.nameAsWritten.trim() === '' && (row.notes.trim() !== '' || row.link !== 'none')) {
      found[nameKey(row)] = nameNeededMessage;
    } else if (row.link === 'none' && row.match !== null && row.match.count === 1) {
      found[nameKey(row)] = nameUnansweredMessage;
    }
  }
  // A citation cites a fact once: a line written here may not point at a fact another line still cites.
  const citedBy = new Map<string, number>();
  for (const line of form.facts) {
    const factId = line.unlinked ? null : citedFactId(line);
    if (factId !== null) {
      citedBy.set(factId, (citedBy.get(factId) ?? 0) + 1);
    }
  }
  for (const line of form.facts) {
    if (line.deleted !== null || line.unlinked) {
      continue;
    }
    if (!isStored(line) && line.existingFactId !== null && (citedBy.get(line.existingFactId) ?? 0) > 1) {
      found[factKey(line)] = alreadyCitedFactMessage;
    }
    // A line citing a fact in the tree names no one: the save sends the fact alone.
    if (!isStored(line) && line.existingFactId === null) {
      const people = peopleOf(line, form.names);
      if (factPeople(line.type) === 'pair') {
        if (people.length !== 2 || people[0] === people[1]) {
          found[factKey(line)] = pairPeopleMessage(line.type);
        }
      } else if (people.length === 0) {
        found[factKey(line)] = noWhoMessage;
      }
    }
    if (!isStored(line) && line.existingFactId === null && factBoxes(line.type).includes('date') && textOrNull(line.date) !== null && readableDate(line.date.trim()) === null) {
      found[factDateKey(line)] = dateFormsMessage;
    }
  }
  // A citation cites a relationship once, and a new line may not state a parent and child that a relationship it cites,
  // or another line, already states. Two relationships in the tree between the same two people may both be cited.
  const cited = new Set(form.storedRelationships.filter((r) => !r.unlinked).map((r) => r.relationshipId));
  const stated = new Set(storedPairs(form));
  // The lines citing a relationship in the tree go first, so the one told of a repeat is the line that can be changed.
  const linkedFirst = [...form.families].sort((a, b) => Number(a.existingRelationshipId === null) - Number(b.existingRelationshipId === null));
  for (const line of linkedFirst) {
    const child = familyChild(line, form.names);
    const parents = familyParents(line, form.names);
    if (child === -1 || parents.length === 0) {
      found[familyKey(line)] = noFamilyMessage;
    } else if ((parents.length === 2 && parents[0] === parents[1]) || parents.includes(child)) {
      found[familyKey(line)] = samePersonTwiceMessage;
    } else {
      const pairs = parents.map((parent) => pairKey(form.names, parent, child));
      const id = line.existingRelationshipId;
      if (id !== null ? cited.has(id) : pairs.some((pair) => stated.has(pair))) {
        found[familyKey(line)] = alreadyStatedMessage;
      }
      if (id !== null) {
        cited.add(id);
      }
      pairs.forEach((pair) => stated.add(pair));
    }
  }
  for (const row of form.names) {
    if (row.removed && newLinesName(form).has(row.key)) {
      found[nameKey(row)] = nameInUseMessage;
    }
  }
  return found;
}

/** The keys of the name rows the lines written in this form are about. */
function newLinesName(form: CitationForm): Set<number> {
  const keys = new Set<number>();
  for (const line of form.facts.filter((l) => !isStored(l))) {
    peopleOf(line, form.names).forEach((key) => keys.add(key));
  }
  for (const line of form.families) {
    keys.add(familyChild(line, form.names));
    familyParents(line, form.names).forEach((key) => keys.add(key));
  }
  return keys;
}

/** The fact of the tree the line cites, stored or linked here, or null for one the save creates. */
export function citedFactId(line: FactLine): string | null {
  return isStored(line) ? line.targetId : line.existingFactId;
}

/** The key under which `problems` reports a family line. */
export function familyKey(line: { key: number }): string {
  return `family:${line.key}`;
}

/** The key under which `problems` reports who a fact line is about. */
export function factKey(line: { key: number }): string {
  return `fact:${line.key}`;
}

/** The key under which `problems` reports a fact line's date. */
export function factDateKey(line: { key: number }): string {
  return `fact:${line.key}:date`;
}

/** The key under which `problems` reports a name row. */
export function nameKey(row: NameRow): string {
  return `name:${row.key}`;
}

function saveNames(rows: NameRow[], refs: Map<number, string>): CitationSaveName[] {
  return rows
    .filter((row) => refs.has(row.key))
    .map((row) => {
      const text = row.nameAsWritten.trim();
      const name: CitationSaveName = { ref: refs.get(row.key) ?? '', nameAsWritten: text === '' ? null : text };
      if (row.id !== null) {
        name.id = row.id;
      }
      const notes = textOrNull(row.notes);
      if (notes !== null) {
        name.notes = notes;
      }
      if (row.role !== '') {
        name.role = row.role;
      }
      if (row.link === 'person' && row.personId) {
        name.personId = row.personId;
      } else if (row.link === 'new') {
        name.person = { nameAsWritten: text, sex: row.sex };
      }
      return name;
    });
}

/**
 * The form with the new places its fact lines chose created first, each such line then holding the place created; the
 * same form when no line chose a new place. Lines that will not be saved, and those whose type has no place, create none.
 */
export function withPlacesCreated(form: CitationForm, create: CreatePlaces): Observable<CitationForm> {
  const saved = (line: FactLine) => !isStored(line) && !line.unlinked && factBoxes(line.type).includes('place');
  const chosen = form.facts.map((line) => (saved(line) ? line.place : null));
  if (!chosen.some((place) => place?.kind === 'new')) {
    return of(form);
  }
  return resolvePlaces(chosen, create).pipe(
    map((places) => ({
      ...form,
      facts: form.facts.map((line, i) => (chosen[i]?.kind === 'new' ? { ...line, place: places[i] } : line)),
    })),
  );
}

/** The facts the lines written here state or cite; a stored line's fact is edited in its own dialog, so a save says nothing of it. */
function saveFacts(form: CitationForm, refs: Map<number, string>): CitationSaveFact[] {
  const facts: CitationSaveFact[] = [];
  for (const line of form.facts) {
    if (isStored(line) || line.unlinked) {
      continue;
    }
    if (line.existingFactId !== null) {
      facts.push({ factId: line.existingFactId });
      continue;
    }
    const role = roleFor(line.type);
    const groups = factPeople(line.type) === 'pair' ? [peopleOf(line, form.names)] : peopleOf(line, form.names).map((key) => [key]);
    for (const group of groups) {
      const fact: CitationSaveFact = {
        type: line.type,
        participants: group.map((key) => ({ name: refs.get(key) ?? '', role })),
      };
      const boxes = factBoxes(line.type);
      const set = <K extends 'value' | 'date' | FactDetailBox>(key: K): void => {
        const text = boxes.includes(key) ? textOrNull(line[key]) : null;
        if (text !== null) {
          fact[key] = text;
        }
      };
      set('value');
      for (const { box } of factDetailBoxes) {
        set(box);
      }
      set('date');
      if (boxes.includes('place') && line.place?.kind === 'place') {
        fact.placeId = line.place.id;
      }
      facts.push(fact);
    }
  }
  return facts;
}

function saveRelationships(form: CitationForm, refs: Map<number, string>): CitationSaveRelationship[] {
  const relationships: CitationSaveRelationship[] = [];
  for (const line of form.families) {
    const child = familyChild(line, form.names);
    const parents = familyParents(line, form.names);
    if (line.existingRelationshipId !== null) {
      if (child !== -1 && parents.length > 0) {
        relationships.push({ relationshipId: line.existingRelationshipId });
      }
      continue;
    }
    for (const parent of parents) {
      const relationship: CitationSaveRelationship = {
        from: refs.get(parent) ?? '',
        to: refs.get(child) ?? '',
        relationshipType: line.type,
      };
      relationships.push(relationship);
    }
  }
  return relationships;
}

/** Whether the Source box holds a source other than the one the stored citation is under: a new one, another one, or text not picked yet. */
export function sourceChanged(source: SourceChoice, loaded: CitationForm): boolean {
  return source.mode === 'new' || source.id !== loaded.source.id;
}

function newSource(source: SourceChoice): NewSource {
  const notes = textOrNull(source.notes);
  return { title: source.title.trim(), ...(notes ? { notes } : {}) };
}

/** The rows as a save lists them: each stored copy by its ID and repository, each new one by the repository chosen; blank rows are left out. */
function savedRepositories(rows: RepositoryRow[]): CitationRepositoryRow[] {
  return rows
    .filter(namesRepository)
    .map((row) => {
      const saved: CitationRepositoryRow = {};
      if (row.id !== null) {
        saved.id = row.id;
      }
      if (row.repositoryId !== null) {
        saved.repositoryId = row.repositoryId;
      } else {
        saved.repositoryName = row.repositoryName.trim();
      }
      const locator = textOrNull(row.locator);
      const url = textOrNull(row.url);
      if (locator !== null) {
        saved.locator = locator;
      }
      if (url !== null) {
        saved.url = url;
      }
      return saved;
    });
}

/** The fields of the citation a save writes; whether it is private is sent only when the switch was turned, and the list of copies for a new citation with any, and for a stored one only when it changed. */
function citationFields(locator: LocatorForm, loaded: LocatorForm | null, text: TextForm, loadedText: TextForm | null): NewCitationFields {
  const fields: NewCitationFields = turnedPrivacy(locator.isPrivate, loaded?.isPrivate ?? false);
  const set = <K extends 'locator' | 'date' | 'notes'>(key: K): void => {
    const value = textOrNull(locator[key]);
    if (value !== null) {
      fields[key] = value;
    }
  };
  set('locator');
  set('date');
  set('notes');
  if (!isBlank(text.transcription)) {
    fields.transcription = text.transcription;
  }
  const storedTexts = new Map((loadedText?.translations ?? []).map((row) => [row.language, row.text]));
  const translations = text.translations
    .filter((row) => row.stillMatches || storedTexts.get(row.language) !== row.text)
    .map((row) => ({ language: row.language, text: row.text }));
  if (translations.length > 0) {
    fields.translations = translations;
  }
  const repositories = savedRepositories(locator.repositories);
  const before = loaded === null ? [] : savedRepositories(loaded.repositories);
  if (JSON.stringify(repositories) !== JSON.stringify(before)) {
    fields.repositories = repositories;
  }
  return fields;
}

/** What one line of the form cites, with its citation link, empty for a line linked here, and what the user did to it. */
export interface Cite {
  linkId: string;
  kind: 'fact' | 'relationship';
  targetId: string;
  count: number;
  unlinked: boolean;
}

/** Everything of the tree the form cites: its stored lines, and the facts and relationships linked here. */
export function citesOf(form: CitationForm): Cite[] {
  const cites: Cite[] = [];
  for (const line of form.facts) {
    if (line.citationLinkId !== null && line.targetId !== null) {
      cites.push({ linkId: line.citationLinkId, kind: line.deleted === 'relationship' ? 'relationship' : 'fact', targetId: line.targetId, count: line.citedByCount, unlinked: line.unlinked });
    } else if (line.existingFactId !== null) {
      cites.push({ linkId: '', kind: 'fact', targetId: line.existingFactId, count: 0, unlinked: false });
    }
  }
  for (const r of form.storedRelationships) {
    cites.push({ linkId: r.citationLinkId, kind: 'relationship', targetId: r.relationshipId, count: r.citedByCount, unlinked: r.unlinked });
  }
  for (const line of form.families) {
    if (line.existingRelationshipId !== null) {
      cites.push({ linkId: '', kind: 'relationship', targetId: line.existingRelationshipId, count: 0, unlinked: false });
    }
  }
  return cites;
}

/** The form with the stored line of this citation link unlinked, which the save does, or put back. */
export function withUnlinked(form: CitationForm, citationLinkId: string, unlinked: boolean): CitationForm {
  const change = <T extends { citationLinkId: string | null }>(line: T): T => (line.citationLinkId === citationLinkId ? { ...line, unlinked } : line);
  return { ...form, facts: form.facts.map(change), storedRelationships: form.storedRelationships.map(change) };
}

/** What the request removes, or null for nothing: the names removed, the citations of the lines removed, and the stored copies removed. */
function removalsOf(form: CitationForm, loaded: CitationForm | null): CitationSaveRemovals | null {
  const citationLinkIds = citesOf(form)
    .filter((cite) => cite.unlinked)
    .map((cite) => cite.linkId);
  const nameIds = form.names.filter((row) => row.removed && row.id !== null).map((row) => row.id ?? '');
  const keptHoldingIds = new Set(form.locator.repositories.map((row) => row.id).filter((id): id is string => id !== null));
  const citationHoldingIds = (loaded?.locator.repositories ?? [])
    .map((row) => row.id)
    .filter((id): id is string => id !== null && !keptHoldingIds.has(id));
  const keptLanguages = new Set(form.text.translations.map((row) => row.language));
  const translationLanguages = (loaded?.text.translations ?? []).map((row) => row.language).filter((language) => !keptLanguages.has(language));
  const found: CitationSaveRemovals = {
    ...(nameIds.length > 0 ? { nameIds } : {}),
    ...(citationLinkIds.length > 0 ? { citationLinkIds } : {}),
    ...(citationHoldingIds.length > 0 ? { citationHoldingIds } : {}),
    ...(translationLanguages.length > 0 ? { translationLanguages } : {}),
  };
  return Object.keys(found).length > 0 ? found : null;
}

/**
 * The request that saves the citation: a new one when `loaded` is null, else the changes to the stored citation that `loaded`
 * is the form of. Call it only when `problems` finds none.
 */
export function toSaveRequest(form: CitationForm, loaded: CitationForm | null = null): CitationSaveRequest {
  const source = form.source;
  const refs = nameRefs(form.names);
  const request: CitationSaveRequest = {
    citation: citationFields(form.locator, loaded?.locator ?? null, form.text, loaded?.text ?? null),
    names: saveNames(form.names, refs),
    facts: saveFacts(form, refs),
    relationships: saveRelationships(form, refs),
  };
  if (loaded === null) {
    Object.assign(request, source.mode === 'existing' && source.id ? { sourceId: source.id } : { source: newSource(source) });
  } else if (sourceChanged(source, loaded)) {
    if (source.mode === 'new') {
      request.source = newSource(source);
    } else if (source.mode === 'existing' && source.id) {
      request.sourceId = source.id;
    }
  }
  const remove = removalsOf(form, loaded);
  if (remove !== null) {
    request.remove = remove;
  }
  return request;
}

/** The parts of a line that say what its fact holds. */
type LineDetails = Pick<FactLine, 'value' | FactDetailBox | 'date' | 'place'>;

/** What a line shows of a fact as a read gives it: its value or force, unit and rank, its date and its place. */
function factDetails(fact: Pick<FactView, 'date' | 'place'> & { untrusted: FactDetails & { value: string | null } }): LineDetails {
  return {
    value: fact.untrusted.value ?? '',
    militaryForce: fact.untrusted.militaryForce ?? '',
    unit: fact.untrusted.unit ?? '',
    rank: fact.untrusted.rank ?? '',
    date: fact.date?.normalized ?? '',
    place: fact.place ? existingPlace(fact.place.id, fact.place.untrusted.name) : null,
  };
}

/** One of a line's people, in the part they play on the fact, `parent` only when they are on it as nothing else. */
function citedPerson(personId: string, name: string | null, participants: readonly { personId: string; role: string }[]): CitedPerson {
  const parts = participants.filter((p) => p.personId === personId);
  const part = parts.find((p) => p.role !== 'parent') ?? parts[0];
  return { personId, name: name || unnamedPersonName, role: part?.role ?? '' };
}

/** What a line takes from a fact as a person's read gives it: its details and the people it is about. */
function linkedDetails(fact: FactView): LineDetails & Pick<FactLine, 'citedPersons'> {
  const names = new Map(fact.participants.map((p) => [p.personId, p.untrusted.nameAsWritten]));
  return { ...factDetails(fact), citedPersons: [...names].map(([personId, name]) => citedPerson(personId, name, fact.participants)) };
}

/** A line that cites a fact the tree already holds, linked through the name row with this key. */
export function linkedFact(fact: FactView, key: number, rowKey: number): FactLine {
  return { ...emptyFact(key, fact.type), ...linkedDetails(fact), people: [rowKey], existingFactId: fact.id };
}

/**
 * The form with its line linking this fact or relationship given what the person's read holds of it now, or dropped when
 * the read no longer has it, as when there is no such person any more.
 */
export function withLinkedFrom(form: CitationForm, kind: 'fact' | 'relationship', targetId: string, person: PersonView | null): CitationForm {
  if (kind === 'fact') {
    const fact = person?.facts.find((f) => f.id === targetId);
    return {
      ...form,
      facts: form.facts.flatMap((line) => (line.existingFactId !== targetId ? [line] : fact ? [{ ...line, ...linkedDetails(fact) }] : [])),
    };
  }
  const found = person?.relationships.find((r) => r.id === targetId);
  return {
    ...form,
    families: form.families.flatMap((line) =>
      line.existingRelationshipId !== targetId ? [line] : found ? [{ ...line, type: found.relationshipType, status: found.status }] : [],
    ),
  };
}

export function storedFact(cite: CitedView, key: number): FactLine {
  const base = {
    ...emptyFact(key, cite.factOrRelationshipType ?? ''),
    citationLinkId: cite.citationLinkId,
    targetId: cite.targetId,
    citedByCount: cite.citedByCount ?? 0,
  };
  if (cite.targetDeleted || !cite.fact) {
    return { ...base, deleted: 'fact' };
  }
  const fact = cite.fact;
  return {
    ...base,
    ...factDetails(fact),
    citedPersons: cite.persons.map((person) => citedPerson(person.personId, person.untrusted.nameAsWritten, fact.participants)),
  };
}

function storedRelationship(cite: CitedView): StoredRelationship {
  const person = (index: number): StoredPerson => {
    const found = cite.persons[index];
    return { personId: found?.personId ?? '', name: found?.untrusted.nameAsWritten || unnamedPersonName };
  };
  return {
    citationLinkId: cite.citationLinkId,
    relationshipId: cite.targetId,
    from: person(0),
    to: person(1),
    relationshipType: cite.relationship?.relationshipType ?? '',
    status: cite.relationship?.status ?? null,
    notes: cite.relationship?.untrusted.notes ?? '',
    citedByCount: cite.citedByCount ?? 0,
    unlinked: false,
  };
}

/**
 * The form with everything the stored citation cites taken from the citation as it was read: its stored fact lines,
 * relationships and associations, each line the user unlinked staying unlinked, then the form's own new lines. A line
 * linked here goes when the citation now cites what it links. A form kept earlier, or one open while a fact or
 * relationship was edited, so shows them as they are.
 */
export function withStoredCitesFrom(form: CitationForm, read: CitationForm): CitationForm {
  const unlinked = new Set([...form.facts, ...form.storedRelationships].filter((l) => l.unlinked).map((l) => l.citationLinkId));
  const keep = <T extends { citationLinkId: string | null }>(line: T): T & { unlinked: boolean } => ({ ...line, unlinked: unlinked.has(line.citationLinkId) });
  const stored = read.facts.filter(isStored).map(keep);
  const relationships = read.storedRelationships.map(keep);
  const cited = new Set<string | null>([
    ...stored.filter((line) => !line.unlinked).map((line) => line.targetId),
    ...relationships.filter((r) => !r.unlinked).map((r) => r.relationshipId),
  ]);
  const own = form.facts.filter((line) => !isStored(line) && (line.existingFactId === null || !cited.has(line.existingFactId)));
  return {
    ...form,
    facts: [...stored, ...own],
    families: form.families.filter((line) => line.existingRelationshipId === null || !cited.has(line.existingRelationshipId)),
    storedRelationships: relationships,
    storedAssociations: read.storedAssociations,
  };
}

/**
 * The form with the repository rows of the citation as it is stored now, each with the draft's place in that copy and
 * link where the draft kept the row, then the draft's new rows. A copy added since the draft was kept stays, and so does
 * one the draft left out, so saving a draft never removes a copy unasked. A new row at a repository the citation already
 * has is left out.
 */
export function withStoredRepositoriesFrom(form: CitationForm, read: CitationForm): CitationForm {
  const drafted = new Map(form.locator.repositories.filter((row) => row.id !== null).map((row) => [row.id, row]));
  const stored = read.locator.repositories.map((row) => {
    const kept = drafted.get(row.id);
    return kept ? { ...row, locator: kept.locator, url: kept.url } : row;
  });
  const held = new Set<string>(stored.flatMap((row) => [row.repositoryId ?? '', row.repositoryName.trim()]).filter((value) => value !== ''));
  const storedKeys = new Set(stored.map((row) => row.key));
  let key = Math.max(nextKey(stored), nextKey(form.locator.repositories));
  const added = form.locator.repositories
    .filter((row) => row.id === null && !held.has(row.repositoryId ?? '') && !held.has(row.repositoryName.trim()))
    .map((row) => (storedKeys.has(row.key) ? { ...row, key: key++ } : row));
  return { ...form, locator: { ...form.locator, repositories: [...stored, ...added] } };
}

/**
 * The form as private as the citation is stored now, unless the draft turned the switch itself, so saving a draft never
 * takes the privacy off a citation that was made private since.
 */
export function withStoredPrivacyFrom(form: CitationForm, read: CitationForm, wasPrivate: boolean): CitationForm {
  const turned = form.locator.isPrivate !== wasPrivate;
  return turned ? form : { ...form, locator: { ...form.locator, isPrivate: read.locator.isPrivate } };
}

/**
 * The form with each translation row given the `changed` value of the stored row of its language, then each stored
 * translation the form lacks, so saving a draft never removes a translation unasked. The form's own texts win where both
 * have the language.
 */
export function withStoredTextFrom(form: CitationForm, stored: CitationForm): CitationForm {
  const storedBy = new Map(stored.text.translations.map((row) => [row.language, row]));
  const kept = form.text.translations.map((row) => ({ ...row, changed: storedBy.get(row.language)?.changed ?? row.changed }));
  const have = new Set(kept.map((row) => row.language));
  let key = nextKey(kept);
  const added = stored.text.translations.filter((row) => !have.has(row.language)).map((row) => ({ ...row, key: key++ }));
  return { ...form, text: { ...form.text, translations: [...kept, ...added] } };
}

/** The form that shows a stored citation as it was read. */
export function formFromCitation(view: CitationView): CitationForm {
  const blank = emptyForm();
  const names: NameRow[] = [...view.names]
    .sort((a, b) => a.position - b.position)
    .map((name, key) => ({
      ...emptyName(key),
      id: name.id,
      nameAsWritten: name.untrusted.nameAsWritten ?? '',
      notes: name.untrusted.notes ?? '',
      role: name.role ?? '',
      ...(name.person
        ? { link: 'person' as const, personId: name.person.personId, personName: name.person.untrusted.nameAsWritten ?? name.person.personId }
        : {}),
    }));
  const facts = [...view.cites]
    .sort((a, b) => a.position - b.position)
    .filter((cite) => cite.targetType === 'fact' || cite.targetDeleted)
    // A stored line's key is below zero, so it never meets the key of a line written here, which counts up from zero.
    .map((cite, index) => (cite.targetType === 'fact' ? storedFact(cite, -1 - index) : { ...storedFact(cite, -1 - index), deleted: 'relationship' as const }));
  const storedRelationships = [...view.cites]
    .sort((a, b) => a.position - b.position)
    .filter((cite) => cite.targetType === 'relationship' && !cite.targetDeleted && cite.relationship)
    .map(storedRelationship);
  const storedAssociations = view.cites
    .filter((cite) => cite.targetType === 'association' && !cite.targetDeleted)
    .map((cite): StoredAssociation => ({ citationLinkId: cite.citationLinkId, associationId: cite.targetId, citedByCount: cite.citedByCount ?? 0 }));
  const text = view.untrusted;
  const repositories = (view.repositories ?? []).map(
    (copy, key): RepositoryRow => ({
      key,
      id: copy.id,
      repositoryId: copy.repositoryId,
      repositoryName: copy.untrusted.repositoryName,
      chosen: true,
      locator: copy.untrusted.locator ?? '',
      url: copy.untrusted.url ?? '',
      imageCount: view.media.filter((item) => item.citationHoldingId === copy.id).length,
    }),
  );
  return {
    ...blank,
    source: { mode: 'existing', id: view.source.id, title: view.source.untrusted.title, notes: view.source.untrusted.notes ?? '' },
    locator: { locator: text.locator ?? '', date: view.date?.normalized ?? '', notes: text.notes ?? '', isPrivate: view.isPrivate, repositories },
    text: {
      transcription: text.transcription ?? '',
      translations: [...(view.translations ?? [])]
        .sort((a, b) => (a.language < b.language ? -1 : a.language > b.language ? 1 : 0))
        .map((row, key): TranslationRow => ({
          key,
          language: row.language,
          languageName: row.languageName,
          text: row.untrusted.text,
          changed: row.transcriptionChanged,
          stillMatches: false,
        })),
    },
    names: withTrailingEmptyName(names),
    facts,
    storedRelationships,
    storedAssociations,
  };
}

/** What deleting a stored citation takes with it, counted from the citation as it was stored. */
export interface DeletionCounts {
  names: number;
  citationLinks: number;
  /** The facts and relationships no other citation states, each counted once however many times this citation states it. */
  onlyHere: number;
  /** The associations no other citation supports. */
  associationsOnlyHere: number;
}

export function deletionCounts(stored: CitationForm): DeletionCounts {
  // A cite of something deleted has a count of 0, so it is not among these.
  const only = new Set(citesOf(stored).filter((cite) => cite.count === 1).map((cite) => `${cite.kind}:${cite.targetId}`));
  return {
    names: stored.names.filter((row) => row.id !== null).length,
    citationLinks: stored.facts.filter(isStored).length + stored.storedRelationships.length + stored.storedAssociations.length,
    onlyHere: only.size,
    associationsOnlyHere: new Set(stored.storedAssociations.filter((a) => a.citedByCount === 1).map((a) => a.associationId)).size,
  };
}
