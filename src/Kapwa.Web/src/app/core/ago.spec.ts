import { agoText } from './ago';

/** A time where the reader is, as the server and the browser keep it. */
const at = (year: number, month: number, day: number, hour: number, minute: number, second = 0) =>
  new Date(year, month, day, hour, minute, second).toISOString();

describe('agoText', () => {
  it('words how long ago something was, by the reader’s own clock', () => {
    const evening = new Date(2026, 11, 31, 20, 0, 0);
    const cases: [string, string][] = [
      [at(2026, 11, 31, 20, 0, 0), 'Just now'],
      [at(2026, 11, 31, 19, 59, 1), 'Just now'],
      // A clock a little ahead of this one.
      [at(2026, 11, 31, 20, 0, 5), 'Just now'],
      [at(2026, 11, 31, 19, 59, 0), '1 minute ago'],
      [at(2026, 11, 31, 19, 55, 0), '5 minutes ago'],
      [at(2026, 11, 31, 19, 0, 1), '59 minutes ago'],
      [at(2026, 11, 31, 19, 0, 0), '1 hour ago'],
      [at(2026, 11, 31, 17, 0, 0), '3 hours ago'],
      // The same date, however long ago.
      [at(2026, 11, 31, 0, 0, 0), '20 hours ago'],
      [at(2026, 11, 30, 23, 59, 59), 'Yesterday'],
      [at(2026, 11, 30, 0, 0, 0), 'Yesterday'],
      [at(2026, 11, 29, 23, 59, 59), '29 December'],
      [at(2026, 0, 1, 0, 0, 0), '1 January'],
      [at(2025, 11, 31, 23, 59, 59), '31 December 2025'],
    ];
    expect(cases.map(([iso]) => agoText(iso, evening))).toEqual(cases.map(([, words]) => words));

    const pastMidnight = new Date(2026, 11, 31, 0, 30, 0);
    expect(agoText(at(2026, 11, 30, 23, 30), pastMidnight)).toBe('1 hour ago');
    expect(agoText(at(2026, 11, 30, 12, 31), pastMidnight)).toBe('11 hours ago');
    expect(agoText(at(2026, 11, 30, 12, 30), pastMidnight)).toBe('Yesterday');
    expect(agoText(at(2026, 11, 30, 10, 0), pastMidnight)).toBe('Yesterday');
    expect(agoText(at(2025, 11, 31, 10, 0), new Date(2026, 0, 1, 0, 30))).toBe('Yesterday');
  });
});
