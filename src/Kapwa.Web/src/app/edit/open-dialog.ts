import type { ComponentType } from '@angular/cdk/portal';
import { HlmDialogService } from '@spartan-ng/helm/dialog';
import { Observable } from 'rxjs';
import { writeMessage } from '../core/edit.service';
import { ConfirmContext, ConfirmDialog } from './confirm-dialog';

/** Opens a dialog that saves on its own and closes with `true`, and calls `saved` once it has. */
export function openEditDialog(dialogs: HlmDialogService, component: ComponentType<unknown>, context: object, saved: () => void): void {
  dialogs
    .open<boolean>(component, { contentClass: 'sm:max-w-lg', context })
    .closed$.subscribe((done) => {
      if (done) {
        saved();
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
    .open<boolean>(ConfirmDialog, { contentClass: 'sm:max-w-md', context })
    .closed$.subscribe((confirmed) => {
      if (confirmed) {
        action().subscribe({
          next: done,
          error: (error: unknown) => refused(writeMessage(error)),
        });
      }
    });
}
