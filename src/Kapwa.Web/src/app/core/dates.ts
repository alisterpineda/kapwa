const months = [
  'January', 'February', 'March', 'April', 'May', 'June',
  'July', 'August', 'September', 'October', 'November', 'December',
];

interface Part {
  year: number;
  month: number | null;
  day: number | null;
}

function parseMonth(word: string): number | null {
  const lower = word.toLowerCase();
  for (let i = 0; i < months.length; i++) {
    const name = months[i].toLowerCase();
    if (lower === name || (lower.length === 3 && name.startsWith(lower))) {
      return i + 1;
    }
  }
  return null;
}

function parseYear(word: string): number | null {
  return /^\d{4}$/.test(word) ? Number(word) : null;
}

function parsePart(words: string[]): Part | null {
  if (words.length === 1) {
    const match = /^(\d{4})(?:-(\d{2})(?:-(\d{2}))?)?$/.exec(words[0]);
    if (!match) {
      return null;
    }
    return {
      year: Number(match[1]),
      month: match[2] ? Number(match[2]) : null,
      day: match[3] ? Number(match[3]) : null,
    };
  }
  if (words.length === 2) {
    const month = parseMonth(words[0]);
    const year = parseYear(words[1]);
    return month && year ? { year, month, day: null } : null;
  }
  if (words.length === 3) {
    const month = parseMonth(words[1]);
    const year = parseYear(words[2]);
    return /^\d{1,2}$/.test(words[0]) && month && year ? { year, month, day: Number(words[0]) } : null;
  }
  return null;
}

function validPart(part: Part): boolean {
  if (part.year < 1) {
    return false;
  }
  if (part.month !== null && (part.month < 1 || part.month > 12)) {
    return false;
  }
  if (part.day !== null) {
    const days = new Date(Date.UTC(part.year, part.month ?? 1, 0)).getUTCDate();
    return part.day >= 1 && part.day <= days;
  }
  return true;
}

function writePart(part: Part): string {
  const pieces: string[] = [];
  if (part.day !== null) {
    pieces.push(String(part.day));
  }
  if (part.month !== null) {
    pieces.push(months[part.month - 1]);
  }
  pieces.push(String(part.year));
  return pieces.join(' ');
}

function parseValid(words: string[]): Part | null {
  const part = parsePart(words);
  return part && validPart(part) ? part : null;
}

function startOf(part: Part): number {
  return part.year * 10000 + (part.month ?? 1) * 100 + (part.day ?? 1);
}

// Reads the grammar the server's DateParser accepts and words it at the precision it holds; null when it does not accept the text.
export function readableDate(text: string): string | null {
  const words = text.split(/\s+/).filter((w) => w.length > 0);
  if (words.length === 0) {
    return null;
  }
  const qualifiers: Record<string, string> = {
    abt: 'about',
    about: 'about',
    bef: 'before',
    before: 'before',
    aft: 'after',
    after: 'after',
  };
  const first = words[0].toLowerCase();
  if (first in qualifiers) {
    const part = parseValid(words.slice(1));
    return part ? `${qualifiers[first]} ${writePart(part)}` : null;
  }
  if (first === 'bet' || first === 'between') {
    const and = words.findIndex((w, i) => i > 0 && w.toLowerCase() === 'and');
    if (and < 0) {
      return null;
    }
    const start = parseValid(words.slice(1, and));
    const end = parseValid(words.slice(and + 1));
    return start && end && startOf(end) >= startOf(start) ? `between ${writePart(start)} and ${writePart(end)}` : null;
  }
  const part = parseValid(words);
  return part ? writePart(part) : null;
}

// Whether a single date the server accepts names its day, as "1914-11-17" or "17 Nov 1914" do; false for a qualified or ranged date.
export function hasDay(text: string): boolean {
  const words = text.split(/\s+/).filter((w) => w.length > 0);
  return (parseValid(words)?.day ?? null) !== null;
}

// A date box's text in the box's own spelling, as "about 1880" is written "abt 1880", so two spellings of one date compare equal.
export function dateSpelling(text: string): string {
  const { qualifier, start, end } = decomposeDate(text);
  return composeDate(qualifier, start, end).value;
}

// Words a date the server accepts, and gives any other text back as it is.
export function formatDate(normalized: string): string {
  return readableDate(normalized) ?? normalized;
}

