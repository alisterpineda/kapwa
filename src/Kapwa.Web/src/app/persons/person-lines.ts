import { formatDate, hasDay } from '../core/dates';
import { CitationLinkView, CitationLocatorView, DateView, FactView, FamilyEventView, PersonView, RelatedPersonView } from '../core/models';
import { kinWord, label, livingInPlaceOfDeath, unnamedPersonName } from '../core/labels';

/**
 * Whether a fact is the person's own: true unless the person is on it as a parent, so a parent named on a child's
 * birth never takes that birth as theirs. A fact with no participant for the person counts as their own.
 */
export function isOwnFact(person: PersonView, fact: FactView): boolean {
  return !fact.participants.some((p) => p.personId === person.id && p.role === 'parent');
}

/** The person's preferred fact of a type: the first of that type in the server's order that is their own. */
export function preferredFact(person: PersonView, type: string): FactView | undefined {
  return person.facts.find((f) => f.type === type && isOwnFact(person, f));
}

/** The types whose later facts are alternatives to the first. */
const alternativeTypes = ['birth', 'baptism', 'death', 'burial'];

/** A fact that is not an alternative, with the later facts recorded for the same thing. */
export interface FactWithAlternatives {
  fact: FactView;
  alternatives: FactView[];
}

/** What a marriage is of: its other participants, as a set. */
function marriageKey(person: PersonView, fact: FactView): string {
  return [...new Set(fact.participants.filter((p) => p.personId !== person.id).map((p) => p.personId))].sort().join(',');
}

/**
 * The person's facts in the server's order, each that is not an alternative with its alternatives: every later own
 * birth, baptism, death or burial under the first of its type, and a marriage under the first earlier own marriage
 * with the same other participants (a marriage with no other participant never nests). Every other fact, and any fact
 * that is not the person's own, stands alone.
 */
export function withAlternatives(person: PersonView): FactWithAlternatives[] {
  const result: FactWithAlternatives[] = [];
  const firsts = new Map<string, FactWithAlternatives>();
  for (const fact of person.facts) {
    const key = !isOwnFact(person, fact)
      ? null
      : alternativeTypes.includes(fact.type)
        ? fact.type
        : fact.type === 'marriage' && marriageKey(person, fact) !== ''
          ? `marriage:${marriageKey(person, fact)}`
          : null;
    const first = key === null ? undefined : firsts.get(key);
    if (first) {
      first.alternatives.push(fact);
      continue;
    }
    const grouped = { fact, alternatives: [] };
    result.push(grouped);
    if (key !== null) {
      firsts.set(key, grouped);
    }
  }
  return result;
}

/** The types that fill the parent slots, in the order they are taken. */
const parentTypes = ['birth', 'adopted', 'unknown'];

/**
 * The person's father and mother, as the pedigree chooses them: among the ties as child that are not disproven and
 * whose type is birth, adopted or unknown, one type at a time, the first male is the father and the first female the
 * mother, and any other sex fills a free slot, father first. The result holds the father, then the mother, that exist.
 */
export function identityParents(person: PersonView): RelatedPersonView[] {
  let father: RelatedPersonView | null = null;
  let mother: RelatedPersonView | null = null;
  const ties = person.relationships.filter((r) => r.role === 'child' && r.status !== 'disproven');
  for (const type of parentTypes) {
    if (father && mother) {
      break;
    }
    const ofType = ties.filter((r) => r.relationshipType === type).map((r) => r.otherPerson);
    father ??= ofType.find((p) => p.sex === 'male') ?? null;
    mother ??= ofType.find((p) => p.sex === 'female') ?? null;
    for (const other of ofType.filter((p) => p.sex !== 'male' && p.sex !== 'female')) {
      if (!father) {
        father = other;
      } else if (!mother) {
        mother = other;
      }
    }
  }
  return [father, mother].filter((p): p is RelatedPersonView => p !== null);
}

