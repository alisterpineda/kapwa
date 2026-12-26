import { Dialog } from '@angular/cdk/dialog';
import { Injectable, InjectionToken, inject } from '@angular/core';
import { Router } from '@angular/router';
import { HlmDialogService } from '@spartan-ng/helm/dialog';
import { pathOf } from '../core/leaving';
import { OpenFailures } from '../core/open-failures';
import { recordKinds } from '../core/record-kinds';
import type { newRecordDialogs } from './new-record-dialogs';
import { openEditDialog } from './open-dialog';

/** The kinds of record a dialog creates. A citation has a screen of its own, and a file is added to a source. */
export type CreatedInDialog = 'persons' | 'places' | 'sources' | 'repositories' | 'memos';

/** Loads the dialogs' code, which is not part of what the app starts with. A token, so a spec can decide when it arrives. */
export const LOAD_NEW_RECORD_DIALOGS = new InjectionToken<() => Promise<typeof newRecordDialogs>>('LOAD_NEW_RECORD_DIALOGS', {
  providedIn: 'root',
  factory: () => () => import('./new-record-dialogs').then((m) => m.newRecordDialogs),
});

/** Creates a record from anywhere in the app: opens its kind's dialog, then the new record's page once it is saved. */
@Injectable({ providedIn: 'root' })
export class NewRecords {
  private readonly load = inject(LOAD_NEW_RECORD_DIALOGS);
  private readonly dialogs = inject(HlmDialogService);
  private readonly openDialogs = inject(Dialog);
  private readonly router = inject(Router);
  private readonly failures = inject(OpenFailures);
  /** How many times a dialog was asked for, which tells the last time from the ones before. */
  private asked = 0;

  /** Opens the dialog once its code is there, unless the user has moved on by then. */
  async create(kind: CreatedInDialog): Promise<void> {
    const isWanted = this.ask();
    let dialogs: typeof newRecordDialogs;
    try {
      dialogs = await this.load();
    } catch {
      if (isWanted()) {
        await this.failures.tell('dialog');
      }
      return;
    }
    if (!isWanted()) {
      return;
    }
    const { component, context } = dialogs[kind];
    openEditDialog<string>(this.dialogs, component, context, (id) => void this.router.navigate([recordKinds[kind].path, id]));
  }

  /**
   * Notes that a dialog is asked for, and answers with a check of whether it is still wanted. It is not once another one is asked
   * for, another dialog has opened, or the user has turned to another page. The command palette is still closing when it
   * asks, so a dialog that was already open does not count.
   */
  private ask(): () => boolean {
    const asked = ++this.asked;
    const page = this.page();
    const alreadyOpen = [...this.openDialogs.openDialogs];
    return () =>
      asked === this.asked &&
      page === this.page() &&
      this.openDialogs.openDialogs.every((dialog) => alreadyOpen.includes(dialog));
  }

  /** The page the user is on or on the way to. The router's address changes only once the page on its way has loaded. */
  private page(): string {
    return pathOf(this.router.currentNavigation()?.extractedUrl.toString() ?? this.router.url);
  }
}
