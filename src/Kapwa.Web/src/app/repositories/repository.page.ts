import { Component, inject } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideEllipsis, lucidePencil } from '@ng-icons/lucide';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmButtonGroup } from '@spartan-ng/helm/button-group';
import { HlmDialogService } from '@spartan-ng/helm/dialog';
import { HlmDropdownMenuImports } from '@spartan-ng/helm/dropdown-menu';
import { Subject } from 'rxjs';
import { ApiService } from '../core/api.service';
import { countText } from '../core/counts';
import { EditService } from '../core/edit.service';
import { LoadFailed } from '../core/load-failed';
import { MissingRecord } from '../core/missing-record';
import { RailNotes } from '../core/rail-notes';
import { LinkedMemos } from '../memos/linked-memos';
import { RepositoryPageView } from '../core/models';
import { SessionService } from '../core/session.service';
import { Toasts } from '../core/toasts';
import { WebLink, webHostLabel } from '../core/web-link';
import { loadByRoute, namePageWhenLoaded, readyValue } from '../core/route-load';
import { Confirmations } from '../edit/confirm-dialog';
import { confirmThen, openEditDialog } from '../edit/open-dialog';
import { RepositoryDialog } from './repository-dialog';
import { IssueNotice } from '../issues/issue-notice';

/** One repository, its notes, and every source held there, in the order the server gives them. */
@Component({
  imports: [IssueNotice, LoadFailed, MissingRecord, RouterLink, NgIcon, HlmButton, HlmButtonGroup, HlmDropdownMenuImports, RailNotes, WebLink, LinkedMemos],
  providers: [provideIcons({ lucideEllipsis, lucidePencil })],
  template: `
    @switch (state().status) {
      @case ('missing') {
        <app-missing-record kind="repositories" />
      }
      @case ('failed') {
        <app-load-failed (again)="again.next()" />
      }
      @case ('ready') {
        @if (ready(); as repository) {
          <header class="mb-6 flex flex-wrap items-start justify-between gap-x-6 gap-y-4 border-b border-border pb-5">
            <div class="min-w-0 flex-1 space-y-1">
              <h1 class="text-2xl font-semibold tracking-tight leading-tight">{{ repository.untrusted.name }}</h1>
              <p class="flex flex-wrap items-center gap-x-2 gap-y-1 text-xs text-muted-foreground">
                @if (repository.untrusted.url; as url) {
                  <app-web-link class="link text-foreground" [url]="url" [label]="webHostLabel(url)" />
                  <span aria-hidden="true">·</span>
                }
                <span>{{ countText(repository.sources.length, 'source') }}</span>
              </p>
            </div>
            @if (session.canEdit()) {
              <div hlmButtonGroup class="shrink-0">
                <button hlmBtn type="button" variant="outline" size="sm" class="gap-1.5" (click)="edit(repository)">
                  <ng-icon name="lucidePencil" class="text-xs" aria-hidden="true" />
                  <span>Edit</span>
                </button>
                <button
                  hlmBtn
                  type="button"
                  variant="outline"
                  size="icon-sm"
                  class="row-menu"
                  [attr.aria-label]="'More actions for ' + repository.untrusted.name"
                  [hlmDropdownMenuTrigger]="repositoryMenu"
                  [hlmDropdownMenuTriggerData]="{ $implicit: repository }"
                  align="end"
                >
                  <ng-icon name="lucideEllipsis" />
                </button>
              </div>
            }
          </header>
          <app-issue-notice type="repository" [recordId]="repository.id" class="mb-6 block" />

          <div [class]="hasRail(repository) ? 'grid gap-8 lg:grid-cols-[minmax(0,1fr)_19rem]' : 'max-w-3xl'">
            <div class="min-w-0 space-y-8">
              <section class="space-y-3" aria-labelledby="repository-sources-heading">
                <header class="flex items-baseline gap-2">
                  <h2 id="repository-sources-heading" class="text-sm font-semibold">Sources</h2>
                  @if (repository.sources.length > 0) {
                    <span class="text-xs tabular-nums text-muted-foreground">{{ repository.sources.length }}</span>
                  }
                </header>
                @if (repository.sources.length === 0) {
                  <p class="border-t border-border/70 pt-3 text-sm text-muted-foreground">No sources are held here.</p>
                } @else {
                  <ul class="sources divide-y divide-border/70 border-t border-border/70">
                    @for (source of repository.sources; track source.holdingId) {
                      <li class="flex flex-wrap items-baseline justify-between gap-x-4 gap-y-1 py-2.5">
                        <div class="min-w-0 flex-1 space-y-0.5">
                          <a class="text-sm font-medium no-underline hover:underline" [routerLink]="['/sources', source.sourceId]">{{ source.untrusted.title }}</a>
                          @if (source.untrusted.note; as note) {
                            <p class="note text-xs leading-relaxed text-muted-foreground">{{ note }}</p>
                          }
                        </div>
                        @if (source.untrusted.url; as url) {
                          <app-web-link class="link shrink-0 text-xs text-muted-foreground" [url]="url" [label]="webHostLabel(url)" />
                        }
                      </li>
                    }
                  </ul>
                }
              </section>

              <app-linked-memos [record]="{ repositoryId: repository.id }" />
            </div>

            @if (hasRail(repository) && repository.untrusted.notes; as notes) {
              <aside class="rail min-w-0 border-t border-border pt-6 lg:border-t-0 lg:border-l lg:pt-0 lg:pl-6">
                <section appRailNotes headingId="repository-notes-heading" [notes]="notes"></section>
              </aside>
            }
          </div>
        }
      }
    }

    <ng-template #repositoryMenu let-repository>
      <hlm-dropdown-menu class="min-w-52">
        @if (repository.sources.length > 0) {
          <button hlmDropdownMenuItem type="button" variant="destructive" disabled class="flex-col items-start gap-0.5">
            <span>Delete repository</span>
            <span class="in-use text-xs font-normal text-muted-foreground">Remove it from its sources first.</span>
          </button>
        } @else {
          <button hlmDropdownMenuItem type="button" variant="destructive" (triggered)="remove(repository)">Delete repository</button>
        }
      </hlm-dropdown-menu>
    </ng-template>
  `,
})
export class RepositoryPage {
  protected readonly session = inject(SessionService);
  private readonly api = inject(ApiService);
  private readonly router = inject(Router);
  private readonly edits = inject(EditService);
  private readonly dialogs = inject(HlmDialogService);
  private readonly confirmations = inject(Confirmations);
  private readonly toasts = inject(Toasts);
  /** Fires when a write has succeeded, or the user asks after a failed load, so the page loads again. */
  protected readonly again = new Subject<void>();

