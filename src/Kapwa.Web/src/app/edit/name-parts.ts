export interface PartText {
  type: string;
  value: string;
}

/**
 * Words that open a surname of several words however they are capitalised, as in "dela Cruz", "Van Dyke" or "bin Ahmad".
 * They only steer what is suggested; the user decides.
 */
const surnameOpeners = new Set(
  'af al ap av bat ben bin bint binti da das de degli del dela della den der des di do dos du el ibn la las le los san santa st st. ten ter van vom von zu zum zur'.split(' '),
);

/** Words that join two surnames, as in "Cruz y Santos". */
const surnameJoiners = new Set(['y', 'e', 'i']);

/** Words after a surname that are not part of it. */
const nameSuffixes = /^(jr|sr|ii|iii|iv)\.?$/i;

const wordsOf = (text: string): string[] => text.trim().split(/\s+/).filter((word) => word !== '');

/**
 * The given names and surname a full name most likely holds, taking the surname to come last, or null when there is no
 * telling: a single word, or a name with punctuation or digits that say it is not written that plainly.
 */
export function suggestedSplit(name: string): { given: string; surname: string } | null {
  if (/[,()[\]"“”/\d]/.test(name)) {
    return null;
  }
  const words = wordsOf(name);
  while (words.length > 1 && nameSuffixes.test(words[words.length - 1])) {
    words.pop();
  }
  let start = words.length - 1;
  const opens = (index: number) => index > 0 && surnameOpeners.has(words[index].toLowerCase());
  while (opens(start - 1)) {
    start--;
  }
  if (start > 2 && surnameJoiners.has(words[start - 1].toLowerCase())) {
    start -= 2;
    while (opens(start - 1)) {
      start--;
    }
  }
  return start > 0 ? { given: words.slice(0, start).join(' '), surname: words.slice(start).join(' ') } : null;
}

/** The words of a text as they are compared: in lower case, without the punctuation around them, as in "Cruz," or "“Jun”". */
const comparableWords = (text: string): string[] =>
  wordsOf(text)
    .map((word) => word.toLowerCase().replace(/^[^\p{L}\p{M}\p{N}]+|[^\p{L}\p{M}\p{N}]+$/gu, ''))
    .filter((word) => word !== '');

/** The parts in the order the name writes them; a part the name does not write keeps its place in the list. */
export function inWrittenOrder(name: string, parts: PartText[]): PartText[] {
  const words: (string | null)[] = comparableWords(name);
  const places = parts.map((part) => {
    const sought = comparableWords(part.value);
    const at = sought.length === 0 ? -1 : words.findIndex((_, index) => sought.every((word, offset) => words[index + offset] === word));
    if (at >= 0) {
      // A word the name writes once is not found again for another part.
      words.fill(null, at, at + sought.length);
    }
    return { part, at };
  });
  const written = places.filter(({ at }) => at >= 0).sort((a, b) => a.at - b.at);
  return places.map((place) => (place.at < 0 ? place : written.shift()!).part);
}
