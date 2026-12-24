import { formatDate } from '../core/dates';
import { label } from '../core/labels';
import { MemoCitationView, MemoView } from '../core/models';
import { joinKnown } from '../persons/person-lines';

/** A memo's state and date on one line, for what it has. */
export function memoMeta(memo: { state: string | null; date: string | null }): string {
  return joinKnown([label(memo.state), memo.date ? formatDate(memo.date) : null]);
}

/** What a citation a memo numbers is called: its source's title, then where in the source it is. */
export function citationName(citation: MemoCitationView): string {
  return joinKnown([citation.untrusted.sourceTitle, citation.untrusted.locator], ', ');
}

/** A memo's citations in number order, whatever order they arrive in. */
export function citationsByNumber(memo: MemoView | null | undefined): MemoCitationView[] {
  return [...(memo?.citations ?? [])].sort((a, b) => a.number - b.number);
}
