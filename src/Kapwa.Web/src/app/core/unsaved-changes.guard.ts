import { inject } from '@angular/core';
import { CanDeactivateFn, MaybeAsync } from '@angular/router';
import { of, switchMap } from 'rxjs';
import { OpenEdits, discardQuestion } from '../edit/dialog-changes';
import { Confirmations } from '../edit/confirm-dialog';
import { confirm } from '../edit/open-dialog';
import { SessionService } from './session.service';

/** A page that can hold unsaved edits and should warn before navigating away. */
export interface HasUnsavedChanges {
  hasUnsavedChanges(): boolean;
}

/**
 * Asks before a navigation leaves a page with something unsaved: first about an open dialog with a change, which is
 * discarded on yes, and then about the page's own edits, if it reports any. Every route that shows a component has it,
 * and no other such guard, since two would ask at once and the second question answers the first with no. It refuses
 * unasked while a dialog's save is being sent, and lets through whoever has no user or is going to the signed-out page.
 */
export const unsavedChangesGuard: CanDeactivateFn<Partial<HasUnsavedChanges>> = (component, _currentRoute, _currentState, nextState) => {
  if (inject(SessionService).user() === null || nextState?.url === '/signed-out') {
    return true;
  }
  const openEdits = inject(OpenEdits);
  if (openEdits.saving()) {
    return false;
  }
  const confirmations = inject(Confirmations);
  const leavePage = (): MaybeAsync<boolean> =>
    component.hasUnsavedChanges?.()
      ? confirm(confirmations, {
          title: 'Leave without saving?',
          text: 'You have unsaved changes on this page. Leaving will discard them.',
          confirmLabel: 'Leave',
        })
      : true;
  if (!openEdits.changed()) {
    return leavePage();
  }
  return confirm(confirmations, discardQuestion).pipe(
    switchMap((discard) => {
      if (!discard) {
        return of(false);
      }
      // At once, since the dialogs otherwise stay open and changed when the page asked for redirects or sends the
      // browser to sign in, and would ask again or warn.
      openEdits.discard();
      const leave = leavePage();
      return typeof leave === 'boolean' ? of(leave) : leave;
    }),
  );
};
