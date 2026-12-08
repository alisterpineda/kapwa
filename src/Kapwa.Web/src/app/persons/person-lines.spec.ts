import { CitationLocatorView, DateView } from '../core/models';
import { chipName, chipText, longLocator } from './person-lines';

function date(normalized: string): DateView {
  return { normalized, sortDate: normalized, qualifier: 'exact', calendar: 'gregorian' };
}

function locator(where: string | null | undefined): CitationLocatorView {
  return {
    folioSide: null,
    untrusted: { book: null, folio: null, entryNumber: null, film: null, imageNumber: null, url: null, locator: where },
  };
}

describe('person lines', () => {
  it('writes a chip as event, year and the place in the source', () => {
    const place = locator('f. 84, no. 461');
    expect(chipText(date('1917-03-02'), place, 'baptism')).toBe('Baptism 1917 · f. 84, no. 461');
    expect(longLocator(place)).toBe('f. 84, no. 461');
    expect(chipText(date('1917-03-02'), place)).toBe('1917 · f. 84, no. 461');
    expect(chipText(null, place)).toBe('f. 84, no. 461');
    expect(chipText(null, locator(null))).toBe('citation');
    expect(chipText(null, null)).toBe('citation');
    expect(chipText(date('1917-03-02'), locator(undefined), 'baptism')).toBe('Baptism 1917 · citation');
    expect(longLocator(locator(null))).toBe('');
  });

  it('names a chip by its text first, then the date, source title and place in the source', () => {
    const place = locator('f. 153, no. 85');
    expect(chipName(date('1914-11-17'), 'Libro m', place, 'marriage')).toBe(
      'Marriage 1914 · f. 153, no. 85, 17 November 1914, Libro m, f. 153, no. 85',
    );
  });
});
