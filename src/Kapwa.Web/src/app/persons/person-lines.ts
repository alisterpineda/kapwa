import { formatDate } from '../core/dates';
import { CitationLinkView, CitationLocatorView, DateView, FactView, PersonView, RelatedPersonView } from '../core/models';
import { kinWord, livingInPlaceOfDeath, unnamedPersonName } from '../core/labels';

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
  for (const marriage of person.facts.filter((f) => f.type === 'marriage' && isOwnFact(person, f))) {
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
