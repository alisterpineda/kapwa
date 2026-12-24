import { CitationLocatorView, DateView } from '../core/models';
import { chipName, chipParts, longLocator } from './person-lines';

function date(normalized: string): DateView {
  return { normalized, sortDate: normalized, qualifier: 'exact', calendar: 'gregorian' };
}

function locator(where: string | null): CitationLocatorView {
  return {
    untrusted: { locator: where },
    repositories: [],
  };
}

describe('person lines', () => {
  it('splits a chip into its year, its source title and the place in the source, each left out when missing', () => {
    const recorded = date('1917-03-02');
    const place = locator('f. 84, no. 461');
    expect(chipParts(recorded, 'Libro b', place)).toEqual({ year: '1917', title: 'Libro b', where: 'f. 84, no. 461' });
    expect(longLocator(place)).toBe('f. 84, no. 461');
    expect(chipParts(null, 'Libro b', place)).toEqual({ year: null, title: 'Libro b', where: 'f. 84, no. 461' });
    expect(chipParts(recorded, null, place)).toEqual({ year: '1917', title: null, where: 'f. 84, no. 461' });
    expect(chipParts(recorded, 'Libro b', locator(null))).toEqual({ year: '1917', title: 'Libro b', where: null });
    expect(chipParts(recorded, '  ', locator(' '))).toEqual({ year: '1917', title: null, where: 'citation' });
    expect(chipParts(null, null, null)).toEqual({ year: null, title: null, where: 'citation' });
    expect(longLocator(locator(null))).toBe('');
  });

  it('names a chip by the words it shows, then the record date in words', () => {
    const place = locator('f. 153, no. 85');
    expect(chipName(date('1914-11-17'), 'Libro m', place)).toBe('1914 · Libro m · f. 153, no. 85, 17 November 1914');
    expect(chipName(date('1914-11-17'), null, null)).toBe('1914 · citation, 17 November 1914');
    expect(chipName(null, 'Libro m', null)).toBe('Libro m');
    expect(chipName(null, null, null)).toBe('citation');
  });
});
