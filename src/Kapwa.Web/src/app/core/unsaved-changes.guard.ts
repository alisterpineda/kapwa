import { inject } from '@angular/core';
import { CanDeactivateFn } from '@angular/router';
import { HlmDialogService } from '@spartan-ng/helm/dialog';
import { confirm } from '../edit/open-dialog';
import { SessionService } from './session.service';

/** A page that can hold unsaved edits and should warn before navigating away. */
export interface HasUnsavedChanges {
  hasUnsavedChanges(): boolean;
}

/** Asks for confirmation before leaving a route whose component reports unsaved changes. */
export const unsavedChangesGuard: CanDeactivateFn<HasUnsavedChanges> = (component, _currentRoute, _currentState, nextState) => {
  if (!component.hasUnsavedChanges() || inject(SessionService).user() === null || nextState?.url === '/signed-out') {
    return true;
  }
  return confirm(inject(HlmDialogService), {
    title: 'Leave without saving?',
    text: 'You have unsaved changes on this page. Leaving will discard them.',
    confirmLabel: 'Leave',
  });
};
