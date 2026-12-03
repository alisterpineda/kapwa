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