  protected readonly state = loadByRoute((params) => this.api.repository(params.get('repositoryId') ?? ''), this.again);
  protected readonly ready = readyValue(this.state);
  protected readonly countText = countText;
  protected readonly webHostLabel = webHostLabel;

  constructor() {
    namePageWhenLoaded(this.state, 'repositoryId', (repository) => repository.untrusted.name);
  }

  protected hasRail(repository: RepositoryPageView): boolean {
    return !!repository.untrusted.notes?.trim();
  }

  protected edit(repository: RepositoryPageView): void {
    openEditDialog<string>(
      this.dialogs,
      RepositoryDialog,
      { repository: { id: repository.id, name: repository.untrusted.name, notes: repository.untrusted.notes, url: repository.untrusted.url } },
      () => this.again.next(),
    );
  }

  /** Asks, then deletes the repository and opens the list; a refusal shows in a toast. */
  protected remove(repository: RepositoryPageView): void {
    confirmThen(
      this.confirmations,
      { title: 'Delete repository', text: `Delete ${repository.untrusted.name}? No source lists it.`, confirmLabel: 'Delete' },
      () => this.edits.deleteRepository(repository.id),
      () => void this.router.navigateByUrl('/repositories'),
      (message) => this.toasts.error('Could not delete the repository', message),
    );
  }
}