/** A fact's normalised date in words, or null when it has none: a date known only as written is left out. */
function normalizedDateText(fact: FactView | undefined): string | null {
  return fact?.date ? formatDate(fact.date.normalized) : null;
}

/** A fact's place: its place record's name, else the place as written, else null. */
export function factPlace(fact: FactView): string | null {
  return fact.place?.untrusted.name ?? fact.untrusted.placeAsWritten;
}

/** "<birth> – <death>": the preferred birth's and death's dates, with the living status in place of a missing death. */
export function lifeLine(person: PersonView): string {
  const born = normalizedDateText(preferredFact(person, 'birth'));
  const birth = born ? born.charAt(0).toUpperCase() + born.slice(1) : 'Birth not recorded';
  const death = normalizedDateText(preferredFact(person, 'death')) ?? livingInPlaceOfDeath(person.livingStatus);
  return `${birth} – ${death}`;
}

/** A related person's name as written, or the word for an unnamed person. */
export function relatedName(person: { untrusted: { nameAsWritten: string | null } }): string {
  return person.untrusted.nameAsWritten ?? unnamedPersonName;
}

/** The year of a date's sort date. */
export function yearOf(date: DateView): string {
  return date.sortDate.slice(0, 4);
}

/** Names joined by ", " with " and " before the last; with more than three, the first three then " and N more". */
function nameList(names: string[]): string {
  if (names.length > 3) {
    return `${names.slice(0, 3).join(', ')} and ${names.length - 3} more`;
  }
  if (names.length <= 1) {
    return names.join('');
  }
  return `${names.slice(0, -1).join(', ')} and ${names[names.length - 1]}`;
}

/**
 * Who the person was, in parts to join with " · ": where they were born, whose child they were, each marriage with
 * its year, and whose parent they were. A part with nothing to say is left out.
 */
export function identityParts(person: PersonView): string[] {
  const parts: string[] = [];
  const birth = preferredFact(person, 'birth');
  const place = birth ? factPlace(birth) : null;
  if (place) {
    parts.push(`Born in ${place}`);
  }
  const parents = identityParents(person);
  if (parents.length > 0) {
    parts.push(`${kinWord('child', person.sex).toLowerCase()} of ${parents.map(relatedName).join(' and ')}`);
  }
  const marriages = withAlternatives(person).filter((e) => e.fact.type === 'marriage' && isOwnFact(person, e.fact));
  for (const { fact: marriage } of marriages) {
    const spouses = marriage.participants.filter((p) => p.personId !== person.id).map(relatedName);
    const year = marriage.date ? `, ${yearOf(marriage.date)}` : '';
    parts.push(`married${spouses.length > 0 ? ` ${spouses.join(' and ')}` : ''}${year}`);
  }
  const children = person.relationships
    .filter((r) => r.role === 'parent' && r.status !== 'disproven')
    .map((r) => relatedName(r.otherPerson));
  if (children.length > 0) {
    parts.push(`${kinWord('parent', person.sex).toLowerCase()} of ${nameList(children)}`);
  }
  return parts;
}

/** The address of a FamilySearch person ID's page. */
export function familySearchUrl(id: string): string {
  return `https://www.familysearch.org/ark:/61903/4:1:${encodeURIComponent(id)}`;
}

/** A record the person's conclusions cite: one citation, with the first link that cites it. */
export interface RecordOf {
  citationId: string;
  link: CitationLinkView;
  recordDate: DateView | null;
  locator: CitationLocatorView | null;
  sourceTitle: string | null;
}

/**
 * The distinct citations the person's facts and relationships cite, each with its first link, ordered by record date
 * with the undated last, then by source title.
 */