// The date of a time where the reader is, as YYYY-MM-DD. The UTC date can be a day before or after it.
export function localDate(time: Date): string {
  return [String(time.getFullYear()).padStart(4, '0'), ...[time.getMonth() + 1, time.getDate()].map((n) => String(n).padStart(2, '0'))].join('-');
}

// Today's date where the reader is.
export function localToday(): string {
  return localDate(new Date());
}

// The day and month of a full date, as "31 December".
export function dayAndMonth(date: string): string {
  return formatDate(date).replace(/ \d+$/, '');
}

// Makes text comparable the way the server's TextNormalizer does: no accents, lower case, single spaces.
export function normalizeText(text: string): string {
  return text
    .normalize('NFD')
    .replace(/\p{Mn}/gu, '')
    .toLowerCase()
    .replace(/\s+/g, ' ')
    .trim();
}

export function sameText(a: string, b: string): boolean {
  return normalizeText(a) === normalizeText(b);
}

export type DateQualifier = 'exact' | 'about' | 'before' | 'after' | 'between';

export interface DateQualifierOption {
  value: DateQualifier;
  label: string;
  hint: string;
}

export const dateQualifiers: readonly DateQualifierOption[] = [
  { value: 'exact', label: 'Exact', hint: 'Known date' },
  { value: 'about', label: 'About', hint: 'Estimated (~)' },
  { value: 'before', label: 'Before', hint: 'Earlier than (<)' },
  { value: 'after', label: 'After', hint: 'Later than (>)' },
  { value: 'between', label: 'Between', hint: 'Date range (–)' },
];

export type DatePrecision = 'year' | 'month' | 'day';

export interface SmartPart {
  /** Server-accepted form (preserves already-valid server syntax, or normalizes shorthand/US forms). */
  canonical: string;
  /** Human-readable wording, e.g. "17 November 1914", "November 1914", "1914". */
  readable: string;
  precision: DatePrecision;
  sortKey: number;
}

export interface DecomposedDate {
  qualifier: DateQualifier;
  start: string;
  end: string;
}

export interface DateShortcut {
  qualifier: DateQualifier;
  start: string;
  end?: string;
  focusEnd?: boolean;
}

export type DateErrorKind = 'missing-start' | 'missing-end' | 'inverted' | 'ambiguous' | 'invalid';

export interface ComposedDate {
  /** Server-compatible date string (or raw invalid text when incomplete/unreadable). */
  value: string;
  /** Human-readable wording when valid; null otherwise. */
  readable: string | null;
  /** Precision of a single date; null for ranges or invalid input. */
  precision: DatePrecision | null;
  /** Inline message when non-empty and invalid; null when blank or valid. */
  error: string | null;
  /** Machine-readable classification of `error`; null when blank or valid. */
  errorKind: DateErrorKind | null;
}

export const dateFormsMessage = 'Use a date like 1917-10-14, 1917-10, 1917, 14 Oct 1917 or abt 1917.';
const ambiguousNumericHint = "Use a month name (e.g. 5 Jun 1916) or YYYY-MM-DD so day and month aren't ambiguous.";

const ambiguousNumericPattern = /^\d{1,2}[-/.]\d{1,2}[-/.]\d{2,4}$/;
const qualifierKeywords: Record<string, DateQualifier> = {
  abt: 'about',
  about: 'about',
  ca: 'about',
  c: 'about',
  circa: 'about',
  est: 'about',
  bef: 'before',
  before: 'before',
  aft: 'after',
  after: 'after',
  bet: 'between',
  between: 'between',
};
const qualifierPrefixes = [...Object.keys(qualifierKeywords), 'c.'];

function splitBetween(rest: string): { start: string; end: string } {
  const leadingAnd = /^and(?:\s+(.*))?$/i.exec(rest);
  if (leadingAnd) {
    return { start: '', end: (leadingAnd[1] ?? '').trim() };
  }
  const parts = rest.split(/\s+and\s+/i);
  if (parts.length >= 2) {
    return { start: parts[0].trim(), end: parts.slice(1).join(' and ').trim() };
  }
  return { start: rest.trim(), end: '' };
}

function formatCanonicalYear(year: number): string {
  return String(year).padStart(4, '0');
}

function writeCanonicalPart(part: Part): string {
  const pieces: string[] = [];
  if (part.day !== null) {
    pieces.push(String(part.day));
  }
  if (part.month !== null) {
    pieces.push(months[part.month - 1]);
  }
  pieces.push(formatCanonicalYear(part.year));
  return pieces.join(' ');
}

