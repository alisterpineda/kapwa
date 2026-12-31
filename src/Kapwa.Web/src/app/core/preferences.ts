import { Observable, defer, of, throwError } from 'rxjs';

/** A choice kept in this browser, or null when there is none or storage is turned off. */
export function readPreference(key: string): string | null {
  try {
    return window.localStorage.getItem(key);
  } catch {
    return null;
  }
}

/** Keeps a choice in this browser for the next visit. */
export function writePreference(key: string, value: string): void {
  try {
    window.localStorage.setItem(key, value);
  } catch {
    // Storage can be turned off; the choice then lasts until the page is closed.
  }
}

/** Forgets a choice kept in this browser. */
export function removePreference(key: string): void {
  try {
    window.localStorage.removeItem(key);
  } catch {
    // Storage can be turned off; there is then nothing kept to forget.
  }
}

/** Why this browser did not do what was asked, in words for the reader. */
export class BrowserRefusal extends Error {}

/**
 * Keeps a choice that must not be lost, or with null forgets it, and fails when the browser did not. `what` is what the
 * reader calls it, as in "your layout".
 */
export function keepPreference(key: string, value: string | null, what: string): Observable<void> {
  return defer(() => {
    if (value === null) {
      removePreference(key);
    } else {
      writePreference(key, value);
    }
    return readPreference(key) === value
      ? of(undefined)
      : throwError(() => new BrowserRefusal(`This browser did not keep ${what}. Check that it lets this site store data.`));
  });
}
