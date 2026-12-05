import { Injectable } from '@angular/core';
import { onOffPreference, preferenceOff } from './preferences';

/** Where the choice is kept in the browser, and what it holds while family events are hidden. */
export const familyEventsKey = 'kapwa.familyEvents';
export const familyEventsHidden = preferenceOff;

/**
 * Whether a person's Life shows the births and deaths of their close family. They are shown until the user turns
 * them off, and the choice is kept in this browser.
 */
@Injectable({ providedIn: 'root' })
export class FamilyEvents {
  private readonly choice = onOffPreference(familyEventsKey, true);

  readonly shown = this.choice.on;

  toggle(): void {
    this.choice.toggle();
  }
}