function matchesMonthPrefix(word: string): boolean {
  const clean = cleanMonthWord(word).toLowerCase();
  return clean.length > 0 && months.some((m) => m.toLowerCase().startsWith(clean));
}

function matchesQualifierPrefix(word: string): boolean {
  const lower = word.toLowerCase();
  return lower.length > 0 && qualifierPrefixes.some((q) => q.startsWith(lower));
}

/**
 * Whether `text` looks like a user mid-way through typing a valid date (e.g. "19", "1916-", "Dec", "12 Dec 19"),
 * so the UI can keep the helper line calm instead of flashing a red error on every keystroke.
 */
export function isPlausibleDatePrefix(text: string): boolean {
  const trimmed = text.trim();
  if (trimmed === '') {
    return true;
  }
  if (ambiguousNumericPattern.test(trimmed)) {
    return false;
  }
  // Partial year (1-3 digits) or partial ISO date (YYYY-, YYYY-M, YYYY-MM-, YYYY-MM-D)
  if (/^\d{1,3}$/.test(trimmed)) {
    return true;
  }
  const iso = /^(\d{4})[-/](\d{0,2})(?:[-/](\d{0,2}))?$/.exec(trimmed);
  if (iso) {
    const year = Number(iso[1]);
    if (year < 1) return false;
    if (iso[2]) {
      const month = Number(iso[2]);
      if (month > 12 || (iso[2].length === 2 && month < 1)) return false;
      if (iso[3]) {
        const day = Number(iso[3]);
        if (day > 31) return false;
        if (iso[3].length === 2 && !validPart({ year, month, day })) return false;
      }
    }
    return true;
  }

  const cleaned = trimmed.replace(/,/g, ' ').split(/\s+/).filter((w) => w.length > 0);
  if (cleaned.length === 1) {
    const w = cleaned[0];
    return matchesMonthPrefix(w) || matchesQualifierPrefix(w) || /^\d{1,2}(?:st|nd|rd|th)?$/i.test(w);
  }
  if (cleaned.length === 2) {
    const [a, b] = cleaned;
    // "Dec 19" or "Dec 12"
    if (matchesMonthPrefix(a) && /^\d{1,3}(?:st|nd|rd|th)?$/i.test(b)) {
      return true;
    }
    // "12 Dec"
    if (/^\d{1,2}(?:st|nd|rd|th)?$/i.test(a) && Number(stripOrdinal(a)) <= 31 && matchesMonthPrefix(b)) {
      return true;
    }
    return false;
  }
  if (cleaned.length === 3) {
    const [a, b, c] = cleaned;
    // "12 Dec 19" or "Dec 12 19" (year still being typed)
    if (!/^\d{1,3}$/.test(c)) {
      return false;
    }
    if (/^\d{1,2}(?:st|nd|rd|th)?$/i.test(a) && Number(stripOrdinal(a)) <= 31 && parseMonth(cleanMonthWord(b)) !== null) {
      return true;
    }
    if (parseMonth(cleanMonthWord(a)) !== null && /^\d{1,2}(?:st|nd|rd|th)?$/i.test(b) && Number(stripOrdinal(b)) <= 31) {
      return true;
    }
  }
  return false;
}

function precisionOf(part: Part): DatePrecision {
  if (part.day !== null) return 'day';
  if (part.month !== null) return 'month';
  return 'year';
}

function stripOrdinal(word: string): string {
  return /^(\d{1,2})(?:st|nd|rd|th)$/i.exec(word)?.[1] ?? word;
}

function cleanMonthWord(word: string): string {
  return word.replace(/[.,]+$/, '');
}

/**
 * Parses a single date part (no qualifier), accepting everything the server accepts plus common human forms
 * such as "Dec 12, 1916", "12th Dec. 1916", "1916-5-3", or "1916/05/03".
 */
