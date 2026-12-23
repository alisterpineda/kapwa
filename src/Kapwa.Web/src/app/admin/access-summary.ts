import { AudienceSettingsView } from '../core/models';

/** Said at the end of what asks to turn public access on or to show visitors more. */
export const copiesPersist =
  'Search engines and archives may copy what visitors can read, and their copies stay after you change these settings.';

/** What visitors will see once public access is on, for the dialog that asks to turn it on. */
export function visitorAccessSummary(visitors: AudienceSettingsView): string {
  if (visitors.level === 'visible') {
    return `Anyone with this site's address will see every person in the tree, living people included: their names, dates, places and record images. No sign-in is needed. ${copiesPersist}`;
  }
  const living =
    "Living people will show as 'Living' and their surname, with their sex and family ties. Citations and research notes about them show unless they are private.";
  const files = visitors.sourceFiles ? 'Source files will show.' : 'No source files will show.';
  return `Anyone with this site's address will be able to read the tree without signing in. ${living} ${files} ${copiesPersist}`;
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
  if (before.level !== 'visible' && after.level !== 'visible' && saved.recentDeathYears !== null) {
    return next.recentDeathYears === null || next.recentDeathYears < saved.recentDeathYears;
  }
  return false;
}
