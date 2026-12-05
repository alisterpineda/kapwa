import { Signal, signal } from '@angular/core';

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

/** What an on or off choice holds in this browser. */
export const preferenceOn = '1';
export const preferenceOff = '0';

/** A choice that is on or off, kept in this browser, and the way to flip it. */
export interface OnOffPreference {
  readonly on: Signal<boolean>;
  toggle(): void;
}

/**
 * An on or off choice kept in this browser under `key`: on when it holds `preferenceOn`, off when it holds
 * `preferenceOff`, and `onByDefault` when it holds anything else or nothing.
 */
export function onOffPreference(key: string, onByDefault: boolean): OnOffPreference {
  const kept = readPreference(key);
  const on = signal(kept === preferenceOn ? true : kept === preferenceOff ? false : onByDefault);
  return {
    on: on.asReadonly(),
    toggle: () => {
      on.update((value) => !value);
      writePreference(key, on() ? preferenceOn : preferenceOff);
    },
  };
}
