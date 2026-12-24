import { countText } from '../core/counts';
import { AudienceSettingsView } from '../core/models';

/** Said at the end of what asks to turn public access on or to show visitors more. */
export const copiesPersist =
  'Search engines and archives may copy what visitors can read, and their copies stay after you change these settings.';

/** Says how many open privacy issues there are, which may show living people to visitors. */
export function privacyIssuesWarning(openPrivacy: number): string {
  return `${countText(openPrivacy, 'open privacy issue')} may show living people.`;
}

/** Said when saving shows visitors memos that Issues has not looked at for living people. */
export const memosNotListed =
  'Issues lists memos about living people only after you save. To check them first, save this with public access off.';

/** Whether Issues lists memos about living people: only while one of the audiences sees them masked and reads memos. */
export function issuesListMemos(...audiences: AudienceSettingsView[]): boolean {
  return audiences.some((audience) => audience.level === 'masked' && audience.memos);
}

/**
 * What visitors will see once public access is on, for a dialog that asks before showing it to them. Warns of the open
 * privacy issues when it is given any, and that Issues does not list memos yet when `memosUnlisted` says so.
 */
export function visitorAccessSummary(visitors: AudienceSettingsView, openPrivacy = 0, memosUnlisted = false): string {
  const ending = openPrivacy > 0 ? `${privacyIssuesWarning(openPrivacy)} ${copiesPersist}` : copiesPersist;
  const shown = visitors.memos ? 'Memos will show unless they are private.' : 'No memos will show.';
  const memos = memosUnlisted ? `${shown} ${memosNotListed}` : shown;
  if (visitors.level === 'visible') {
    return `Anyone with this site's address will see every person in the tree, living people included: their names, dates, places and record images. No sign-in is needed. ${memos} ${ending}`;
  }
  const living =
    "Living people will show as 'Living' and their surname, with their sex and family ties. Citations about them show unless they are private.";
  const files = visitors.sourceFiles ? 'Source files will show.' : 'No source files will show.';
  return `Anyone with this site's address will be able to read the tree without signing in. ${living} ${files} ${memos} ${ending}`;
}

/** What visitors can read that an admin's change can widen: their settings and the recent-deaths number. */
export interface VisitorExposure {
  visitors: AudienceSettingsView;
  recentDeathYears: number | null;
}

/** Whether the change shows visitors more than the saved settings do, which is what asks for confirmation. */
export function showsVisitorsMore(saved: VisitorExposure, next: VisitorExposure): boolean {
  const before = saved.visitors;
  const after = next.visitors;
  if (before.level !== 'visible' && after.level === 'visible') {
    return true;
  }
  if (after.sourceFiles && !before.sourceFiles) {
    return true;
  }
  if (after.memos && !before.memos) {
    return true;
  }
  if (before.level !== 'visible' && after.level !== 'visible' && saved.recentDeathYears !== null) {
    return next.recentDeathYears === null || next.recentDeathYears < saved.recentDeathYears;
  }
  return false;
}
