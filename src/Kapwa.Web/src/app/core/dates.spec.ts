import { composeDate, decomposeDate, detectDateShortcut, formatDate, isPlausibleDatePrefix, parseSmartPart, readableDate, sameText } from './dates';

describe('dates', () => {
  it('words a normalised date at the precision it holds', () => {
    expect(formatDate('1914-11-17')).toBe('17 November 1914');
    expect(formatDate('1914-11')).toBe('November 1914');
    expect(formatDate('Nov 1914')).toBe('November 1914');
    expect(formatDate('1914')).toBe('1914');
    expect(formatDate('abt 1893')).toBe('about 1893');
    expect(formatDate('bef 1900-02')).toBe('before February 1900');
    expect(formatDate('aft 1900')).toBe('after 1900');
    expect(formatDate('bet 1890 and 5 Mar 1895')).toBe('between 1890 and 5 March 1895');
    expect(formatDate('17 NOV 1914')).toBe('17 November 1914');
    expect(formatDate('ABT november 1891')).toBe('about November 1891');
    expect(formatDate('sometime')).toBe('sometime');
  });

  it('compares text ignoring case, accents and extra spaces', () => {
    expect(sameText('Cura  Párroco ', 'cura parroco')).toBe(true);
    expect(sameText('Fiscal', 'Cura Párroco')).toBe(false);
  });

  it('reads the dates the server accepts and no others', () => {
    for (const text of ['1917-10-14', '1917-10', 'Oct 1917', 'ABT 1890', 'bef 1900', 'aft 14 Oct 1917', 'bet 1880 and 1885', 'between 3 Mar 1880 and 1885-06']) {
      expect(readableDate(text), text).not.toBeNull();
    }
    expect(readableDate('1917-10-14')).toBe('14 October 1917');
    for (const text of ['31 Feb 1900', 'bet 1885 and 1880', '0000', '1917-13', '']) {
      expect(readableDate(text), text).toBeNull();
    }
  });

  it('parses forgiving human date parts into canonical server forms', () => {
    expect(parseSmartPart('1916')).toMatchObject({ canonical: '1916', readable: '1916', precision: 'year' });
    expect(parseSmartPart('Dec 1916')).toMatchObject({ canonical: 'Dec 1916', readable: 'December 1916', precision: 'month' });
    expect(parseSmartPart('1917-10-14')).toMatchObject({ canonical: '1917-10-14', readable: '14 October 1917', precision: 'day' });
    expect(parseSmartPart('Dec 12, 1916')).toMatchObject({ canonical: '12 December 1916', readable: '12 December 1916', precision: 'day' });
    expect(parseSmartPart('12th Dec. 1916')).toMatchObject({ canonical: '12 December 1916', readable: '12 December 1916', precision: 'day' });
    expect(parseSmartPart('1916-5-3')).toMatchObject({ canonical: '1916-05-03', readable: '3 May 1916', precision: 'day' });
    expect(parseSmartPart('1916/5')).toMatchObject({ canonical: '1916-05', readable: 'May 1916', precision: 'month' });
    expect(parseSmartPart('0800-5-3')).toMatchObject({ canonical: '0800-05-03', readable: '3 May 800', precision: 'day' });
    expect(parseSmartPart('Dec 12, 0800')).toMatchObject({ canonical: '12 December 0800', readable: '12 December 800', precision: 'day' });
    expect(readableDate(parseSmartPart('0800-5-3')!.canonical)).toBe('3 May 800');
    expect(readableDate(parseSmartPart('Dec 12, 0800')!.canonical)).toBe('12 December 800');
    expect(parseSmartPart('31 Feb 1900')).toBeNull();
  });

  it('decomposes stored date strings into qualifier and bounds', () => {
    expect(decomposeDate('')).toEqual({ qualifier: 'exact', start: '', end: '' });
    expect(decomposeDate('1914')).toEqual({ qualifier: 'exact', start: '1914', end: '' });
    expect(decomposeDate('abt 1893')).toEqual({ qualifier: 'about', start: '1893', end: '' });
    expect(decomposeDate('bef 1900-02')).toEqual({ qualifier: 'before', start: '1900-02', end: '' });
    expect(decomposeDate('aft 14 Oct 1917')).toEqual({ qualifier: 'after', start: '14 Oct 1917', end: '' });
    expect(decomposeDate('bet 1915-12-01 and 1918-10-31')).toEqual({ qualifier: 'between', start: '1915-12-01', end: '1918-10-31' });
    expect(decomposeDate('bet  and 1918')).toEqual({ qualifier: 'between', start: '', end: '1918' });
  });

  it('detects inline qualifier and range shortcuts without breaking ISO dates', () => {
    expect(detectDateShortcut('~1916', 'exact')).toEqual({ qualifier: 'about', start: '1916' });
    expect(detectDateShortcut('c. 1916', 'exact')).toEqual({ qualifier: 'about', start: '1916' });
    expect(detectDateShortcut('circa 1916', 'exact')).toEqual({ qualifier: 'about', start: '1916' });
    expect(detectDateShortcut('abt Dec 1916', 'exact')).toEqual({ qualifier: 'about', start: 'Dec 1916' });
    expect(detectDateShortcut('< 1900', 'exact')).toEqual({ qualifier: 'before', start: '1900' });
    expect(detectDateShortcut('> 1920', 'exact')).toEqual({ qualifier: 'after', start: '1920' });
    expect(detectDateShortcut('1915-1918', 'exact')).toEqual({ qualifier: 'between', start: '1915', end: '1918' });
    expect(detectDateShortcut('December 1915–October 1918', 'exact')).toEqual({
      qualifier: 'between',
      start: 'December 1915',
      end: 'October 1918',
      focusEnd: false,
    });
    expect(detectDateShortcut('1915-12', 'exact')).toBeNull();
    expect(detectDateShortcut('1915-12-01', 'exact')).toBeNull();
  });

  it('composes canonical strings and live previews for every qualifier', () => {
    expect(composeDate('exact', '1916', '')).toEqual({ value: '1916', readable: '1916', precision: 'year', error: null, errorKind: null });
    expect(composeDate('about', 'Dec 1916', '')).toEqual({
      value: 'abt Dec 1916',
      readable: 'about December 1916',
      precision: 'month',
      error: null,
      errorKind: null,
    });
    expect(composeDate('between', 'Dec 1915', 'Oct 1918')).toEqual({
      value: 'bet Dec 1915 and Oct 1918',
      readable: 'between December 1915 and October 1918',
      precision: null,
      error: null,
      errorKind: null,
    });
    expect(composeDate('between', '1918', '1915')).toMatchObject({
      error: 'End date must be on or after the start date.',
      errorKind: 'inverted',
    });
    expect(composeDate('between', '1915', '')).toMatchObject({
      error: 'Enter an end date.',
      errorKind: 'missing-end',
    });
    expect(composeDate('exact', '05/06/1916', '')).toMatchObject({
      errorKind: 'ambiguous',
    });
    expect(composeDate('exact', '05/06/1916', '').error).toContain("day and month aren't ambiguous");
  });

  it('distinguishes plausible mid-typing prefixes from clearly invalid dates', () => {
    for (const prefix of ['1', '19', '191', '1916-', '1916-1', 'Dec', '12 Dec', '12 Dec 19', 'ab', 'circa']) {
      expect(isPlausibleDatePrefix(prefix), prefix).toBe(true);
    }
    for (const invalid of ['sometime', '31 Feb 1900', '1917-13', '05/06/1916', '1916-02-30', '1900-02-29', '1916-00-01', '1916-01-00', '0000-01']) {
      expect(isPlausibleDatePrefix(invalid), invalid).toBe(false);
    }
  });

  it('splits a pasted range even when Between is already selected and end is empty', () => {
    expect(detectDateShortcut('December 1915–October 1918', 'between', '')).toEqual({
      qualifier: 'between',
      start: 'December 1915',
      end: 'October 1918',
      focusEnd: false,
    });
    expect(detectDateShortcut('December 1915–October 1918', 'between', '1918')).toBeNull();
  });
});
