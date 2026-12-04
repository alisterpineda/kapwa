import { CitationListItem } from './models';

/** Where a citation is in its source. */
export interface Locator {
  book: string | null;
  folio: string | null;
  folioSide: string | null;
  entryNumber: string | null;
  film: string | null;
  imageNumber: string | null;
}

/** The locator fields that have a value, each with its label, in the order they are shown. The folio carries its side. */
export function locatorParts(locator: Locator): { label: string; value: string }[] {
  const folio = locator.folio ? (locator.folioSide ? `${locator.folio} (${locator.folioSide})` : locator.folio) : null;
  const rows: [string, string | null][] = [
    ['Book', locator.book],
    ['Folio', folio],
    ['Entry', locator.entryNumber],
    ['Film', locator.film],
    ['Image', locator.imageNumber],
  ];
  return rows.filter((row): row is [string, string] => !!row[1]).map(([label, value]) => ({ label, value }));
}

/** Where a citation is in its source, on one line: "folio 88 (recto) · entry 45 · image 212". */
export function citationLocator(citation: CitationListItem): string {
  return locatorParts({ ...citation.untrusted, folioSide: citation.folioSide })
    .map((part) => `${part.label.toLowerCase()} ${part.value}`)
    .join(' · ');
}
