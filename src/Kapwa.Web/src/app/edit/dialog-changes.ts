import { DestroyRef, Injectable, Signal, afterNextRender, inject } from '@angular/core';
import { BrnDialogRef } from '@spartan-ng/brain/dialog';
import { ConfirmContext, Confirmations } from './confirm-dialog';
import { confirm } from './open-dialog';

/** What an open edit dialog tells whoever wants to close it or leave its page. */
export interface DialogChanges {
  changed(): boolean;
  saving(): boolean;
  /** Closes the dialog without asking, and counts it as closed at once. */
  discard(): void;
}

/** What every dialog opened by `openEditDialog` or `openReloadingDialog` gives. */
export interface EditDialog {
  readonly changes: DialogChanges;
}

export const discardQuestion: ConfirmContext = {
  title: 'Discard changes?',
  text: 'What you typed in this dialog has not been saved.',
  confirmLabel: 'Discard',
  cancelLabel: 'Keep editing',
};

/**
 * Guards the closing of the dialog it is called from, in a field initialiser placed after the dialog's `SaveState`.
 * `entered` gives what the user has entered or picked, as plain data, and is compared with what it gave once the dialog
 * had first drawn and filled its fields. `saving` is true while the dialog's save is being sent.
 *
 * A close with no result is a dismissal, as Escape, a click outside, the X and Cancel make: it does nothing while
 * saving, and asks before it discards a change. A close with any other result goes straight through.
 */
export function trackChanges(entered: () => unknown, saving: Signal<boolean>): DialogChanges {
  const ref = inject<BrnDialogRef<unknown>>(BrnDialogRef);
  const confirmations = inject(Confirmations);
  const openEdits = inject(OpenEdits);
  const close = ref.close.bind(ref);
  let start: string | null = null;
  let asking = false;

  const changes: DialogChanges = {
    changed: () => start !== null && JSON.stringify(entered()) !== start,
    saving: () => saving(),
    discard: () => {
      remove();
      close(undefined);
    },
  };
  const remove = openEdits.add(changes);
  inject(DestroyRef).onDestroy(remove);
  // The read phase comes after the callbacks in which dialogs fill their fields.
  afterNextRender({ read: () => (start = JSON.stringify(entered())) });

  // Spartan cannot veto a close, and every way of closing goes through this method, so this dialog's own is replaced.
  ref.close = (result?: unknown) => {
    if (result !== undefined) {
      close(result);
      return;
    }
    // One click outside gets here twice, and a second question would answer the first with no.
    if (!ref.open || asking || changes.saving()) {
      return;
    }
    if (!changes.changed()) {
      close(undefined);
      return;
    }
    asking = true;
    confirm(confirmations, discardQuestion).subscribe((discard) => {
      asking = false;
      if (discard) {
        close(undefined);
      }
    });
  };
  return changes;
}

/** The edit dialogs that are open. */
@Injectable({ providedIn: 'root' })
export class OpenEdits {
  private readonly open = new Set<DialogChanges>();

  /** Counts a dialog as open until the function returned is called. */
  add(changes: DialogChanges): () => void {
    this.open.add(changes);
    return () => this.open.delete(changes);
  }

  changed(): boolean {
    return [...this.open].some((dialog) => dialog.changed());
  }

  saving(): boolean {
    return [...this.open].some((dialog) => dialog.saving());
  }

  /** Discards every open edit dialog, the last opened first. */
  discard(): void {
    for (const dialog of [...this.open].reverse()) {
      dialog.discard();
    }
  }
}
