import type { ComponentType } from '@angular/cdk/portal';
import { BrnDialogRef } from '@spartan-ng/brain/dialog';
import { HlmDialogService } from '@spartan-ng/helm/dialog';
import { Observable, map } from 'rxjs';
import { writeMessage } from '../core/edit.service';
import { ConfirmContext, ConfirmDialog } from './confirm-dialog';
import { SaveState } from './save-state';

/** Keeps a dialog inside the window: one taller than the window scrolls, so its buttons can always be reached. */
export const dialogFits = 'max-h-[calc(100dvh-2rem)] overflow-y-auto';

/**
 * Opens a dialog that saves on its own and closes with `true`, or with what it saved, and calls `saved` with that
 * once it has. `width` is the dialog's width class, for one narrower than an edit dialog.
 */
export function openEditDialog<T = boolean>(
  dialogs: HlmDialogService,
  component: ComponentType<unknown>,
  context: object,
  saved: (result: T) => void,
  width = editWidth,
): void {
  openEdit<T>(dialogs, component, context, width).closed$.subscribe((done) => {
    if (done) {
      saved(done);
    }
  });
}

/** The width every edit dialog has unless it asks for another. */
const editWidth = 'sm:max-w-lg';

/** Opens an edit dialog, at the size every edit dialog has unless `width` says another. */
function openEdit<T>(dialogs: HlmDialogService, component: ComponentType<unknown>, context: object, width = editWidth): BrnDialogRef<T> {
  return dialogs.open<T>(component, { contentClass: `${width} ${dialogFits}`, context });
}

/** What an edit dialog opened by `openReloadingDialog` finds in its context, besides its own. */
export interface SavesWhileOpen {
  /** Says the dialog has saved a change and stays open, as its citations box does when it adds a person or a citation. */
  savedWhileOpen?: () => void;
}

/**
 * Opens an edit dialog on a page that loads again after a write, and calls `reload` once the dialog has closed having
 * saved anything: by its own save or removal, or, however it then closes, by a change it saved while it stayed open.
 */
export function openReloadingDialog(
  dialogs: HlmDialogService,
  component: ComponentType<unknown>,
  context: object,
  reload: () => void,
  width = editWidth,
): void {
  let savedWhileOpen = false;
  const withSaves: SavesWhileOpen = { ...context, savedWhileOpen: () => (savedWhileOpen = true) };
  openEdit<unknown>(dialogs, component, withSaves, width).closed$.subscribe((done) => {
    if (done || savedWhileOpen) {
      reload();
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

/** Opens the confirmation dialog and emits true if the user confirms, false otherwise. */
export function confirm(dialogs: HlmDialogService, context: ConfirmContext): Observable<boolean> {
  return dialogs
    .open<boolean>(ConfirmDialog, { contentClass: `sm:max-w-md ${dialogFits}`, context })
    .closed$.pipe(map(Boolean));
}

/** Opens the confirmation and runs confirmed when the user confirms, or cancelled when closed without confirming. */
export function askToConfirm(
  dialogs: HlmDialogService,
  context: ConfirmContext,
  confirmed: () => void,
  cancelled?: () => void,
): void {
  confirm(dialogs, context).subscribe((answer) => {
    if (answer) {
      confirmed();
    } else {
      cancelled?.();
    }
  });
}
