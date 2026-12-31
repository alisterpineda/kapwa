import { Injectable, inject } from '@angular/core';
import { AppUpdate, updatedMessage } from './app-update';
import { Toasts } from './toasts';

/**
 * Says that a page, a dialog or the home page's layout editor could not be opened because its code could not be loaded. That code is loaded when it is
 * first opened, and a newer build no longer has the files the running one names, so this looks for an update first and
 * says to reload when there is one. Some browsers do not ask again for a file that has failed until the page is
 * reloaded, so trying again is never the only advice.
 */
@Injectable({ providedIn: 'root' })
export class OpenFailures {
  private readonly update = inject(AppUpdate);
  private readonly toasts = inject(Toasts);

  async tell(what: 'page' | 'dialog' | 'layout editor'): Promise<void> {
    await this.update.check();
    this.toasts.error(
      `Could not open the ${what}`,
      this.update.available() ? updatedMessage : 'Try again, or reload the page if it still does not open.',
    );
  }
}
