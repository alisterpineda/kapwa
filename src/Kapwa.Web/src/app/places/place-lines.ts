import { countText } from '../core/counts';
import { formatDate } from '../core/dates';
import { CitationLinkView, FactParticipantView, FactView } from '../core/models';
import { compareSortText, firstLinkPerCitation } from '../persons/person-lines';

export { countText };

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
