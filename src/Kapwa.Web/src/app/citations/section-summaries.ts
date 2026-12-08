import { readableDate } from '../core/dates';
import { CitationForm, FactLine, NameRow } from './citation-form';

/** The parts of the citation screen's form, each a section that folds away under a heading that sums it up. */
export type Section = 'where' | 'names' | 'facts' | 'relationships';

export const sections: readonly Section[] = ['where', 'names', 'facts', 'relationships'];

/** The section a key of `problems` belongs to. */
export function sectionOf(problemKey: string): Section {
  if (problemKey.startsWith('name:')) {
    return 'names';
  }
  if (problemKey.startsWith('fact:')) {
    return 'facts';
  }
  if (problemKey.startsWith('family:')) {
    return 'relationships';
  }
  return 'where';
}

/** The sections that hold at least one of these problems. */
export function sectionsWith(problemKeys: string[]): Set<Section> {
  return new Set(problemKeys.map(sectionOf));
}

function counted(count: number, one: string, many: string): string {
  return `${count} ${count === 1 ? one : many}`;
}

/**
 * Where the citation is, in one line: for a new citation its source first, then the folio and its side,
 * the entry number, the film, the image, the date and the FamilySearch record ID, each one it has.
 */
export function whereSummary(form: CitationForm, withSource: boolean): string {
  const l = form.locator;
  const text = (value: string) => value.trim();
  const date = text(l.date) === '' ? text(l.dateAsWritten) : (readableDate(text(l.date)) ?? text(l.date));
  const folio = text(l.folio) === '' ? '' : [`Folio ${text(l.folio)}`, l.folioSide].filter(Boolean).join(' ');
  const parts = [
    withSource ? text(form.source.title) : '',
    folio,
    text(l.entryNumber) && `Entry ${text(l.entryNumber)}`,
    text(l.film) && `Film ${text(l.film)}`,
    text(l.imageNumber) && `Image ${text(l.imageNumber)}`,
    date,
    text(l.recordId) && `FamilySearch ${text(l.recordId)}`,
  ];
  return parts.filter((part) => part !== '').join(' · ');
}

/** How many names the citation writes, and how many of them are linked to no one yet. */
export function nameCounts(rows: NameRow[]): { names: string; unlinked: number } {
  const named = rows.filter((row) => !row.removed && row.nameAsWritten.trim() !== '');
  return { names: counted(named.length, 'name', 'names'), unlinked: named.filter((row) => row.link === 'none').length };
}

/** How many facts the citation states, leaving out the ones removed and the ones whose fact was deleted. */
export function factsSummary(facts: FactLine[]): string {
  return counted(facts.filter((line) => line.deleted === null && line.removal === null).length, 'fact', 'facts');
}

/** How many parent-and-child relationships the citation states: the stored ones kept, and each parent a new line names. */
export function relationshipsSummary(form: CitationForm): string {
  const stored = form.storedRelationships.filter((relationship) => relationship.removal === null).length;
  const added = form.families.reduce((sum, line) => sum + line.parents.filter((parent) => parent !== -1).length, 0);
  return counted(stored + added, 'relationship', 'relationships');
}
