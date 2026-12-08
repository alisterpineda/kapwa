import { CitationListItem } from './models';

/** Where a citation is in its source, in the words of the record: "f. 84, no. 461", or null when it has none. */
export function citationLocator(citation: CitationListItem): string | null {
  return citation.untrusted.locator?.trim() || null;
}
