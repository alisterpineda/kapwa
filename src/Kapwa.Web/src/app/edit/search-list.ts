import { Injector, Signal, afterNextRender, effect, inject, signal, untracked } from '@angular/core';
import { BrnAutocomplete } from '@spartan-ng/brain/autocomplete';

/**
 * Opens and closes a Spartan autocomplete's list for a search run as the user types. Spartan opens the list at every
 * keystroke and arrow key, before the search has answered; this keeps it closed while `shown` is false, such as under
 * two letters or before the first answer, and opens it when the answer comes. The list stays closed until the user
 * first opens it, by typing or with an arrow key, and again once they close it, by choosing a row, with Escape or by
 * clicking away. The list's template should draw nothing while `shown` is false, so that the moment Spartan holds it open shows
 * nothing.
 */
export class SearchList {
  /** Whether the user has the list closed: so it starts, since text the box is given opens nothing. */
  private readonly dismissed = signal(true);

  constructor(
    autocomplete: Signal<BrnAutocomplete<unknown> | undefined>,
    private readonly shown: Signal<boolean>,
  ) {
    effect(() => {
      const list = autocomplete();
      if (!list) {
        return;
      }
      const wanted = shown() && !this.dismissed();
      if (wanted !== list.isExpanded()) {
        untracked(() => (wanted ? list.open() : list.close()));
      }
    });
  }

  /**
   * Takes the list's state from Spartan. A list closed while it had something to show was closed by the user; a list
   * opened while closed by the user was opened by them again, since this opens it only when it is wanted.
   */
  stateChanged(state: 'open' | 'closed'): void {
    this.dismissed.set(state === 'closed' && untracked(this.shown));
  }
}

/**
 * Highlights the first row of a Spartan autocomplete once `answered` says that its rows are the answer to the text in the
 * box, for Enter to take. Spartan highlights the first row as the text changes, but a search run as the user types answers
 * a moment later. Call it where a component is made.
 */
export function highlightFirstAnswer<T>(autocomplete: Signal<BrnAutocomplete<T> | undefined>, answered: () => boolean): void {
  const injector = inject(Injector);
  effect(() => {
    if (!answered()) {
      return;
    }
    // The rows are highlighted once they are drawn.
    afterNextRender(
      () => {
        const list = autocomplete();
        if (list?.isExpanded()) {
          list.keyManager.setFirstItemActive();
        }
      },
      { injector },
    );
  });
}
