import { formatDate, readableDate, sameText } from './dates';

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
});
