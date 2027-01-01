import { formatDate, hasDay, sameText } from '../core/dates';
import { CitationLinkView, CitationLocatorView, CoupleView, DateView, FactDetails, FactView, FamilyEventView, LifeDatesView, NamedInCitationView, PersonView, RelatedPersonView, RelationshipView, SearchHit, TreePersonView } from '../core/models';
import { joinedList, kinWord, label, unnamedPersonName, factWords } from '../core/labels';
import { factKind, factOnce, factPeople } from '../core/vocabulary';

/** What a person is called on their page and in the header's trail: their first name as written. */
export function personName(person: PersonView): string {
  return person.names[0]?.untrusted?.nameAsWritten ?? unnamedPersonName;
}

/**
 * Whether a fact is the person's own: true unless the person is on it as a parent, so a parent named on a child's
 * birth never takes that birth as theirs. A fact with no participant for the person counts as their own.
 */
export function isOwnFact(person: PersonView, fact: FactView): boolean {
  return !fact.participants.some((p) => p.personId === person.id && p.role === 'parent');
}

/**
 * What a fact is called on the person's page: its type, or "<type> of a child" for an event the person is on only as a
 * parent, since such an event names no child and is not the person's own birth, baptism or death. A state keeps its
 * type: an occupation or residence a record gives for a parent is the parent's.
 */
export function factTitle(person: PersonView, fact: FactView): string {
  return ownedFactTitle(fact, isOwnFact(person, fact));
}

/** The same, given whether the fact is the person's own. */
export function ownedFactTitle({ type, kind }: Pick<FactView, 'type' | 'kind'>, own: boolean): string {
  return kind === 'event' && !own ? `${label(type)} of a child` : label(type);
}

/** The person's preferred fact of a type: the first of that type in the server's order that is their own. */
export function preferredFact(person: PersonView, type: string): FactView | undefined {
  return person.facts.find((f) => f.type === type && isOwnFact(person, f));
}

/** A fact that is not an alternative, with the later facts recorded for the same thing. */
export interface FactWithAlternatives {
  fact: FactView;
  alternatives: FactView[];
}

/** Who a pair fact is with: its other participants, as a set. */
function pairKey(person: PersonView, fact: FactView): string {
  return [...new Set(fact.participants.filter((p) => p.personId !== person.id).map((p) => p.personId))].sort().join(',');
}

/**
 * The person's facts in the server's order, each that is not an alternative with its alternatives: every later own
 * fact of a type the person has once (birth, baptism, confirmation, death, burial) under the first of its type, and a
 * fact of a pair type had once (no pair type is today: a couple may have several marriages) under the first earlier own
 * one with the same other participants (one with no other participant never nests). Every other fact, and any fact that
 * is not the person's own, stands alone.
 */
