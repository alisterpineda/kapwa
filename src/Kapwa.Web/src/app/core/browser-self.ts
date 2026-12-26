import { readPreference, removePreference, writePreference } from './preferences';

// Who in the tree someone signed in with a shared password says they are. Their session has no user to keep it for, so
// this browser does, and it stays after they sign out.
const key = 'kapwa.self';

const guid = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

/** The ID of the person kept in this browser, or null when there is none. */
export function readBrowserSelf(): string | null {
  const id = readPreference(key);
  return id && guid.test(id) ? id : null;
}

/** Keeps who the reader is, or with null that they are nobody. False when the browser did not keep it. */
export function writeBrowserSelf(personId: string | null): boolean {
  if (personId) {
    writePreference(key, personId);
  } else {
    removePreference(key);
  }
  return readBrowserSelf() === personId;
}