export function recordsOf(person: PersonView): RecordOf[] {
  const found = new Map<string, RecordOf>();
  for (const link of [...person.facts, ...person.relationships].flatMap((c) => c.citations)) {
    if (!found.has(link.citationId)) {
      found.set(link.citationId, {
        citationId: link.citationId,
        link,
        recordDate: link.recordDate ?? null,
        locator: link.locator ?? null,
        sourceTitle: link.untrusted.sourceTitle,
      });
    }
  }
  return [...found.values()].sort(
    (a, b) =>
      compareSortText(a.recordDate?.sortDate, b.recordDate?.sortDate) ||
      (a.sourceTitle ?? '').localeCompare(b.sourceTitle ?? ''),
  );
}

/** Two sort dates in order, a missing one last. */
export function compareSortText(x: string | null | undefined, y: string | null | undefined): number {
  if (x && y) {
    return x < y ? -1 : x > y ? 1 : 0;
  }
  return x ? -1 : y ? 1 : 0;
}

/** Where a citation is, short: "bk. 2, f. 153r, no. 85", else its image, else its film, else "record". */
export function shortLocator(locator: CitationLocatorView | null | undefined): string {
  const text = locator?.untrusted;
  const parts = [
    text?.book ? `bk. ${text.book}` : null,
    text?.folio ? `f. ${text.folio}${sideLetter(locator?.folioSide)}` : null,
    text?.entryNumber ? `no. ${text.entryNumber}` : null,
  ].filter((p): p is string => p !== null);
  if (parts.length > 0) {
    return parts.join(', ');
  }
  if (text?.imageNumber) {
    return `image ${text.imageNumber}`;
  }
  return text?.film ? `film ${text.film}` : 'record';
}

function sideLetter(side: string | null | undefined): string {
  return side === 'recto' ? 'r' : side === 'verso' ? 'v' : '';
}

/** Where a citation is, in words: "book 2, folio 153 recto, entry 85, film 007768840, image 263", for what it has. */
export function longLocator(locator: CitationLocatorView | null | undefined): string {
  const text = locator?.untrusted;
  const side = locator?.folioSide === 'recto' || locator?.folioSide === 'verso' ? ` ${locator.folioSide}` : '';
  return [
    text?.book ? `book ${text.book}` : null,
    text?.folio ? `folio ${text.folio}${side}` : null,
    text?.entryNumber ? `entry ${text.entryNumber}` : null,
    text?.film ? `film ${text.film}` : null,
    text?.imageNumber ? `image ${text.imageNumber}` : null,
  ]
    .filter((p): p is string => p !== null)
    .join(', ');
}

/** What a record chip says: "<year> · <short locator>", the year left out when there is no record date. */
export function chipText(recordDate: DateView | null | undefined, locator: CitationLocatorView | null | undefined): string {
  const where = shortLocator(locator);
  return recordDate ? `${yearOf(recordDate)} · ${where}` : where;
}

/** A record chip's accessible name: "<record date>, <source title>, <long locator>", leaving out what is missing. */
export function chipName(
  recordDate: DateView | null | undefined,
  sourceTitle: string | null | undefined,
  locator: CitationLocatorView | null | undefined,
): string {
  return [recordDate ? formatDate(recordDate.normalized) : null, sourceTitle || null, longLocator(locator) || null]
    .filter((p): p is string => p !== null)
    .join(', ');
}

/** One run of a fact's line: plain text, or a place's name that links to its page. */
export interface LinePiece {
  text: string;
  placeId?: string;
}

/** A fact's date as the page words it: the normalised date in words, else the date as written, else null. */
export function factDate(fact: FactView): string | null {
  return fact.date ? formatDate(fact.date.normalized) : fact.untrusted.dateAsWritten;
}

/** A fact's place as a line piece: a link to its page when the fact names a place record. */
function placePiece(fact: FactView): LinePiece | null {
  const text = factPlace(fact);
  return text ? { text, placeId: fact.place?.id } : null;
}

