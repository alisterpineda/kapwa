import { formatDate } from '../core/dates';
import { factWords, joinedList, label, unnamedPersonName } from '../core/labels';
import { FactDetails } from '../core/models';
import { FactBox, FactDetailBox, factBoxes, factDetailBoxes, factKind, factPeople, roleFor } from '../core/vocabulary';
import { placeName } from '../edit/place-choice';
import {
  CitationForm,
  FactLine,
  FamilyLine,
  NameRow,
  Problems,
  StoredRelationship,
  citedFactId,
  citesOf,
  factDateKey,
  factKey,
  familyChild,
  familyKey,
  familyParents,
  isStored,
  linkedName,
  linkedPersonId,
  peopleOf,
} from './citation-form';

/** One fact or relationship the citation supports, as one line in words on one person's row. */
export interface SupportLine {
  kind: 'fact' | 'relationship';
  state: 'stored' | 'linked' | 'new' | 'deleted';
  text: string;
  /** The stored citation link, or null for a line written here. */
  citationLinkId: string | null;
  /** The fact or relationship in the tree, or null for one the save creates. */
  targetId: string | null;
  /** A person the tree lists it under, whose read gives its dialog what it needs. */
  personId: string | null;
  /** The key of the `FactLine` or `FamilyLine`, or null for a stored relationship. */
  lineKey: number | null;
  /** How many other citations support it; 0 for a line written here. */
  otherCitations: number;
  /** Whether this is the first place its citation link is drawn. */
  anchor: boolean;
  /** Whether the user unlinked the stored line, which the save does. */
  unlinked: boolean;
  /** Whether unlinking the line leaves the fact or relationship with no citation. */
  onlyHere: boolean;
}

/** What blocks a save on a line the save adds, from the messages to show, or null when nothing does. */
export function supportProblem(line: SupportLine, shown: Problems): string | null {
  if (line.lineKey === null || (line.state !== 'new' && line.state !== 'linked')) {
    return null;
  }
  const at = { key: line.lineKey };
  return (line.kind === 'fact' ? (shown[factKey(at)] ?? shown[factDateKey(at)]) : shown[familyKey(at)]) ?? null;
}

/** A line before it is known where it is drawn. */
type Line = Omit<SupportLine, 'personId' | 'text' | 'anchor'>;

/** Someone a fact is about, with the row they are on, when there is one. */
interface Party {
  /** The same for the same person: their ID in the tree, or their name row for a line not stored. */
  id: string;
  name: string;
  /** Whether they are on the fact only as a parent. */
  parent: boolean;
  row: number | null;
  personId: string | null;
}

/**
 * What each name row shows that the citation supports about its person, by the row's key, and what no row takes. A person
 * in the tree is on the first row linked to them. Stored facts come first, then stored relationships, then the fact lines
 * and the family lines written here.
 */
export function supportsOf(form: CitationForm): { rows: Map<number, SupportLine[]>; others: SupportLine[] } {
  const rows = new Map<number, SupportLine[]>(form.names.map((row) => [row.key, []]));
  const others: SupportLine[] = [];
  const put = (at: number | null, line: Line, text: string, personId: string | null): void => {
    (at === null ? others : rows.get(at)!).push({ ...line, text, personId: personId || null, anchor: false });
  };

  for (const line of form.facts.filter(isStored)) {
    addFact(form, line, put);
  }
  for (const relationship of form.storedRelationships) {
    addRelationship(form, relationship, put);
  }
  for (const line of form.facts.filter((l) => !isStored(l))) {
    addFact(form, line, put);
  }
  for (const line of form.families) {
    addFamily(form.names, line, put);
  }

  const drawn = new Set<string>();
  for (const line of [...[...rows.values()].flat(), ...others]) {
    if (line.citationLinkId !== null && !drawn.has(line.citationLinkId)) {
      line.anchor = true;
      drawn.add(line.citationLinkId);
    }
  }
  return { rows, others };
}

type Put = (at: number | null, line: Line, text: string, personId: string | null) => void;

/** Whether this citation is the target's only one, and no other line of the form still linked cites it. */
function onlyHere(form: CitationForm, citationLinkId: string | null, targetId: string | null, citedByCount: number): boolean {
  const stillCited = citesOf(form).some((cite) => cite.linkId !== citationLinkId && !cite.unlinked && cite.targetId === targetId);
  return citedByCount === 1 && !stillCited;
}

/** The key of the first name row linked to this person, or null when no row is. */
function rowOf(rows: NameRow[], personId: string): number | null {
  return rows.find((row) => row.link === 'person' && row.personId === personId)?.key ?? null;
}

/** The name a row's person goes by on a line: the linked person's, or the written one for a new person. */
function lineName(row: NameRow): string {
  return row.link === 'person' ? linkedName(row) : row.nameAsWritten.trim();
}

/**
 * Who a fact line is about: the people it cites, or, for a line written here that states a new fact, the people of its
 * name rows.
 */
function parties(names: NameRow[], line: FactLine): Party[] {
  const found: Party[] =
    line.citedPersons.length > 0
      ? line.citedPersons.map((person) => ({
          id: person.personId,
          name: person.name,
          parent: person.role === 'parent',
          row: rowOf(names, person.personId),
          personId: person.personId,
        }))
      : peopleOf(line, names).map((key) => {
          const row = names.find((r) => r.key === key)!;
          return { id: `row:${key}`, name: lineName(row), parent: roleFor(line.type) === 'parent', row: key, personId: row.link === 'person' ? row.personId : null };
        });
  return [...new Map(found.map((party) => [party.id, party])).values()];
}

