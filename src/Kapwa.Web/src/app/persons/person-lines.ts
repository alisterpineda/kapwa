import { formatDate, hasDay, sameText } from '../core/dates';
import { CitationLinkView, CitationLocatorView, DateView, FactView, FamilyEventView, LifeDatesView, NamedInCitationView, PersonView, RelatedPersonView, RelationshipView } from '../core/models';
import { kinWord, label, unnamedPersonName } from '../core/labels';

/**
 * Whether a fact is the person's own: true unless the person is on it as a parent, so a parent named on a child's
 * birth never takes that birth as theirs. A fact with no participant for the person counts as their own.
 */
export function isOwnFact(person: PersonView, fact: FactView): boolean {
  return !fact.participants.some((p) => p.personId === person.id && p.role === 'parent');
}

/** Whether a fact is one of the person's own marriages. */
export function isOwnMarriage(person: PersonView, fact: FactView): boolean {
  return fact.type === 'marriage' && isOwnFact(person, fact);
}

/**
 * What a fact is called on the person's page: its type, or "<type> of a child" for an event the person is on only as a
 * parent, since such an event names no child and is not the person's own birth, baptism or death. A state keeps its
 * type: an occupation or residence a record gives for a parent is the parent's.
 */
export function factTitle(person: PersonView, fact: FactView): string {
  return fact.kind === 'event' && !isOwnFact(person, fact) ? `${label(fact.type)} of a child` : label(fact.type);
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

/**
 * The preferred birth's and death's dates: "<birth> – <death>" with both, "Born <birth>" or "Died <death>" with one,
 * null with neither. A date known only as written counts as missing.
 */
export function lifeLine(person: PersonView): string | null {
  const born = normalizedDateText(preferredFact(person, 'birth'));
  const died = normalizedDateText(preferredFact(person, 'death'));
  if (born && died) {
    return capitalized(`${born} – ${died}`);
  }
  if (born) {
    return `Born ${born}`;
  }
  return died ? `Died ${died}` : null;
}

/** The text with its first letter in upper case. */
function capitalized(text: string): string {
  return text.charAt(0).toUpperCase() + text.slice(1);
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
  const marriages = withAlternatives(person).filter((e) => isOwnMarriage(person, e.fact));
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

/** A citation the person's conclusions cite, with the first link that cites it. */
export interface PersonCitation {
  citationId: string;
  link: CitationLinkView;
  recordDate: DateView | null;
  locator: CitationLocatorView | null;
  sourceTitle: string | null;
}

/** One link per distinct citation ID, each the first of its citation's links in the order given. */
export function firstLinkPerCitation(links: CitationLinkView[]): CitationLinkView[] {
  const found = new Map<string, CitationLinkView>();
  for (const link of links) {
    if (!found.has(link.citationId)) {
      found.set(link.citationId, link);
    }
  }
  return [...found.values()];
}

/**
 * The distinct citations the person's facts and relationships cite, each with its first link, ordered by record date
 * with the undated last, then by source title.
 */
export function citationsOf(person: PersonView): PersonCitation[] {
  return firstLinkPerCitation([...person.facts, ...person.relationships].flatMap((c) => c.citations))
    .map((link) => ({
      citationId: link.citationId,
      link,
      recordDate: link.recordDate ?? null,
      locator: link.locator ?? null,
      sourceTitle: link.untrusted.sourceTitle,
    }))
    .sort(
      (a, b) =>
        compareSortText(a.recordDate?.sortDate, b.recordDate?.sortDate) ||
        (a.sourceTitle ?? '').localeCompare(b.sourceTitle ?? ''),
    );
}

/** How many of the person's facts and relationships have a link to each citation, by citation ID: its card's supports. */
export function conclusionsCiting(person: PersonView): ReadonlyMap<string, number> {
  return new Map(citationCards(person).map((card) => [card.citationId, card.supports.length]));
}

/** Two sort dates in order, a missing one last. */
export function compareSortText(x: string | null | undefined, y: string | null | undefined): number {
  if (x && y) {
    return x < y ? -1 : x > y ? 1 : 0;
  }
  return x ? -1 : y ? 1 : 0;
}

/** Where a citation is, short: "bk. 2, f. 153r, no. 85", else its image, else its film, else "citation". */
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
  return text?.film ? `film ${text.film}` : 'citation';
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

/**
 * What a citation chip says: "<Event> <year> · <where>", as "Marriage 1914 · no. 85". Where is the entry number when
 * the citation has one, else its short locator. The year is left out when there is no record date, and the event when
 * there is none (then "<year> · <short locator>").
 */
export function chipText(
  recordDate: DateView | null | undefined,
  locator: CitationLocatorView | null | undefined,
  recordEvent?: string | null,
): string {
  const entryNumber = locator?.untrusted.entryNumber;
  const where = recordEvent && entryNumber ? `no. ${entryNumber}` : shortLocator(locator);
  const when = [recordEvent ? label(recordEvent) : null, recordDate ? yearOf(recordDate) : null]
    .filter((p): p is string => p !== null)
    .join(' ');
  return when ? `${when} · ${where}` : where;
}

/** A chip's accessible name: its text, then "<record date>, <source title>, <long locator>", leaving out what is missing. */
export function chipName(
  recordDate: DateView | null | undefined,
  sourceTitle: string | null | undefined,
  locator: CitationLocatorView | null | undefined,
  recordEvent?: string | null,
): string {
  return [
    chipText(recordDate, locator, recordEvent),
    recordDate ? formatDate(recordDate.normalized) : null,
    sourceTitle || null,
    longLocator(locator) || null,
  ]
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

/** An event's line: its title, then its date, place and value. */
export function eventLine(fact: FactView, title: string): LinePiece[] {
  const date = factDate(fact);
  const value = fact.untrusted.value;
  return typedLine(title, [date ? { text: date } : null, placePiece(fact), value ? { text: value } : null]);
}

/**
 * A fact's line on the person's page: an event's title, date, place and value, or a state's title, value and place, up
 * to "as of", where the title is `factTitle`'s.
 */
export function factLine(person: PersonView, fact: FactView): LinePiece[] {
  const title = factTitle(person, fact);
  return fact.kind === 'event' ? eventLine(fact, title) : stateHead(fact, title);
}

/** A citation's record date in words and its source title, apart by a comma, for what it has. */
export function citationLine(recordDate: string | undefined, sourceTitle: string | null): string {
  return [recordDate ? formatDate(recordDate) : null, sourceTitle].filter((p) => p).join(', ');
}

/** A state's line up to "as of": its title, then the value and the place. */
export function stateHead(fact: FactView, title: string): LinePiece[] {
  const value = fact.untrusted.value;
  const shown = fact.type === 'marital_status' && value ? label(value) : value;
  return typedLine(title, [shown ? { text: shown } : null, placePiece(fact)]);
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

/** The person's close family events, leaving out any whose fact is already one of the person's rows. */
export function familyEventsOf(person: PersonView): FamilyEventView[] {
  const facts = new Set(person.facts.map((f) => f.id));
  return (person.familyEvents ?? []).filter((event) => !facts.has(event.factId));
}

/**
 * The rows of Life: every fact of the person that is not an alternative, a fact they are on only as a parent among
 * them, and their close family events when asked for, in one list by date, undated last; on the same date events and
 * family events come before states, events keep the server's order and states go by type label.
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

/** A year as the rail writes it, on one line: the qualifier word before the year, as in "about 1893". */
function yearInLine(date: DateView): string {
  const { word, year } = yearText(date);
  return word ? `${word} ${year}` : year;
}

/**
 * A relative's life years in a row of the family rail: "b. about 1893" for a birth alone, "d. 1930" for a death alone,
 * "1891 – 1930" for both, each with its qualifier word. Null when neither date is known.
 */
export function lifeYears(life: LifeDatesView | null | undefined): string | null {
  if (life?.birth && life.death) {
    return `${yearInLine(life.birth)} – ${yearInLine(life.death)}`;
  }
  if (life?.birth) {
    return `b. ${yearInLine(life.birth)}`;
  }
  return life?.death ? `d. ${yearInLine(life.death)}` : null;
}

/** The number of distinct citations a list of citation links cites. */
export function distinctCitations(links: CitationLinkView[]): number {
  return new Set(links.map((l) => l.citationId)).size;
}

/** One of the person's marriages that is not an alternative, with the other participant it is drawn for. */
export interface SpouseRow {
  marriage: FactView;
  spouse: FactView['participants'][number];
}

/**
 * The person's spouses: one row per other participant of each own marriage that is not an alternative, by the
 * marriage's date with the undated last, so a second record of the same marriage gives no second row.
 */
export function spouses(person: PersonView): SpouseRow[] {
  return withAlternatives(person)
    .map((e) => e.fact)
    .filter((fact) => isOwnMarriage(person, fact))
    .sort((a, b) => compareSortText(a.date?.sortDate, b.date?.sortDate))
    .flatMap((marriage) => otherParticipants(marriage, person.id).map((spouse) => ({ marriage, spouse })));
}

/** Children with the same other parents; the heading is "with" their names, the unrecorded line, or none. */
export interface ChildGroup {
  heading: 'with' | 'unrecorded' | 'none';
  coParents: RelatedPersonView[];
  /** True when the heading is "with" and the person shares no marriage fact with any of the co-parents. */
  noMarriage: boolean;
  rows: RelationshipView[];
}

/**
 * The person's children's ties in groups by who else is a parent of the child, in the order each group's first row
 * comes. Rows with no other parent come last; when no row has one, all the rows are one group with no heading.
 */
export function childGroups(person: PersonView, rows: RelationshipView[]): ChildGroup[] {
  const groups = new Map<string, ChildGroup>();
  for (const row of rows) {
    const coParents = [...row.coParents].sort((a, b) => a.personId.localeCompare(b.personId));
    const key = coParents.map((p) => p.personId).join(',');
    const group = groups.get(key) ?? { heading: 'none', coParents, noMarriage: false, rows: [] };
    group.rows.push(row);
    groups.set(key, group);
  }
  const all = [...groups.values()];
  const recorded = all.filter((g) => g.coParents.length > 0);
  const unrecorded = all.filter((g) => g.coParents.length === 0);
  if (recorded.length === 0) {
    return unrecorded;
  }
  const married = new Set(
    person.facts
      .filter((f) => isOwnMarriage(person, f))
      .flatMap((f) => otherParticipants(f, person.id).map((p) => p.personId)),
  );
  return [
    ...recorded.map((g): ChildGroup => ({ ...g, heading: 'with', noMarriage: !g.coParents.some((p) => married.has(p.personId)) })),
    ...unrecorded.map((g): ChildGroup => ({ ...g, heading: 'unrecorded' })),
  ];
}

/** A sibling as the rail words them: who they share parents with when not all, the ties' types and any challenge. */
export interface SiblingRow {
  sibling: RelatedPersonView;
  /** The shared parents' names joined by " and "; null when the sibling shares all the person's parents. */
  through: string | null;
  /** The distinct types of the sibling's ties that are not birth, in words. */
  types: string[];
  challenged: boolean;
}

/** Whether the person has a parent, by a tie as child that is not disproven. */
export function hasParent(person: PersonView): boolean {
  return person.relationships.some((r) => r.role === 'child' && r.status !== 'disproven');
}

/** The person's siblings in the server's order, each worded for the rail. */
export function siblingRows(person: PersonView): SiblingRow[] {
  const parents = new Set(person.relationships.filter((r) => r.role === 'child' && r.status !== 'disproven').map((r) => r.otherPerson.personId));
  return (person.siblings ?? []).map(({ person: sibling, through }) => {
    const shared = new Map(through.map((t) => [t.parent.personId, t.parent]));
    const all = [...parents].every((id) => shared.has(id));
    return {
      sibling,
      through: all ? null : [...shared.values()].map(relatedName).join(' and '),
      types: [...new Set(through.map((t) => t.relationshipType).filter((t) => t !== 'birth'))].map(label),
      challenged: through.some((t) => t.status === 'challenged'),
    };
  });
}

/** How the citations write the person's name: the spellings that match none of their names, or the names they match. */
export interface WrittenAs {
  /** The distinct spellings of the citations naming the person that are none of their names, first seen first. */
  others: string[];
  /** The person's names that the citations write, in the names' order; used only when there are no others. */
  matched: string[];
}

/**
 * How the citations that name the person write the name, compared as the server compares text; null when none of
 * them has the name written.
 */
export function writtenAs(person: PersonView): WrittenAs | null {
  const spellings = person.namedIn.map((c) => c.untrusted.nameAsWritten).filter((n): n is string => !!n && n.trim() !== '');
  if (spellings.length === 0) {
    return null;
  }
  const names = person.names.map((n) => n.untrusted.nameAsWritten).filter((n): n is string => !!n);
  const others: string[] = [];
  for (const spelling of spellings) {
    if (!names.some((n) => sameText(n, spelling)) && !others.some((o) => sameText(o, spelling))) {
      others.push(spelling);
    }
  }
  const matched = names.filter((n) => spellings.some((s) => sameText(n, s)));
  return { others, matched };
}

/** One conclusion a citation supports, with the citation links by which it cites that citation. */
export type CitationSupport =
  | { kind: 'fact'; fact: FactView; links: CitationLinkView[] }
  | { kind: 'relationship'; relationship: RelationshipView; links: CitationLinkView[] };

/** A citation the person's conclusions cite, with how it writes the person's name and each conclusion it supports. */
export interface CitationCard extends PersonCitation {
  names: NamedInCitationView[];
  supports: CitationSupport[];
}

/**
 * The citations the person's conclusions cite, in the order of `citationsOf`, each with the citations' names that are the
 * person and the facts, then the relationships, that cite it, in the person's order.
 */
export function citationCards(person: PersonView): CitationCard[] {
  return citationsOf(person).map((citation) => {
    const of = (links: CitationLinkView[]) => links.filter((l) => l.citationId === citation.citationId);
    return {
      ...citation,
      names: person.namedIn.filter((n) => n.citationId === citation.citationId),
      supports: [
        ...person.facts.map((fact): CitationSupport => ({ kind: 'fact', fact, links: of(fact.citations) })),
        ...person.relationships.map(
          (relationship): CitationSupport => ({ kind: 'relationship', relationship, links: of(relationship.citations) }),
        ),
      ].filter((s) => s.links.length > 0),
    };
  });
}

/** How many citations the Citations view shows: those the person's conclusions cite and those that only name the person. */
export function citationCount(person: PersonView): number {
  return citationsOf(person).length + new Set(namingOnly(person).map((n) => n.citationId)).size;
}

/** The citations that name the person and that none of the person's conclusions cite, in the server's order. */
export function namingOnly(person: PersonView): NamedInCitationView[] {
  const cited = new Set([...person.facts, ...person.relationships].flatMap((c) => c.citations).map((l) => l.citationId));
  return person.namedIn.filter((n) => !cited.has(n.citationId));
}

/** What the person is to the other person of a relationship: "Son" of a parent, "Father" of a child. */
export function relationshipKin(person: PersonView, relationship: RelationshipView): string {
  return kinWord(relationship.role === 'parent' ? 'parent' : 'child', person.sex);
}
