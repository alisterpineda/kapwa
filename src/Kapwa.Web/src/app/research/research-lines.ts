import { formatDate } from '../core/dates';
import { label } from '../core/labels';
import { ResearchNoteCitationView, ResearchNoteView } from '../core/models';
import { joinKnown } from '../persons/person-lines';

/** A research note's state and date on one line, for what it has. */
export function noteMeta(note: { state: string | null; date: string | null }): string {
  return joinKnown([label(note.state), note.date ? formatDate(note.date) : null]);
}

/** What a citation a note numbers is called: its source's title, then where in the source it is. */
export function citationName(citation: ResearchNoteCitationView): string {
  return joinKnown([citation.untrusted.sourceTitle, citation.untrusted.locator], ', ');
}

/** A note's citations in number order, whatever order they arrive in. */
export function citationsByNumber(note: ResearchNoteView | null | undefined): ResearchNoteCitationView[] {
  return [...(note?.citations ?? [])].sort((a, b) => a.number - b.number);
}
