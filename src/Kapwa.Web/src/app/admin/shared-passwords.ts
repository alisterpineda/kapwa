import { Component, inject, linkedSignal, signal } from '@angular/core';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucidePlus } from '@ng-icons/lucide';
import { HlmBadge } from '@spartan-ng/helm/badge';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmCardImports } from '@spartan-ng/helm/card';
import { HlmDialogService } from '@spartan-ng/helm/dialog';
import { HlmDropdownMenuImports } from '@spartan-ng/helm/dropdown-menu';
import { ApiService } from '../core/api.service';
import { EditService } from '../core/edit.service';
import { ListFailed } from '../core/list-failed';
import { SharedPasswordView } from '../core/models';
import { Loaded, loadOnOpen } from '../core/route-load';
import { roleLabels } from '../core/session.service';
import { Toasts } from '../core/toasts';
import { Confirmations } from '../edit/confirm-dialog';
import { confirmThen, openEditDialog } from '../edit/open-dialog';
import { RowMenu } from '../edit/row-menu';
import { SharedPasswordContext, SharedPasswordDialog } from './shared-password-dialog';

/**
 * The shared passwords, which anyone can sign in with and no account, as a card an admin adds to, changes and deletes
 * from. It loads its own list, so a change here leaves the rest of the page as it is.
 */
@Component({
  selector: 'app-shared-passwords',
  imports: [HlmBadge, HlmButton, HlmCardImports, HlmDropdownMenuImports, ListFailed, NgIcon, RowMenu],
  providers: [provideIcons({ lucidePlus })],
  host: { class: 'block' },
  template: `
    <section hlmCard aria-labelledby="shared-passwords-heading">
      <div hlmCardHeader>
        <h2 hlmCardTitle id="shared-passwords-heading">Shared passwords</h2>
        <p hlmCardDescription>Anyone with one of these can read the tree without an account. You can't tell who used it.</p>
        <div hlmCardAction>
          <button hlmBtn type="button" variant="outline" size="sm" class="gap-1.5" (click)="add()">
            <ng-icon name="lucidePlus" class="text-xs" aria-hidden="true" />
            <span>Add password</span>
          </button>
        </div>
      </div>

      @let current = state();
      @if (current.status === 'failed') {
        <div hlmCardContent>
          <app-list-failed what="the shared passwords" (again)="list.reload()" />
        </div>
      } @else if (current.status === 'ready') {
        <div hlmCardContent>
          @if (current.value.length === 0) {
            <p class="text-muted-foreground">No shared passwords yet.</p>
          } @else {
            <ul class="divide-y">
              @for (entry of current.value; track entry.id) {
                @let visible = shown().has(entry.id);
                <li class="flex flex-wrap items-center gap-x-3 gap-y-1 py-2 first:pt-0 last:pb-0">
                  <div class="flex min-w-0 basis-full items-center gap-2 sm:flex-1 sm:basis-0">
                    <span class="min-w-0 font-medium wrap-anywhere">{{ entry.name }}</span>
                    <span hlmBadge variant="secondary">{{ roleLabels[entry.role] }}</span>
                  </div>
                  <div class="min-w-0 flex-1 basis-0">
                    @if (visible) {
                      <span class="whitespace-pre-wrap wrap-anywhere">{{ entry.password }}</span>
                    } @else {
                      <span class="text-muted-foreground" aria-hidden="true">••••••••••••</span>
                      <span class="sr-only">Password hidden</span>
                    }
                  </div>
                  <div class="flex shrink-0 items-center gap-1">
                    <button
                      hlmBtn
                      type="button"
                      variant="ghost"
                      size="sm"
                      class="w-14"
                      [attr.aria-label]="(visible ? 'Hide' : 'Show') + ' the password of ' + entry.name"
                      (click)="toggle(entry.id)"
                    >
                      {{ visible ? 'Hide' : 'Show' }}
                    </button>
                    <button
                      hlmBtn
                      type="button"
                      variant="ghost"
                      size="sm"
                      [attr.aria-label]="'Copy the password of ' + entry.name"
                      (click)="copy(entry.password)"
                    >
                      Copy
                    </button>
                    <app-row-menu [label]="'Actions for ' + entry.name" [menu]="entryMenu" [data]="{ $implicit: entry }" />
                  </div>
                </li>
              }
            </ul>
          }
        </div>
      }
    </section>

    <ng-template #entryMenu let-entry>
      <hlm-dropdown-menu class="min-w-36">
        <button hlmDropdownMenuItem type="button" (triggered)="change(entry)">Edit</button>
        <div hlmDropdownMenuSeparator></div>
        <button hlmDropdownMenuItem type="button" variant="destructive" (triggered)="remove(entry)">Delete</button>
      </hlm-dropdown-menu>
    </ng-template>
  `,
})
export class SharedPasswords {
  private readonly api = inject(ApiService);
  private readonly edits = inject(EditService);
  private readonly dialogs = inject(HlmDialogService);
  private readonly confirmations = inject(Confirmations);
  private readonly toasts = inject(Toasts);

  protected readonly roleLabels = roleLabels;

  protected readonly list = loadOnOpen(() => this.api.sharedPasswords());
  /** The list's state, keeping the rows drawn while they load again after a change, so the page below does not jump. */
  protected readonly state = linkedSignal<Loaded<SharedPasswordView[]>, Loaded<SharedPasswordView[]>>({
    source: this.list.state,
    computation: (next, previous) => (next.status === 'loading' && previous?.value.status === 'ready' ? previous.value : next),
  });
  /** The entries whose password is shown, by ID. */
  protected readonly shown = signal<ReadonlySet<string>>(new Set());

  protected toggle(id: string): void {
    this.shown.update((ids) => {
      const next = new Set(ids);
      if (!next.delete(id)) {
        next.add(id);
      }
      return next;
    });
  }

  protected async copy(password: string): Promise<void> {
    try {
      // Called before anything is awaited, since a browser lets a page write to the clipboard only during the click.
      // There is no clipboard at all on a page served over plain http, which throws here too.
      await navigator.clipboard.writeText(password);
      this.toasts.success('Password copied');
    } catch {
      this.toasts.error('Could not copy the password', 'Show it and copy it by hand.');
    }
  }

  protected add(): void {
    this.open({});
  }

  protected change(entry: SharedPasswordView): void {
    this.open({ entry });
  }

  protected remove(entry: SharedPasswordView): void {
    confirmThen(
      this.confirmations,
      {
        title: `Delete ${entry.name}?`,
        text: 'Everyone who signed in with it is signed out, and the password stops working.',
        confirmLabel: 'Delete',
      },
      () => this.edits.deleteSharedPassword(entry.id),
      () => this.list.reload(),
      (message) => this.toasts.error(`Could not delete ${entry.name}`, message),
    );
  }

  private open(context: SharedPasswordContext): void {
    openEditDialog(this.dialogs, SharedPasswordDialog, context, () => this.list.reload());
  }
}