export function parseSmartPart(text: string): SmartPart | null {
  const trimmed = text.trim();
  if (trimmed === '') {
    return null;
  }
  const rawWords = trimmed.split(/\s+/);
  const direct = parseValid(rawWords);
  if (direct) {
    return {
      canonical: rawWords.join(' '),
      readable: writePart(direct),
      precision: precisionOf(direct),
      sortKey: startOf(direct),
    };
  }

  // Relaxed numeric: YYYY-M, YYYY-M-D, YYYY/MM, YYYY/MM/DD
  if (rawWords.length === 1) {
    const num = /^(\d{4})[-/](\d{1,2})(?:[-/](\d{1,2}))?$/.exec(rawWords[0]);
    if (num) {
      const part: Part = {
        year: Number(num[1]),
        month: Number(num[2]),
        day: num[3] ? Number(num[3]) : null,
      };
      if (validPart(part)) {
        const mm = String(part.month).padStart(2, '0');
        const dd = part.day !== null ? `-${String(part.day).padStart(2, '0')}` : '';
        return {
          canonical: `${formatCanonicalYear(part.year)}-${mm}${dd}`,
          readable: writePart(part),
          precision: precisionOf(part),
          sortKey: startOf(part),
        };
      }
    }
    return null;
  }

  // Relaxed month/day/year with commas, trailing periods, ordinals, or US "Mon D, YYYY" order.
  const cleaned = trimmed.replace(/,/g, ' ').split(/\s+/).filter((w) => w.length > 0);
  if (cleaned.length === 2) {
    const month = parseMonth(cleanMonthWord(cleaned[0]));
    const year = parseYear(cleaned[1]);
    if (month && year) {
      const part: Part = { year, month, day: null };
      if (validPart(part)) {
        return {
          canonical: writeCanonicalPart(part),
          readable: writePart(part),
          precision: 'month',
          sortKey: startOf(part),
        };
      }
    }
    return null;
  }

  if (cleaned.length === 3) {
    // D Mon YYYY (with optional ordinal / period)
    const dayFirst = stripOrdinal(cleaned[0]);
    const monthSecond = parseMonth(cleanMonthWord(cleaned[1]));
    const yearThird = parseYear(cleaned[2]);
    if (/^\d{1,2}$/.test(dayFirst) && monthSecond && yearThird) {
      const part: Part = { year: yearThird, month: monthSecond, day: Number(dayFirst) };
      if (validPart(part)) {
        return {
          canonical: writeCanonicalPart(part),
          readable: writePart(part),
          precision: 'day',
          sortKey: startOf(part),
        };
      }
    }

    // US format: Mon D, YYYY
    const monthFirst = parseMonth(cleanMonthWord(cleaned[0]));
    const daySecond = stripOrdinal(cleaned[1]);
    if (monthFirst && /^\d{1,2}$/.test(daySecond) && yearThird) {
      const part: Part = { year: yearThird, month: monthFirst, day: Number(daySecond) };
      if (validPart(part)) {
        return {
          canonical: writeCanonicalPart(part),
          readable: writePart(part),
          precision: 'day',
          sortKey: startOf(part),
        };
      }
    }
  }

  return null;
}

/** Splits a stored or typed date string into its qualifier and start/end text. */
export function decomposeDate(raw: string): DecomposedDate {
  const trimmed = raw.trim();
  if (trimmed === '') {
    return { qualifier: 'exact', start: '', end: '' };
  }
  const qual = /^(abt|about|bef|before|aft|after|bet|between)(?:\s+(.*))?$/i.exec(trimmed);
  if (!qual) {
    return { qualifier: 'exact', start: trimmed, end: '' };
  }
  const qualifier = qualifierKeywords[qual[1].toLowerCase()];
  const rest = (qual[2] ?? '').trim();
  if (qualifier === 'between') {
    const { start, end } = splitBetween(rest);
    return { qualifier, start, end };
  }
  return { qualifier, start: rest, end: '' };
}

/**
 * Detects inline qualifier prefixes (like "abt ", "~", "c. ", "circa ", "<", ">", "bet ") or range separators
 * (like "1915-1918", "Dec 1915–Oct 1918", "1915 to 1918") as the user types or pastes.
 */
