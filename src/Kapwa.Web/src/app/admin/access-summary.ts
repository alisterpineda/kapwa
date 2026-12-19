import { AudienceSettingsView } from '../core/models';
import { joinedList } from '../core/labels';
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

/** Said at the end of what asks to turn public access on or to show visitors more. */
export const copiesPersist =
  'Search engines and archives may copy what visitors can read, and their copies stay after you change these settings.';

/** What visitors will see once public access is on, for the dialog that asks to turn it on. */
export function visitorAccessSummary(visitors: AudienceSettingsView): string {
  if (visitors.level === 'visible') {
    return `Anyone with this site's address will see every person in the tree, living people included: their names, dates, places and record images. No sign-in is needed. ${copiesPersist}`;
  }
  const living =
    visitors.level === 'hidden'
      ? 'Living people will not show at all.'
      : `Living people will show as ${nameWords[visitors.givenName][visitors.surname]}, ${maskedRest(visitors)}`;
  const files = visitors.sourceFiles ? 'Source files will show.' : 'No source files will show.';
  return `Anyone with this site's address will be able to read the tree without signing in. ${living} ${files} ${copiesPersist}`;
}

function maskedRest(visitors: AudienceSettingsView): string {
  const shown = alsoShows.filter((box) => visitors[box.key]).map((box) => box.words);
  return shown.length === 0 ? 'and nothing else.' : `with ${joinedList(shown)} and nothing else.`;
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

/** What visitors can read that an admin's change can widen: their settings and the recent-deaths number. */
export interface VisitorExposure {
  visitors: AudienceSettingsView;
  recentDeathYears: number | null;
}

const levelRank: Record<AudienceSettingsView['level'], number> = { hidden: 0, masked: 1, visible: 2 };
const nameRank: Record<NameForm, number> = { hidden: 0, initial: 1, full: 2 };

/** Whether the change shows visitors more than the saved settings do, which is what asks for confirmation. */
export function showsVisitorsMore(saved: VisitorExposure, next: VisitorExposure): boolean {
  const before = saved.visitors;
  const after = next.visitors;
  if (levelRank[after.level] > levelRank[before.level]) {
    return true;
  }
  if (after.sourceFiles && !before.sourceFiles) {
    return true;
  }
  if (before.level === 'masked' && after.level === 'masked') {
    if (nameRank[after.givenName] > nameRank[before.givenName] || nameRank[after.surname] > nameRank[before.surname]) {
      return true;
    }
    if (alsoShows.some((box) => after[box.key] && !before[box.key])) {
      return true;
    }
  }
  if (before.level !== 'visible' && after.level !== 'visible' && saved.recentDeathYears !== null) {
    return next.recentDeathYears === null || next.recentDeathYears < saved.recentDeathYears;
  }
  return false;
}
