import { inject } from '@angular/core';
import { AppUpdate, updatedMessage } from './app-update';
import { Toasts } from './toasts';

/**
 * Says that a page could not be opened, for the router to call when a navigation fails. A page's code is loaded when the
 * page is first opened, and a newer build no longer has the files the running one names, so this looks for an update
 * first and says to reload when there is one.
 */
export async function navigationFailed(): Promise<void> {
  const update = inject(AppUpdate);
  const toasts = inject(Toasts);
  await update.check();
  if (update.available()) {
    toasts.error('Could not open the page', updatedMessage);
  } else {
    toasts.error('Could not open the page. Try again.');
  }
}