/** The type, then a colon and the pieces that exist, apart by commas. */
function typedLine(type: string, pieces: (LinePiece | null)[]): LinePiece[] {
  const present = pieces.filter((p): p is LinePiece => p !== null);
  if (present.length === 0) {
    return [{ text: type }];
  }
  return [{ text: `${type}: ` }, ...present.flatMap((p, i) => (i === 0 ? [p] : [{ text: ', ' }, p]))];
}

/** An event's line: the type, then its date, place and value. */
export function eventLine(fact: FactView): LinePiece[] {
  const date = factDate(fact);
  const value = fact.untrusted.value;
  return typedLine(label(fact.type), [date ? { text: date } : null, placePiece(fact), value ? { text: value } : null]);
}

/** A state's line up to "as of": the type, then the value and the place. */
export function stateHead(fact: FactView): LinePiece[] {
  const value = fact.untrusted.value;
  const shown = fact.type === 'marital_status' && value ? label(value) : value;
  return typedLine(label(fact.type), [shown ? { text: shown } : null, placePiece(fact)]);
}

/** The other people of a marriage fact: none for any other type. */
export function otherParticipants(fact: FactView, personId: string): FactView['participants'] {
  return fact.type === 'marriage' ? fact.participants.filter((p) => p.personId !== personId) : [];
}

/** The role the record writes for the person on a fact, or null. */
export function ownRole(fact: FactView, personId: string): string | null {
  return fact.participants.find((p) => p.personId === personId)?.untrusted.roleAsWritten ?? null;
}

/** One date a state is "as of"; it links to the citation link behind it when there is one. */
export interface AsOf {
  text: string;
  date: DateView | null;
  sortDate: string | null;
  link?: CitationLinkView;
}

/**
 * The dates a state fact reads "as of". A fact with a date of its own is as of that date alone; otherwise it is as of
 * each distinct record date of its citations, earliest first.
 */
export function asOfDates(fact: FactView): AsOf[] {
  const own = factDate(fact);
  if (own !== null) {
    return [{ text: own, date: fact.date ?? null, sortDate: fact.date?.sortDate ?? null, link: fact.citations[0] }];
  }
  const found = new Map<string, AsOf>();
  for (const link of fact.citations) {
    const date = link.recordDate;
    if (date && !found.has(date.normalized)) {
      found.set(date.normalized, { text: formatDate(date.normalized), date, sortDate: date.sortDate, link });
    }
  }
  return [...found.values()].sort((a, b) => compareSortText(a.sortDate, b.sortDate));
}

/** A year column's text: the qualifier word that goes above the year, if any, and the year. */
export interface YearText {
  word: string | null;
  year: string;
}

/**
 * A date's year for the year column: an exact date shows its year; about, before and after show that word above the
 * year; between shows "between" above the start and end years.
 */
export function yearText(date: DateView): YearText {
  const year = yearOf(date);
  switch (date.qualifier) {
    case 'about':
    case 'before':
    case 'after':
      return { word: date.qualifier, year };
    case 'between':
      return { word: 'between', year: `${year}–${date.sortDateEnd ? yearOf({ ...date, sortDate: date.sortDateEnd }) : year}` };
    default:
      return { word: null, year };
  }
}

/**
 * The person's age at a date, from their preferred birth: "age 23" in whole years when both dates are exact with a
 * day, else "age ~23" from the difference of their years. Null when the birth or the date has no normalised date, or
 * the date's year is before the birth year.
 */
export function ageAt(person: PersonView, date: DateView | null | undefined): string | null {
  const birth = preferredFact(person, 'birth')?.date;
  if (!birth || !date) {
    return null;
  }
  const years = Number(yearOf(date)) - Number(yearOf(birth));
  if (years < 0) {
    return null;
  }
  if (birth.qualifier === 'exact' && date.qualifier === 'exact' && hasDay(birth.normalized) && hasDay(date.normalized)) {
    const whole = years - (date.sortDate.slice(5, 10) < birth.sortDate.slice(5, 10) ? 1 : 0);
    return whole < 0 ? null : `age ${whole}`;
  }
  return `age ~${years}`;
}