export function withAlternatives(person: PersonView): FactWithAlternatives[] {
  const result: FactWithAlternatives[] = [];
  const firsts = new Map<string, FactWithAlternatives>();
  for (const fact of person.facts) {
    const key = !isOwnFact(person, fact) || !factOnce(fact.type)
      ? null
      : factPeople(fact.type) === 'each'
        ? fact.type
        : pairKey(person, fact) !== ''
          ? `${fact.type}:${pairKey(person, fact)}`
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

/** What a line about a fact reads of it, which a fact on a memo has too. */
export type LineFact = Pick<FactView, 'type' | 'date' | 'place'> & { untrusted: FactDetails & { value: string | null } };

/** A fact's place: its place record's name, else null. */
export function factPlace(fact: LineFact): string | null {
  return fact.place?.untrusted.name ?? null;
}

/** An event on one line, `word` then its date and place as far as they are known, "Born 14 May 1912 in Ashmere"; null when neither is. */
export function lifeEventLine(word: string, fact: FactView | undefined): string | null {
  const date = normalizedDateText(fact);
  const place = fact ? factPlace(fact) : null;
  return date || place ? joinKnown([word, date, place ? `in ${place}` : null], ' ') : null;
}

/** The parts of a line that are known, joined by `separator`: middle dots unless another is given. */
export function joinKnown(parts: (string | null)[], separator = ' · '): string {
  return parts.filter((p): p is string => p !== null && p !== '').join(separator);
}

/**
 * The preferred birth's and death's dates: "<birth> – <death>" with both, "Born <birth>" or "Died <death>" with one,
 * null with neither. A date known only as written counts as missing. When the death is not dated, the birthplace
 * follows the birth, as "Born <birth> in <place>", or stands alone as "Born in <place>" when the birth is not dated
 * either.
 */
export function lifeLine(person: PersonView): string | null {
  const birth = preferredFact(person, 'birth');
  const born = normalizedDateText(birth);
  const died = normalizedDateText(preferredFact(person, 'death'));
  if (born && died) {
    return capitalized(`${born} – ${died}`);
  }
  if (died) {
    return `Died ${died}`;
  }
  return lifeEventLine('Born', birth);
}

/** The text with its first letter in upper case. */
export function capitalized(text: string): string {
  return text.charAt(0).toUpperCase() + text.slice(1);
}

/** A related person's name as written, or the word for an unnamed person. */
export function relatedName(person: { untrusted: { nameAsWritten: string | null } }): string {
  return person.untrusted.nameAsWritten ?? unnamedPersonName;
}

/** A person a search found as a slot or a box shows them, with what the search said of them. */
export function personOfHit(hit: SearchHit): TreePersonView {
  return { personId: hit.id, sex: hit.sex ?? '', untrusted: { nameAsWritten: hit.untrusted.nameAsWritten }, life: hit.life };
}

/** The year of a date's sort date. */
export function yearOf(date: DateView): string {
  return date.sortDate.slice(0, 4);
}

/**
 * Whose child the person was, as "Son of <father> and <mother>", or null when no parent is known. For a page
 * without the family rail, which lists the parents itself.
 */
export function identityLine(person: PersonView): string | null {
  const parents = identityParents(person);
  return parents.length > 0 ? `${kinWord('child', person.sex)} of ${parents.map(relatedName).join(' and ')}` : null;
}

/** The address of a FamilySearch person ID's page. */
export function familySearchUrl(id: string): string {
  return `https://www.familysearch.org/ark:/61903/4:1:${encodeURIComponent(id)}`;
}

/** A citation the person's facts and relationships cite, with the first link that cites it. */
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

/** How many of a person's facts and how many of their relationships cite one citation. */
export interface Backing {
  facts: number;
  relationships: number;
}

/** How many of the person's facts and relationships have a link to each citation, by citation ID: its card's supports. */
export function backingOf(person: PersonView): ReadonlyMap<string, Backing> {
  return new Map(
    citationCards(person).map((card) => [
      card.citationId,
      {
        facts: card.supports.filter((s) => s.kind === 'fact').length,
        relationships: card.supports.filter((s) => s.kind === 'relationship').length,
      },
    ]),
  );
}

/** Two sort dates in order, a missing one last. */
export function compareSortText(x: string | null | undefined, y: string | null | undefined): number {
  if (x && y) {
    return x < y ? -1 : x > y ? 1 : 0;
  }
  return x ? -1 : y ? 1 : 0;
}

/** Where a citation is in its source, as written: its "where in the source" text, or an empty string when it has none. */
export function longLocator(locator: CitationLocatorView | null | undefined): string {
  return locator?.untrusted.locator?.trim() ?? '';
}

/** What a citation chip says, in parts, each null when it is left out. */
export interface ChipParts {
  year: string | null;
  title: string | null;
  where: string | null;
}

/**
 * The parts of a citation chip: the record date's year, the source title, and the citation's "where in the source",
 * which reads "citation" when there is neither a title nor a where.
 */
export function chipParts(
  recordDate: DateView | null | undefined,
  sourceTitle: string | null | undefined,
  locator: CitationLocatorView | null | undefined,
): ChipParts {
  const title = sourceTitle?.trim() || null;
  const where = longLocator(locator) || null;
  return { year: recordDate ? yearOf(recordDate) : null, title, where: where ?? (title ? null : 'citation') };
}

/** A chip's accessible name: the words it shows, as "1921 · Census of Calderwick · Book 4", then the record date in words. */
export function chipName(
  recordDate: DateView | null | undefined,
  sourceTitle: string | null | undefined,
  locator: CitationLocatorView | null | undefined,
): string {
  const { year, title, where } = chipParts(recordDate, sourceTitle, locator);
  return joinKnown([joinKnown([year, title, where]), recordDate ? formatDate(recordDate.normalized) : null], ', ');
}

/** One run of a fact's line: plain text, or a place's name that links to its page. */
export interface LinePiece {
  text: string;
  placeId?: string;
}

/** A fact's date as the page words it: the normalised date in words, else null. */
export function factDate(fact: LineFact): string | null {
  return fact.date ? formatDate(fact.date.normalized) : null;
}

/** A fact's place as a line piece: a link to its page when the fact names a place record. */
function placePiece(fact: LineFact): LinePiece | null {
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
export function eventLine(fact: LineFact, title: string): LinePiece[] {
  const date = factDate(fact);
  const value = factWords(fact.type, fact.untrusted);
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
export function stateHead(fact: LineFact, title: string): LinePiece[] {
  const value = factWords(fact.type, fact.untrusted);
  return typedLine(title, [value ? { text: value } : null, placePiece(fact)]);
}

/** The other people of a pair fact (a marriage, partnership, divorce and the like): none for any other type. */
export function otherParticipants(fact: FactView, personId: string): FactView['participants'] {
  return factPeople(fact.type) === 'pair' ? fact.participants.filter((p) => p.personId !== personId) : [];
}

/** A fact in plain text: an event's line, or a state's with the date it is "as of". */
export function factText(fact: LineFact, title = label(fact.type)): string {
  const state = factKind(fact.type) === 'state';
  const line = (state ? stateHead(fact, title) : eventLine(fact, title)).map((piece) => piece.text).join('');
  const date = state ? factDate(fact) : null;
  return date ? `${line}, as of ${date}` : line;
}

/**
 * A person's fact in plain text, as their page words it, with whom an event of a pair was. It stands without the fact's
 * row beside it, so an event the person is on only as a parent names the child, as "Birth of Rosa Cruz", when it lists one.
 */
export function personFactText(person: PersonView, fact: FactView): string {
  const children = fact.kind === 'event' && !isOwnFact(person, fact) ? fact.participants.filter((p) => p.role !== 'parent') : [];
  const title = children.length > 0 ? `${label(fact.type)} of ${children.map(relatedName).join(' and ')}` : factTitle(person, fact);
  const line = factText(fact, title);
  const others = fact.kind === 'event' ? otherParticipants(fact, person.id).map(relatedName) : [];
  return others.length > 0 ? `${line} with ${others.join(' and ')}` : line;
}

/** A person's relationship in plain text, as their page's citations word it: "Daughter of Juan Cruz (adopted) disproven". */
export function relationshipText(person: PersonView, relationship: RelationshipView): string {
  const type = relationship.relationshipType !== 'birth' ? `(${label(relationship.relationshipType)})` : null;
  return joinKnown([`${relationshipKin(person, relationship)} of ${relatedName(relationship.otherPerson)}`, type, relationship.status ?? null], ' ');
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
 * The dates a state fact stands at. A fact with a date of its own stands at that date alone, and its line reads "as of"
 * it; otherwise it stands at each distinct record date of its citations, earliest first, which only its year column
 * shows.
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
  /** A state's dates from `asOfDates`; empty for an event. The line shows the first only when the fact has its own date. */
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
 * them, and their close family events, in one list by date, undated last; on the same date events and
 * family events come before states, events keep the server's order and states go by type label.
 */
export function lifeRows(person: PersonView): LifeRow[] {
  const birth = preferredFact(person, 'birth');
  const rows: LifeRow[] = withAlternatives(person).map((grouped) => lifeRow(person, grouped, birth));
  rows.push(...familyEventsOf(person).map((event) => familyRow(person, event)));
  const orderOf = (row: LifeRow): LifeOrder => ({
    sortDate: row.date?.sortDate,
    state: row.kind === 'own' && row.fact.kind === 'state' ? row.fact.type : null,
  });
  return rows.sort((a, b) => compareInLife(orderOf(a), orderOf(b)));
}

/** What something in a person's life is put in order by: the date it stands at, and its type when it is a state. */
export interface LifeOrder {
  sortDate: string | null | undefined;
  state: string | null;
}

/** The order of Life, as `lifeRows` says it. */
export function compareInLife(a: LifeOrder, b: LifeOrder): number {
  return (
    compareSortText(a.sortDate, b.sortDate) ||
    Number(a.state !== null) - Number(b.state !== null) ||
    (a.state !== null && b.state !== null ? label(a.state).localeCompare(label(b.state)) : 0)
  );
}

/** The dates of the person's preferred birth and death, as a related person's `life` gives them. */
export function lifeOf(person: PersonView): LifeDatesView {
  return { birth: preferredFact(person, 'birth')?.date ?? null, death: preferredFact(person, 'death')?.date ?? null };
}

/** A year as the rail writes it, on one line: the qualifier word before the year, as in "about 1893". */
export function yearInLine(date: DateView): string {
  const { word, year } = yearText(date);
  return word ? `${word} ${year}` : year;
}

/** The words before a birth year alone and a death year alone. */
export interface LifeWords {
  birth: string;
  death: string;
}

/**
 * A person's life years on one line: "b. about 1893" for a birth alone, "d. 1930" for a death alone, "1891 – 1930" for
 * both, each with its qualifier word. Null when neither date is known. The abbreviations are for a line shared with the
 * name, as in the family rail; `words` gives others where there is room.
 */
export function lifeYears(life: LifeDatesView | null | undefined, words: LifeWords = { birth: 'b.', death: 'd.' }): string | null {
  if (life?.birth && life.death) {
    return `${yearInLine(life.birth)} – ${yearInLine(life.death)}`;
  }
  if (life?.birth) {
    return `${words.birth} ${yearInLine(life.birth)}`;
  }
  return life?.death ? `${words.death} ${yearInLine(life.death)}` : null;
}

/**
 * What a person the search found is known by, on one line under the name: their life years, then their parents, as in
 * "born 1961 · child of Daniel Whitfield and Amina Diallo". With neither it says so, but only for a hit that has a
 * life status: a reader who gets none may have what is recorded hidden from them, so the line is null.
 */
export function hitDetails(hit: SearchHit): string | null {
  const names = (hit.parents ?? []).map(relatedName);
  const parents = names.length > 0 ? `child of ${joinedList(names)}` : null;
  const known = joinKnown([hitYears(hit), parents]);
  return known || (hit.lifeStatus ? 'No dates or parents recorded' : null);
}

/**
 * The life years of a search hit, where a baptism stands in for a birth with no date and a burial for a death with no
 * date. Once one stands in, each year carries its own word, as in "baptised 1893 – died 1930".
 */
function hitYears({ life, baptism, burial }: SearchHit): string | null {
  const birth = life?.birth;
  const death = life?.death;
  const baptised = birth ? null : baptism;
  const buried = death ? null : burial;
  if (!baptised && !buried) {
    return lifeYears(life, { birth: 'born', death: 'died' });
  }
  return joinKnown(
    [
      birth ? `born ${yearInLine(birth)}` : baptised ? `baptised ${yearInLine(baptised)}` : null,
      death ? `died ${yearInLine(death)}` : buried ? `buried ${yearInLine(buried)}` : null,
    ],
    ' – ',
  );
}

/** The number of distinct citations a list of citation links cites. */
export function distinctCitations(links: CitationLinkView[]): number {
  return new Set(links.map((l) => l.citationId)).size;
}

/**
 * One of the person's families as the rail lists them: a couple with the children they share, other parents the
 * person has no couple with and their children, or the children whose other parent is not recorded.
 */
export type Family =
  | { kind: 'couple'; couple: CoupleView; children: RelationshipView[] }
  | { kind: 'coParents'; coParents: RelatedPersonView[]; noMarriage: boolean; children: RelationshipView[] }
  | { kind: 'unrecorded'; children: RelationshipView[] };

/**
 * The person's families: each couple in the server's order, with the children whose one other parent is that person,
 * under the latest of the couples the two form; then the children of each other set of co-parents, in the order each
 * set's first child comes; then the children with no other parent recorded. A set of co-parents is marked as having no
 * marriage when the person forms no couple with any of them.
 */
export function families(person: PersonView, children: RelationshipView[]): Family[] {
  const byCoParents = new Map<string, { coParents: RelatedPersonView[]; rows: RelationshipView[] }>();
  for (const row of children) {
    const coParents = [...row.coParents].sort((a, b) => a.personId.localeCompare(b.personId));
    const key = coParents.map((p) => p.personId).join(',');
    const group = byCoParents.get(key) ?? { coParents, rows: [] };
    group.rows.push(row);
    byCoParents.set(key, group);
  }
  const couples = person.couples;
  const latest = new Map(couples.map((couple, index) => [couple.person.personId, index]));
  const coupleFamilies = couples.map((couple, index): Family => {
    const shared = latest.get(couple.person.personId) === index ? byCoParents.get(couple.person.personId) : undefined;
    if (shared) {
      byCoParents.delete(couple.person.personId);
    }
    return { kind: 'couple', couple, children: shared?.rows ?? [] };
  });
  const groups = [...byCoParents.values()];
  return [
    ...coupleFamilies,
    ...groups
      .filter((g) => g.coParents.length > 0)
      .map((g): Family => ({ kind: 'coParents', coParents: g.coParents, noMarriage: !g.coParents.some((p) => latest.has(p.personId)), children: g.rows })),
    ...groups.filter((g) => g.coParents.length === 0).map((g): Family => ({ kind: 'unrecorded', children: g.rows })),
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

/** One fact or relationship a citation supports, with the citation links by which it cites that citation. */
export type CitationSupport =
  | { kind: 'fact'; fact: FactView; links: CitationLinkView[] }
  | { kind: 'relationship'; relationship: RelationshipView; links: CitationLinkView[] };

/** A citation the person's facts and relationships cite, with how it writes the person's name and each one it supports. */
export interface CitationCard extends PersonCitation {
  names: NamedInCitationView[];
  supports: CitationSupport[];
}

/**
 * The citations the person's facts and relationships cite, in the order of `citationsOf`, each with the citations' names that are the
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

/** How many citations the Citations view shows: those the person's facts and relationships cite and those that only name the person. */
export function citationCount(person: PersonView): number {
  return citationsOf(person).length + new Set(namingOnly(person).map((n) => n.citationId)).size;
}

/** The citations that name the person and that none of the person's facts and relationships cite, in the server's order. */
export function namingOnly(person: PersonView): NamedInCitationView[] {
  const cited = new Set([...person.facts, ...person.relationships].flatMap((c) => c.citations).map((l) => l.citationId));
  return person.namedIn.filter((n) => !cited.has(n.citationId));
}

/** What the person is to the other person of a relationship: "Son" of a parent, "Father" of a child. */
export function relationshipKin(person: PersonView, relationship: RelationshipView): string {
  return kinWord(relationship.role === 'parent' ? 'parent' : 'child', person.sex);
}
