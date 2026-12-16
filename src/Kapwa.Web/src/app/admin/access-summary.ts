import { AudienceSettingsView } from '../core/models';
import { NameForm, alsoShows } from './audience-terms';

/** What a masked living person's name shows, for each given name form and then each surname form. */
const nameWords: Record<NameForm, Record<NameForm, string>> = {
  full: {
    full: 'their name as written',
    initial: 'their given name and the initial of their surname',
    hidden: 'their given name',
  },
  initial: {
    full: 'the initial of their given name and their surname',
    initial: 'their initials',
    hidden: 'the initial of their given name',
  },
  hidden: {
    full: "'Living' and their surname",
    initial: "'Living' and the initial of their surname",
    hidden: "'Living'",
  },
};

/** "a", "a and b", "a, b and c". */
function list(items: string[]): string {
  return items.length < 2 ? items.join('') : `${items.slice(0, -1).join(', ')} and ${items[items.length - 1]}`;
}

/** What visitors will see once public access is on, for the dialog that asks to turn it on. */
export function visitorAccessSummary(visitors: AudienceSettingsView): string {
  if (visitors.level === 'visible') {
    return "Anyone with this site's address will see every person in the tree, living people included: their names, dates, places and record images. No sign-in is needed.";
  }
  const living =
    visitors.level === 'hidden'
      ? 'Living people will not show at all.'
      : `Living people will show as ${nameWords[visitors.givenName][visitors.surname]}, ${maskedRest(visitors)}`;
  const files = visitors.sourceFiles ? 'Source files will show.' : 'No source files will show.';
  return `Anyone with this site's address will be able to read the tree without signing in. ${living} ${files}`;
}

function maskedRest(visitors: AudienceSettingsView): string {
  const shown = alsoShows.filter((box) => visitors[box.key]).map((box) => box.words);
  return shown.length === 0 ? 'and nothing else.' : `with ${list(shown)} and nothing else.`;
}

/** Plain-English summary of what one audience sees for living people, shown alongside the live preview. */
export function audienceAccessSummary(audience: string, settings: AudienceSettingsView): string {
  if (settings.level === 'visible') {
    const files = settings.sourceFiles ? 'Source files will show.' : 'No source files will show.';
    return `${audience} see living people in full: their names, dates, places, photos and notes. ${files}`;
  }
  const living =
    settings.level === 'hidden'
      ? 'Living people will not show at all.'
      : `Living people will show as ${nameWords[settings.givenName][settings.surname]}, ${maskedRest(settings)}`;
  const files = settings.sourceFiles ? 'Source files will show.' : 'No source files will show.';
  return `${audience}: ${living} ${files}`;
}