/** The year column and the age that every dated row of Life carries. */
interface LifeRowDate {
  /** The date the row stands at: an event's date, a state's first "as of" date. */
  date: DateView | null;
  year: YearText | null;
  /** "to <year>" under the year when a state runs to a later year. */
  yearTo: string | null;
  age: string | null;
}

/** A fact of the person, with the dates it reads as of. */
export interface OwnLifeRow extends LifeRowDate {
  kind: 'own';
  fact: FactView;
  /** A state's "as of" dates; empty for an event. */
  asOf: AsOf[];
  /** The facts recorded for the same thing after this one, each drawn inside the row. */
  alternatives: OwnLifeRow[];
}

/** A close relative's birth or death, shown in the person's Life. */
export interface FamilyLifeRow extends LifeRowDate {
  kind: 'family';
  event: FamilyEventView;
}

/** One row of Life. */
export type LifeRow = OwnLifeRow | FamilyLifeRow;

function lifeRow(person: PersonView, grouped: FactWithAlternatives, birth: FactView | undefined): OwnLifeRow {
  const row = factRow(person, grouped.fact, birth);
  row.alternatives = grouped.alternatives.map((alternative) => ({ ...factRow(person, alternative, birth), age: null }));
  return row;
}

function factRow(person: PersonView, fact: FactView, birth: FactView | undefined): OwnLifeRow {
  const asOf = fact.kind === 'state' ? asOfDates(fact) : [];
  const date = fact.kind === 'state' ? (asOf[0]?.date ?? null) : (fact.date ?? null);
  const last = asOf.length > 1 ? asOf[asOf.length - 1].date : null;
  return {
    kind: 'own',
    fact,
    asOf,
    alternatives: [],
    date,
    year: date ? yearText(date) : null,
    yearTo: date && last && yearOf(last) !== yearOf(date) ? `to ${yearOf(last)}` : null,
    age: fact === birth ? null : ageAt(person, date),
  };
}

function familyRow(person: PersonView, event: FamilyEventView): FamilyLifeRow {
  return { kind: 'family', event, date: event.date, year: yearText(event.date), yearTo: null, age: ageAt(person, event.date) };
}

/** What a close relative's event is called in a line: "born" for a birth, "died" for a death. */
export function familyEventVerb(type: string): string {
  return type === 'birth' ? 'born' : type === 'death' ? 'died' : label(type).toLowerCase();
}

/** The word for the relative a family event is about, from the person's side. */
export function familyEventKin(event: FamilyEventView): string {
  return kinWord(event.relation, event.person.sex);
}

/** The person's close family events, leaving out any whose fact is already one of the person's own rows. */
export function familyEventsOf(person: PersonView): FamilyEventView[] {
  const facts = new Set(person.facts.map((f) => f.id));
  return (person.familyEvents ?? []).filter((event) => !facts.has(event.factId));
}

/**
 * The rows of Life: every fact of the person that is not an alternative, and their close family events when asked for,
 * in one list by date, undated last; on the same date events and family events come before states, events keep the
 * server's order and states go by type label.
 */
export function lifeRows(person: PersonView, showFamily: boolean): LifeRow[] {
  const birth = preferredFact(person, 'birth');
  const rows: LifeRow[] = withAlternatives(person).map((grouped) => lifeRow(person, grouped, birth));
  if (showFamily) {
    rows.push(...familyEventsOf(person).map((event) => familyRow(person, event)));
  }
  const isState = (row: LifeRow) => row.kind === 'own' && row.fact.kind === 'state';
  return rows.sort(
    (a, b) =>
      compareSortText(a.date?.sortDate, b.date?.sortDate) ||
      Number(isState(a)) - Number(isState(b)) ||
      (a.kind === 'own' && b.kind === 'own' && a.fact.kind === 'state'
        ? label(a.fact.type).localeCompare(label(b.fact.type))
        : 0),
  );
}