export function detectDateShortcut(text: string, currentQualifier: DateQualifier, currentEnd = ''): DateShortcut | null {
  // Leading symbol shortcuts (~, <, >)
  const sym = /^\s*([~<>])\s*(.*)$/.exec(text);
  if (sym) {
    const qualifier: DateQualifier = sym[1] === '~' ? 'about' : sym[1] === '<' ? 'before' : 'after';
    return { qualifier, start: sym[2] };
  }

  // Leading keyword shortcuts followed by whitespace
  const kw = /^\s*(abt\.?|about|ca\.?|c\.|circa|est\.?|bef\.?|before|aft\.?|after|bet\.?|between)\s+(.*)$/i.exec(text);
  if (kw) {
    const qualifier = qualifierKeywords[kw[1].toLowerCase().replace(/\.$/, '')];
    const rest = kw[2];
    if (qualifier === 'between') {
      const { start, end } = splitBetween(rest);
      return end !== '' || /^and\b/i.test(rest.trim()) ? { qualifier, start, end } : { qualifier, start: rest };
    }
    return { qualifier, start: rest };
  }

  if (currentQualifier === 'between' && currentEnd.trim() !== '') {
    return null;
  }

  // Range via en-dash or em-dash (e.g. "December 1915–October 1918" or "1915–1918")
  const dashIdx = text.search(/[–—]/);
  if (dashIdx > 0) {
    const left = text.slice(0, dashIdx).trim();
    const right = text.slice(dashIdx + 1).trim();
    if (parseSmartPart(left) !== null) {
      return { qualifier: 'between', start: left, end: right, focusEnd: right === '' };
    }
  }

  // Range via YYYY-YYYY (distinct from YYYY-MM or YYYY-MM-DD)
  const yearRange = /^\s*(\d{4})\s*-\s*(\d{4})\s*$/.exec(text);
  if (yearRange) {
    return { qualifier: 'between', start: yearRange[1], end: yearRange[2] };
  }

  // Range via " to " or " - " when left side is a complete date
  const sep = /^(.+?)(?:\s+to\s+|\s+-\s+)(.*)$/i.exec(text);
  if (sep) {
    const left = sep[1].trim();
    const right = sep[2].trim();
    if (parseSmartPart(left) !== null) {
      return { qualifier: 'between', start: left, end: right, focusEnd: right === '' };
    }
  }

  return null;
}

const qualifierPrefix: Record<Exclude<DateQualifier, 'between'>, string> = {
  exact: '',
  about: 'abt ',
  before: 'bef ',
  after: 'aft ',
};

const qualifierWord: Record<Exclude<DateQualifier, 'between'>, string> = {
  exact: '',
  about: 'about ',
  before: 'before ',
  after: 'after ',
};

/** Combines qualifier + start/end input into a server-ready date string and live preview metadata. */
export function composeDate(qualifier: DateQualifier, startRaw: string, endRaw: string): ComposedDate {
  const start = startRaw.trim();
  const end = endRaw.trim();

  if (qualifier === 'between') {
    if (start === '' && end === '') {
      return { value: '', readable: null, precision: null, error: null, errorKind: null };
    }
    if (start === '') {
      return { value: `bet  and ${end}`, readable: null, precision: null, error: 'Enter a start date.', errorKind: 'missing-start' };
    }
    if (end === '') {
      return { value: `bet ${start}`, readable: null, precision: null, error: 'Enter an end date.', errorKind: 'missing-end' };
    }
    const startPart = parseSmartPart(start);
    const endPart = parseSmartPart(end);
    if (!startPart || !endPart) {
      const ambiguous = (!startPart && ambiguousNumericPattern.test(start)) || (!endPart && ambiguousNumericPattern.test(end));
      return {
        value: `bet ${start} and ${end}`,
        readable: null,
        precision: null,
        error: ambiguous ? ambiguousNumericHint : dateFormsMessage,
        errorKind: ambiguous ? 'ambiguous' : 'invalid',
      };
    }
    if (endPart.sortKey < startPart.sortKey) {
      return {
        value: `bet ${startPart.canonical} and ${endPart.canonical}`,
        readable: null,
        precision: null,
        error: 'End date must be on or after the start date.',
        errorKind: 'inverted',
      };
    }
    return {
      value: `bet ${startPart.canonical} and ${endPart.canonical}`,
      readable: `between ${startPart.readable} and ${endPart.readable}`,
      precision: null,
      error: null,
      errorKind: null,
    };
  }

  if (start === '') {
    return { value: '', readable: null, precision: null, error: null, errorKind: null };
  }

  const part = parseSmartPart(start);
  const prefix = qualifierPrefix[qualifier];
  if (!part) {
    const ambiguous = ambiguousNumericPattern.test(start);
    return {
      value: `${prefix}${start}`,
      readable: null,
      precision: null,
      error: ambiguous ? ambiguousNumericHint : dateFormsMessage,
      errorKind: ambiguous ? 'ambiguous' : 'invalid',
    };
  }

  return {
    value: `${prefix}${part.canonical}`,
    readable: `${qualifierWord[qualifier]}${part.readable}`,
    precision: part.precision,
    error: null,
    errorKind: null,
  };
}
