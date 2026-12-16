import { formatDate } from '../core/dates';
import { CitationLinkView, FactParticipantView, FactView } from '../core/models';
import { compareSortText, firstLinkPerCitation } from '../persons/person-lines';

/** "1 fact" or "3 facts": the count with its noun, singular when 1. */
export function countText(count: number, singular: string, plural = `${singular}s`): string {
  return `${count} ${count === 1 ? singular : plural}`;
}

/** The counts under a place's name, omitting empty dimensions so sparse places stay quiet. */
export function placeCountsText(facts: number, people: number, citations: number, places: number): string {
  if (facts === 0 && places === 0) {
    return 'No facts or sub-places yet';
  }
  const parts: string[] = [];
  if (facts > 0) {
    parts.push(countText(facts, 'fact'), countText(people, 'person', 'people'), countText(citations, 'citation'));
  }
  if (places > 0) {
    parts.push(countText(places, 'place', 'places') + ' within');
  }
  return parts.join(' · ');
}

/** A child place's counts: "6 facts · 6 people", or "No facts" when empty. */
export function childCountsText(facts: number, people: number): string {
  if (facts === 0) {
    return 'No facts';
  }
  return `${countText(facts, 'fact')} · ${countText(people, 'person', 'people')}`;
}

/** One fact type present at the place, with how many facts have it. */
export interface TypeCount {
  type: string;
  count: number;
}

/** The fact types present, in order of first appearance in the given facts, each with its count. */
export function typeCounts(facts: FactView[]): TypeCount[] {
  const counts = new Map<string, number>();
  for (const fact of facts) {
    counts.set(fact.type, (counts.get(fact.type) ?? 0) + 1);
  }
  return [...counts].map(([type, count]) => ({ type, count }));
}

/**
 * The facts of one type (all when the type is null), by date: ascending or descending on the sort date. A fact with no
 * date stays last in either order, in the order given.
 */
export function visibleFacts(facts: FactView[], type: string | null, ascending: boolean): FactView[] {
  const shown = type === null ? facts : facts.filter((f) => f.type === type);
  const dated = shown.filter((f) => f.date).sort((a, b) => compareSortText(a.date!.sortDate, b.date!.sortDate) * (ascending ? 1 : -1));
  return [...dated, ...shown.filter((f) => !f.date)];
}

/**
 * A fact's date text: its date in words; for a state with no date, "as of" the earliest record date of its links; else
 * null when undated.
 */
export function dateCellText(fact: FactView): string | null {
  if (fact.date) {
    return formatDate(fact.date.normalized);
  }
  if (fact.kind === 'state') {
    const earliest = fact.citations
      .map((c) => c.recordDate)
      .filter((d) => d != null)
      .sort((a, b) => compareSortText(a.sortDate, b.sortDate))[0];
    if (earliest) {
      return `as of ${formatDate(earliest.normalized)}`;
    }
  }
  return null;
}

/** The participants a fact lists under Who: everyone not in the parent role. */
export function whoOf(fact: FactView): FactParticipantView[] {
  return fact.participants.filter((p) => p.role !== 'parent');
}

/** The fact's citations as one link per distinct citation ID, each its first link in the given order. */
export function distinctCitationLinks(fact: FactView): CitationLinkView[] {
  return firstLinkPerCitation(fact.citations);
}
