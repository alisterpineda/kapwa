import { inject } from '@angular/core';
import { OpenFailures } from './open-failures';

/** Says that a page could not be opened, for the router to call when a navigation fails. */
export function navigationFailed(): Promise<void> {
  return inject(OpenFailures).tell('page');
}
