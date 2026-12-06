import { signal } from '@angular/core';

/** Whether a combobox's list is shown and which option is active, with the keys and the focus that change them. */
export class ComboboxList {
  readonly shown = signal(false);
  readonly active = signal(-1);

  constructor(private readonly host: HTMLElement) {}

  /** Moves through the list's `count` options with the arrows, chooses the active one with Enter and closes with Escape. */
  keydown(event: KeyboardEvent, open: boolean, count: number, choose: (index: number) => void): void {
    switch (event.key) {
      case 'ArrowDown':
        event.preventDefault();
        if (!open && count > 0) {
          this.shown.set(true);
        }
        if (count > 0) {
          this.active.update((i) => Math.min(i + 1, count - 1));
        }
        break;
      case 'ArrowUp':
        event.preventDefault();
        this.active.update((i) => Math.max(i - 1, 0));
        break;
      case 'Enter':
        // Enter never reaches the form around the box, which would save it, whether or not a list is open.
        event.preventDefault();
        if (open && this.active() >= 0) {
          choose(this.active());
        }
        break;
      case 'Escape':
        if (open) {
          event.preventDefault();
          this.close();
        }
        break;
    }
  }

  /** Closes the list when focus leaves the box and its list. */
  focusOut(event: FocusEvent): void {
    if (!this.host.contains(event.relatedTarget as Node | null)) {
      this.close();
    }
  }

  close(): void {
    this.shown.set(false);
    this.active.set(-1);
  }
}
