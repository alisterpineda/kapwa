import { CitationLinkView } from '../core/models';
import { distinctCitations } from '../persons/person-lines';
import { ConfirmContext } from './confirm-dialog';

/**
 * How many citations support what a fact or relationship dialog edits, going by the citation links it was opened with,
 * where one citation can be linked twice.
 */
export function supportingCitations(context: { citations?: CitationLinkView[] }): number {
  return distinctCitations(context.citations ?? []);
}

/** What a fact or relationship dialog says about who else sees what it changes. */
export function sharedText(kind: 'fact' | 'relationship', citations: number): string {
  const reach =
    citations > 1
      ? `${citations} citations support it, and changes show under each of them.`
      : 'Changes show everywhere it appears.';
  return `This ${kind} belongs to the tree. ${reach}`;
}

/** What the user confirms before a fact or relationship is deleted. */
export function deletePrompt(kind: 'fact' | 'relationship', citations: number): ConfirmContext {
  const effect =
    citations > 1 ? `${citations} citations support it, and it is deleted for all of them.` : 'Its citation links are deleted with it.';
  return { title: `Delete ${kind}`, text: `Delete this ${kind}? ${effect}`, confirmLabel: 'Delete' };
}