/** What a fact line says in words, its date in words and its place, those it has; a new fact has only what its type takes. */
function details(line: FactLine): string[] {
  const detailBoxes = factDetailBoxes.map(({ box }) => box);
  const boxes: readonly FactBox[] =
    !isStored(line) && line.existingFactId === null ? factBoxes(line.type) : ['value', ...detailBoxes, 'date', 'place'];
  const text = (box: 'value' | FactDetailBox) => (boxes.includes(box) ? line[box].trim() : '');
  const detailTexts: FactDetails = Object.fromEntries(detailBoxes.map((box) => [box, text(box)]));
  return [
    factWords(line.type, { value: text('value'), ...detailTexts }) ?? '',
    boxes.includes('date') ? formatDate(line.date.trim()) : '',
    boxes.includes('place') && line.place ? placeName(line.place) : '',
  ].filter((part) => part !== '');
}

/** "Baptism of Rosa Cruz", or the type alone with no one to name. */
function ofPeople(title: string, people: Party[]): string {
  return people.length > 0 ? `${title} of ${joinedList(people.map((party) => party.name))}` : title;
}

/** What a fact is called on the row of one of its people. */
function titleFor(type: string, self: Party, all: Party[]): string {
  const title = label(type);
  const principals = all.filter((party) => !party.parent);
  if (self.parent) {
    // An event with no one else on it is still not the parent's own.
    return principals.length === 0 && factKind(type) === 'event' ? `${title} of a child` : ofPeople(title, principals);
  }
  const partners = factPeople(type) === 'pair' ? principals.filter((party) => party.id !== self.id) : [];
  return partners.length > 0 ? `${title} with ${joinedList(partners.map((party) => party.name))}` : title;
}

/** Adds a fact line to the row of each person it is about, or to what no row takes. */
function addFact(form: CitationForm, line: FactLine, put: Put): void {
  const { names } = form;
  const base: Line = {
    kind: line.deleted ?? 'fact',
    state: line.deleted !== null ? 'deleted' : isStored(line) ? 'stored' : line.existingFactId !== null ? 'linked' : 'new',
    citationLinkId: line.citationLinkId,
    targetId: citedFactId(line),
    lineKey: line.key,
    otherCitations: isStored(line) ? Math.max(line.citedByCount - 1, 0) : 0,
    unlinked: line.unlinked,
    onlyHere: isStored(line) && line.deleted === null && onlyHere(form, line.citationLinkId, line.targetId, line.citedByCount),
  };
  if (line.deleted !== null) {
    put(null, base, `A deleted ${line.deleted}`, null);
    return;
  }
  const all = parties(names, line);
  // A line written here that still lacks a person says only what it is.
  const unfinished = !isStored(line) && (all.length === 0 || (base.state === 'new' && factPeople(line.type) === 'pair' && all.length < 2));
  const words = (title: string) => (unfinished ? label(line.type) : [title, ...details(line)].join(', '));
  const placed = all.filter((party) => party.row !== null);
  for (const party of placed) {
    put(party.row, base, words(titleFor(line.type, party, all)), base.state === 'new' ? null : party.personId);
  }
  if (placed.length === 0) {
    const principals = all.filter((party) => !party.parent);
    put(null, base, words(ofPeople(label(line.type), principals.length > 0 ? principals : all)), base.state === 'new' ? null : (all[0]?.personId ?? null));
  }
}

/** " (adopted), challenged": what a parent-child relationship adds when it is not by birth or has a status. */
function tieSuffix(type: string, status: string | null): string {
  return `${type === 'birth' ? '' : ` (${label(type).toLowerCase()})`}${status === null ? '' : `, ${status.toLowerCase()}`}`;
}

/** Adds a stored relationship to the child's row, else the parent's, else to what no row takes. */
function addRelationship(form: CitationForm, relationship: StoredRelationship, put: Put): void {
  const { names } = form;
  const { from, to } = relationship;
  const base: Line = {
    kind: 'relationship',
    state: 'stored',
    citationLinkId: relationship.citationLinkId,
    targetId: relationship.relationshipId,
    lineKey: null,
    otherCitations: Math.max(relationship.citedByCount - 1, 0),
    unlinked: relationship.unlinked,
    onlyHere: onlyHere(form, relationship.citationLinkId, relationship.relationshipId, relationship.citedByCount),
  };
  const suffix = tieSuffix(relationship.relationshipType, relationship.status);
  const child = rowOf(names, to.personId);
  const parent = rowOf(names, from.personId);
  if (child !== null) {
    put(child, base, `Child of ${from.name}${suffix}`, to.personId);
  } else if (parent !== null) {
    put(parent, base, `Parent of ${to.name}${suffix}`, from.personId);
  } else {
    put(null, base, `${to.name}, child of ${from.name}${suffix}`, to.personId);
  }
}

/** Adds a family line written or linked here, as one line naming its parents. */
function addFamily(names: NameRow[], line: FamilyLine, put: Put): void {
  const targetId = line.existingRelationshipId;
  const base: Line = { kind: 'relationship', state: targetId === null ? 'new' : 'linked', citationLinkId: null, targetId, lineKey: line.key, otherCitations: 0, unlinked: false, onlyHere: false };
  const child = familyChild(line, names);
  const parents = familyParents(line, names);
  const key = child !== -1 ? child : (parents[0] ?? null);
  // A relationship in the tree is under its person, who is on the first row linked to them; its dialog reads them.
  const personId = targetId === null || key === null ? null : linkedPersonId(names, key);
  const at = personId === null ? key : rowOf(names, personId);
  const parentNames = [...new Set(parents)].map((key) => lineName(names.find((row) => row.key === key)!));
  const text = child !== -1 && parents.length > 0 ? `Child of ${joinedList(parentNames)}${tieSuffix(line.type, line.status)}` : 'Relationship';
  put(at, base, text, personId);
}
