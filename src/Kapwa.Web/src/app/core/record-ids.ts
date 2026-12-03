import { Injectable, signal } from '@angular/core';
import { readPreference, writePreference } from './preferences';

/** Where the choice is kept in the browser, and what it holds while record IDs are shown. */
export const recordIdsKey = 'kapwa.recordIds';
export const recordIdsShown = '1';

/**
 * Whether pages show each record's type and ID, to paste into the modelling-error log. They are hidden until the user
 * asks for them in the account menu, and the choice is kept in this browser.
 */
@Injectable({ providedIn: 'root' })
export class RecordIds {
  private readonly chosen = signal(readPreference(recordIdsKey) === recordIdsShown);

  readonly shown = this.chosen.asReadonly();

  toggle(): void {
    const shown = !this.chosen();
    this.chosen.set(shown);
    writePreference(recordIdsKey, shown ? recordIdsShown : '0');
  }
}
