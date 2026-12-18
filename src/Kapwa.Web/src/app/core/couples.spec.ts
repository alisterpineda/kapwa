import { coupleMarks } from './couples';
import { CoupleMarkView, DateView } from './models';

function mark(type: string, date: string | null, kind: string | null = null): CoupleMarkView {
  const view: DateView | null = date ? { normalized: date, sortDate: date.length === 4 ? `${date}-01-01` : date, qualifier: 'exact', calendar: 'gregorian' } : null;
  return { factId: `${type}-${date}`, type, date: view, untrusted: { kind } };
}

describe('coupleMarks', () => {
  it('writes each mark by type and kind, and full dates or years by form', () => {
    const civil = mark('marriage', '1914-11-17', 'civil');
    expect(coupleMarks([civil], 'full')).toEqual(['m. 17 November 1914 (civil)']);
    expect(coupleMarks([civil], 'year')).toEqual(['m. 1914 (civil)']);
    expect(coupleMarks([mark('marriage', '1915', 'religious'), mark('marriage', '1916', 'customary'), mark('marriage', '1917')], 'full')).toEqual([
      'm. 1915 (religious)',
      'm. 1916 (customary)',
      'm. 1917',
    ]);
    expect(coupleMarks([mark('marriage', '2008', 'civil_union')], 'full')).toEqual(['civil union 2008']);
    expect(coupleMarks([mark('marriage', null, 'civil')], 'full')).toEqual([]);
    expect(coupleMarks([mark('partnership', '1920', 'common law'), mark('partnership', null, 'common law')], 'full')).toEqual(['partner 1920 (common law)']);
    expect(coupleMarks([mark('separation', '1925'), mark('divorce', '1930'), mark('annulment', '1931')], 'full')).toEqual(['sep. 1925', 'div. 1930', 'ann. 1931']);
    expect(coupleMarks([mark('divorce', null)], 'full')).toEqual(['div.']);
  });
});
