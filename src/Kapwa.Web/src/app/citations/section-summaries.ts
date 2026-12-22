import { readableDate } from '../core/dates';
import { CitationForm, tabOfTextProblem } from './citation-form';

/** The parts of the citation screen's form, each a section that folds away under a heading that sums it up. */
export type Section = 'where';

export const sections: readonly Section[] = ['where'];

/** The section a key of `problems` belongs to, or null for a name, a fact, a relationship or a text, which are under none. */
export function sectionOf(problemKey: string): Section | null {
  if (problemKey.startsWith('name:') || problemKey.startsWith('fact:') || problemKey.startsWith('family:') || isTextProblem(problemKey)) {
    return null;
  }
  return 'where';
}

/** Whether a key of `problems` is about the transcription or a translation, which sit in the record pane and belong to no section. */
export function isTextProblem(problemKey: string): boolean {
  return tabOfTextProblem(problemKey) !== null;
}

/** The sections that hold at least one of these problems. */
export function sectionsWith(problemKeys: string[]): Set<Section> {
  return new Set(problemKeys.map(sectionOf).filter((section): section is Section => section !== null));
}

export function counted(count: number, one: string, many: string): string {
  return `${count} ${count === 1 ? one : many}`;
}

/**
 * Where the citation is, in one line: for a new citation its source first, then where in the source, the record date and
 * the names of its repositories, each one it has.
 */
export function whereSummary(form: CitationForm, withSource: boolean): string {
  const l = form.locator;
  const text = (value: string) => value.trim();
  const date = text(l.date) === '' ? '' : (readableDate(text(l.date)) ?? text(l.date));
  const parts = [withSource ? text(form.source.title) : '', text(l.locator), date, ...l.repositories.map((row) => text(row.repositoryName))];
  return parts.filter((part) => part !== '').join(' · ');
}
