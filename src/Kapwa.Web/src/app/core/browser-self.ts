import { Observable } from 'rxjs';
import { keepPreference, readPreference, writePreference } from './preferences';

// Who in the tree someone signed in with a shared password says they are. Their session has no user to keep it for, so
// this browser does, and it stays after they sign out.
const key = 'kapwa.self';
const askedKey = 'kapwa.self-asked';

/** What an ID looks like, for telling one kept in this browser from damage. */
export const guid = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

/** The ID of the person kept in this browser, or null when there is none. */
export function readBrowserSelf(): string | null {
  const id = readPreference(key);
  return id && guid.test(id) ? id : null;
}

/** Keeps who the reader is, or with null that they are nobody. */
export function writeBrowserSelf(personId: string | null): Observable<void> {
  return keepPreference(key, personId, 'your choice');
}

/** Whether the home page's question of who the reader is was closed in this browser. */
export function readBrowserSelfQuestionClosed(): boolean {
  return readPreference(askedKey) !== null;
}

/** Keeps that the question was closed, so that this browser does not ask again. */
export function closeBrowserSelfQuestion(): void {
  writePreference(askedKey, 'closed');
}
