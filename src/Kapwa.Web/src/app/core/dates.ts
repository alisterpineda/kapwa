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

// Words a date the server accepts, and gives any other text back as it is.
export function formatDate(normalized: string): string {
  return readableDate(normalized) ?? normalized;
}

// Makes text comparable the way the server's TextNormalizer does: no accents, lower case, single spaces.
function normalizeText(text: string): string {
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
