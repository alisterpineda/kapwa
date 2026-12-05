import { Injectable } from '@angular/core';
import { onOffPreference, preferenceOn } from './preferences';

/** Where the choice is kept in the browser, and what it holds while record IDs are shown. */
export const recordIdsKey = 'kapwa.recordIds';
export const recordIdsShown = preferenceOn;

/**
 * Whether pages show each record's type and ID, to paste into the modelling-error log. They are hidden until the user
 * asks for them in the account menu, and the choice is kept in this browser.
 */
@Injectable({ providedIn: 'root' })
export class RecordIds {
  private readonly choice = onOffPreference(recordIdsKey, false);

  readonly shown = this.choice.on;

  toggle(): void {
    this.choice.toggle();
  }
}
