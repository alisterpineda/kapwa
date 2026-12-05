import type { ComponentType } from '@angular/cdk/portal';
import { BrnDialogRef } from '@spartan-ng/brain/dialog';
import { HlmDialogService } from '@spartan-ng/helm/dialog';
import { Observable } from 'rxjs';
import { writeMessage } from '../core/edit.service';
import { ConfirmContext, ConfirmDialog } from './confirm-dialog';
import { SaveState } from './save-state';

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
  askToConfirm(dialogs, context, () =>
    action().subscribe({
      next: done,
      error: (error: unknown) => refused(writeMessage(error)),
    }),
  );
}

/**
 * Asks the user to confirm, from inside an edit dialog, then runs the removal as that dialog's write, so its buttons
 * stay disabled while it is sent and a refusal shows in its message. Closes the dialog with `true` once the server has
 * removed the record.
 */
export function confirmRemovalIn(
  dialogs: HlmDialogService,
  ref: BrnDialogRef<boolean>,
  write: SaveState,
  context: ConfirmContext,
  action: () => Observable<unknown>,
): void {
  write.message.set(null);
  askToConfirm(dialogs, context, () => write.run(action(), () => ref.close(true)));
}

function askToConfirm(dialogs: HlmDialogService, context: ConfirmContext, confirmed: () => void): void {
  dialogs
    .open<boolean>(ConfirmDialog, { contentClass: `sm:max-w-md ${dialogFits}`, context })
    .closed$.subscribe((answer) => {
      if (answer) {
        confirmed();
      }
    });
}
