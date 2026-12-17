import { Injectable } from '@angular/core';

/**
 * The keyboard the user is likely to have, behind a seam so specs can stand in for it. The app's shortcuts take Cmd or
 * Ctrl, whichever is held; this only chooses which of the two a label shows.
 */
@Injectable({ providedIn: 'root' })
export class Keyboard {
  /** Whether the keyboard has a Command key: a Mac's, or an iPad's, whose Safari says it is a Mac. */
  readonly hasCommandKey = /mac|iphone|ipad|ipod/i.test(platformName());

  /** The modifier a label names: ⌘ with a Command key, Ctrl without. */
  readonly modifier = this.hasCommandKey ? '⌘' : 'Ctrl';

  /** How the shortcut of the modifier and the key is written: ⌘K with a Command key, Ctrl K without. */
  shortcut(key: string): string {
    return this.hasCommandKey ? `⌘${key}` : `Ctrl ${key}`;
  }
}

/**
 * The name the browser gives the operating system. Chromium's `userAgentData` is the current way to ask; Safari and
 * Firefox lack it, and `navigator.platform`, deprecated but kept by every browser, answers for them.
 */
function platformName(): string {
  const data = (navigator as Navigator & { userAgentData?: { platform: string } }).userAgentData;
  return data?.platform || navigator.platform;
}
