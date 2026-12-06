import { CitationLocatorView, DateView } from '../core/models';
import { chipName, chipText } from './person-lines';

function date(normalized: string): DateView {
  return { normalized, sortDate: normalized, qualifier: 'exact', calendar: 'gregorian' };
}

function locator(parts: Partial<CitationLocatorView['untrusted']>): CitationLocatorView {
  return {
    folioSide: null,
    untrusted: { book: null, folio: null, entryNumber: null, film: null, imageNumber: null, url: null, ...parts },
  };
}

describe('person lines', () => {
  it('writes a chip as event, year and entry number, and names it by that text first', () => {
    const marriage = locator({ folio: '153', entryNumber: '85' });
    expect(chipText(date('1914-11-17'), marriage, 'marriage')).toBe('Marriage 1914 · no. 85');
    expect(chipName(date('1914-11-17'), 'Libro m', marriage, 'marriage')).toMatch(
      /^Marriage 1914 · no\. 85, 17 November 1914, /,
    );
    expect(chipText(null, locator({ entryNumber: '461' }), 'baptism')).toBe('Baptism · no. 461');
    expect(chipText(date('1914-11-17'), locator({ folio: '153' }), 'marriage')).toBe('Marriage 1914 · f. 153');
    expect(chipText(date('1914-11-17'), marriage)).toBe('1914 · f. 153, no. 85');
    expect(chipName(date('1914-11-17'), 'Libro m', marriage)).toBe(
      '1914 · f. 153, no. 85, 17 November 1914, Libro m, folio 153, entry 85',
    );
  });
});
