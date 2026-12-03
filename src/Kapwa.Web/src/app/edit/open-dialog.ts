import type { ComponentType } from '@angular/cdk/portal';
import { HlmDialogService } from '@spartan-ng/helm/dialog';
import { Observable } from 'rxjs';
import { writeMessage } from '../core/edit.service';
import { ConfirmContext, ConfirmDialog } from './confirm-dialog';

/** Keeps a dialog inside the window: one taller than the window scrolls, so its buttons can always be reached. */
export const dialogFits = 'max-h-[calc(100dvh-2rem)] overflow-y-auto';

/**
 * Opens a dialog that saves on its own and closes with `true`, or with what it saved, and calls `saved` with that
 * once it has.
 */
export function openEditDialog<T = boolean>(
  dialogs: HlmDialogService,
  component: ComponentType<unknown>,
  context: object,
  saved: (result: T) => void,
): void {
  dialogs
    .open<T>(component, { contentClass: `sm:max-w-lg ${dialogFits}`, context })
    .closed$.subscribe((done) => {
      if (done) {
        saved(done);
      }
    });
}

/**
 * Asks the user to confirm, then runs the write. `done` is called when the server has saved it, and `refused` with the
 * message to show when it has not, since the confirmation is closed by then and cannot show it.
 */
export function confirmThen(
  dialogs: HlmDialogService,
  context: ConfirmContext,
  action: () => Observable<unknown>,
  done: () => void,
  refused: (message: string) => void,
): void {
  dialogs
    .open<boolean>(ConfirmDialog, { contentClass: `sm:max-w-md ${dialogFits}`, context })
    .closed$.subscribe((confirmed) => {
      if (confirmed) {
        action().subscribe({
          next: done,
          error: (error: unknown) => refused(writeMessage(error)),
        });
      }
    });
}
