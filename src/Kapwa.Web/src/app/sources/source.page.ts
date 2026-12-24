import { Component, inject } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideEllipsis, lucidePencil, lucidePlus } from '@ng-icons/lucide';
import { HlmBadge } from '@spartan-ng/helm/badge';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmButtonGroup } from '@spartan-ng/helm/button-group';
import { HlmDialogService } from '@spartan-ng/helm/dialog';
import { HlmDropdownMenuImports } from '@spartan-ng/helm/dropdown-menu';
import { HlmSeparator } from '@spartan-ng/helm/separator';
import { Subject } from 'rxjs';
import { SourceDialog, sourceDateOf } from '../citations/source-dialog';
import { ApiService } from '../core/api.service';
import { countText } from '../core/counts';
import { EditService } from '../core/edit.service';
import { formatDate } from '../core/dates';
import { citationLocator } from '../core/locator';
import { LoadFailed } from '../core/load-failed';
import { MissingRecord } from '../core/missing-record';
import { RailNotes } from '../core/rail-notes';
import { HoldingView, SourcePageView } from '../core/models';
import { SessionService } from '../core/session.service';
import { Toasts } from '../core/toasts';
import { WebLink, webHostLabel } from '../core/web-link';
import { loadByRoute, namePageWhenLoaded, readyValue } from '../core/route-load';
import { confirmThen, openEditDialog } from '../edit/open-dialog';
import { RowMenu } from '../edit/row-menu';
import { HoldingDialog } from './holding-dialog';
import { SourceFiles } from './source-files';
import { LinkedMemos } from '../memos/linked-memos';
import { Confirmations } from '../edit/confirm-dialog';
import { IssueNotice } from '../issues/issue-notice';

/** One source and every citation under it, in the order the server gives them. */
@Component({
  imports: [IssueNotice, LoadFailed, MissingRecord, RouterLink, NgIcon, WebLink, RowMenu, HlmBadge, HlmButton, HlmButtonGroup, HlmDropdownMenuImports, HlmSeparator, RailNotes, SourceFiles, LinkedMemos],
  providers: [provideIcons({ lucideEllipsis, lucidePencil, lucidePlus })],
  template: `
    @switch (state().status) {
      @case ('missing') {
        <app-missing-record kind="sources" />
      }
      @case ('failed') {
        <app-load-failed (again)="again.next()" />
      }
      @case ('ready') {
        @if (ready(); as source) {
          <header class="mb-6 flex flex-wrap items-start justify-between gap-x-6 gap-y-4 border-b border-border pb-5">
            <div class="min-w-0 flex-1 space-y-1">
              <div class="flex flex-wrap items-center gap-x-2.5 gap-y-1">
                <h1 class="text-2xl font-semibold tracking-tight leading-tight">{{ source.untrusted.title }}</h1>
                @if (source.isPrivate) {
                  <span hlmBadge variant="secondary">Private</span>
                }
              </div>
              @if (sourceDateText(source); as dated) {
                <p class="source-date text-xs text-muted-foreground">{{ dated }}</p>
              }
              <p class="text-xs text-muted-foreground">{{ summaryCounts(source) }}</p>
            </div>
            @if (session.canEdit()) {
              <div hlmButtonGroup class="shrink-0">
                <button hlmBtn type="button" variant="outline" size="sm" class="gap-1.5" (click)="edit(source)">
                  <ng-icon name="lucidePencil" class="text-xs" aria-hidden="true" />
                  <span>Edit</span>
                </button>
                <button
                  hlmBtn
                  type="button"
                  variant="outline"
                  size="icon-sm"
                  class="row-menu"
                  [attr.aria-label]="'More actions for ' + source.untrusted.title"
                  [hlmDropdownMenuTrigger]="sourceMenu"
                  [hlmDropdownMenuTriggerData]="{ $implicit: source }"
                  align="end"
                >
                  <ng-icon name="lucideEllipsis" />
                </button>
              </div>
            }
          </header>
          <app-issue-notice type="source" [recordId]="source.id" class="mb-6 block" />

          <div [class]="hasRail(source) ? 'grid gap-8 lg:grid-cols-[minmax(0,1fr)_19rem]' : 'max-w-3xl'">
            <div class="min-w-0 space-y-8">
              <section class="space-y-3" aria-labelledby="source-citations-heading">
                <header class="flex items-baseline gap-2">
                  <h2 id="source-citations-heading" class="text-sm font-semibold">Citations</h2>
                  @if (source.citations.length > 0) {
                    <span class="text-xs tabular-nums text-muted-foreground">{{ source.citations.length }}</span>
                  }
                </header>
                @if (source.citations.length === 0) {
                  <p class="border-t border-border/70 pt-3 text-sm text-muted-foreground">No citations.</p>
                } @else {
                  <ul class="citations divide-y divide-border/70 border-t border-border/70">
                    @for (citation of source.citations; track citation.citationId) {
                      <li class="flex flex-wrap items-baseline justify-between gap-x-4 gap-y-1 py-2.5">
                        <div class="min-w-0 flex-1 space-y-0.5">
                          <a class="text-sm font-medium no-underline hover:underline" [routerLink]="['/citations', citation.citationId]">{{ citationLocator(citation) || 'No locator' }}</a>
                          @if (citation.isPrivate) {
                            <span hlmBadge variant="secondary" class="ms-2">Private</span>
                          }
                          @if (citation.untrusted.names.length > 0) {
                            <div class="names text-xs text-muted-foreground">{{ citation.untrusted.names.join(', ') }}</div>
                          }
                        </div>
                        @if (citation.date; as dated) {
                          <span class="shrink-0 text-xs tabular-nums text-muted-foreground">{{ formatDate(dated.normalized) }}</span>
                        }
                      </li>
                    }
                  </ul>
                }
              </section>

              <app-source-files class="source-files" [sourceId]="source.id" [files]="source.files" [holdings]="source.holdings" (changed)="again.next()" />

              <app-linked-memos [record]="{ sourceId: source.id }" />
            </div>

            @if (hasRail(source)) {
              <aside class="rail min-w-0 border-t border-border pt-6 lg:border-t-0 lg:border-l lg:pt-0 lg:pl-6">
                @if (source.holdings.length > 0 || session.canEdit()) {
                  <section class="holdings space-y-3" aria-labelledby="source-holdings-heading">
                    <header class="flex items-center justify-between gap-2">
                      <h2 id="source-holdings-heading" class="text-sm font-semibold">Held at</h2>
                      @if (session.canEdit()) {
                        <button
                          hlmBtn
                          type="button"
                          variant="ghost"
                          size="xs"
                          class="add-holding text-muted-foreground hover:text-foreground -mr-2 gap-1"
                          (click)="addHolding(source)"
                        >
                          <ng-icon name="lucidePlus" class="text-xs" aria-hidden="true" />
                          <span>Add</span>
                        </button>
                      }
                    </header>
                    @if (source.holdings.length === 0) {
                      <p class="text-xs text-muted-foreground">No repositories yet.</p>
                    } @else {
                      <ul class="divide-y divide-border/70">
                        @for (holding of source.holdings; track holding.id) {
                          <li class="holding space-y-1 py-2.5 first:pt-0">
                            <div class="flex items-center justify-between gap-2">
                              <a class="min-w-0 truncate text-sm font-medium no-underline hover:underline" [routerLink]="['/repositories', holding.repositoryId]">{{ holding.untrusted.repositoryName }}</a>
                              <div class="flex shrink-0 items-center gap-1">
                                @if (holding.untrusted.url; as url) {
                                  <app-web-link class="link text-xs text-muted-foreground" [url]="url" [label]="webHostLabel(url)" />
                                }
                                @if (session.canEdit()) {
                                  <app-row-menu class="-my-1 -mr-2" [label]="'Actions for ' + holding.untrusted.repositoryName" [menu]="holdingMenu" [data]="{ $implicit: holding, source: source }" />
                                }
                              </div>
                            </div>
                            @if (holding.untrusted.note; as note) {
                              <p class="note text-xs leading-relaxed text-muted-foreground">{{ note }}</p>
                            }
                          </li>
                        }
                      </ul>
                    }
                  </section>
                }
                @if ((source.holdings.length > 0 || session.canEdit()) && source.untrusted.notes) {
                  <hlm-separator class="my-5" />
                }
                @if (source.untrusted.notes; as notes) {
                  <section appRailNotes headingId="source-notes-heading" [notes]="notes"></section>
                }
              </aside>
            }
          </div>
        }
      }
    }

    <ng-template #sourceMenu let-source>
      <hlm-dropdown-menu class="min-w-52">
        @if (source.citations.length > 0 || source.files.length > 0) {
          <button hlmDropdownMenuItem type="button" variant="destructive" disabled class="flex-col items-start gap-0.5">
            <span>Delete source</span>
            <span class="in-use text-xs font-normal text-muted-foreground">Move or remove its citations and files first.</span>
          </button>
        } @else {
          <button hlmDropdownMenuItem type="button" variant="destructive" (triggered)="remove(source)">Delete source</button>
        }
      </hlm-dropdown-menu>
    </ng-template>

    <ng-template #holdingMenu let-holding let-source="source">
      <hlm-dropdown-menu class="min-w-36">
        <button hlmDropdownMenuItem type="button" (triggered)="editHolding(source, holding)">Edit</button>
        <div hlmDropdownMenuSeparator></div>
        <button hlmDropdownMenuItem type="button" variant="destructive" (triggered)="removeHolding(holding)">Remove</button>
      </hlm-dropdown-menu>
    </ng-template>
  `,
})
export class SourcePage {
  protected readonly session = inject(SessionService);
  private readonly api = inject(ApiService);
  private readonly router = inject(Router);
  private readonly dialogs = inject(HlmDialogService);
  private readonly confirmations = inject(Confirmations);
  private readonly edits = inject(EditService);
  private readonly toasts = inject(Toasts);
  /** Fires when a write has succeeded, or the user asks after a failed load, so the page loads again. */
  protected readonly again = new Subject<void>();

  protected readonly state = loadByRoute((params) => this.api.source(params.get('sourceId') ?? ''), this.again);
  protected readonly ready = readyValue(this.state);
  protected readonly citationLocator = citationLocator;
  protected readonly formatDate = formatDate;
  protected readonly webHostLabel = webHostLabel;

  constructor() {
    namePageWhenLoaded(this.state, 'sourceId', (source) => source.untrusted.title);
  }

  protected hasRail(source: SourcePageView): boolean {
    return source.holdings.length > 0 || !!source.untrusted.notes || this.session.canEdit();
  }

  protected sourceDateText(source: SourcePageView): string | null {
    return source.date?.normalized ? `Dated ${formatDate(source.date.normalized)}` : null;
  }

  protected summaryCounts(source: SourcePageView): string {
    const parts = [countText(source.citations.length, 'citation')];
    if (source.files.length > 0) {
      parts.push(countText(source.files.length, 'file'));
    }
    if (source.holdings.length > 0) {
      parts.push(countText(source.holdings.length, 'repository', 'repositories'));
    }
    return parts.join(' · ');
  }

  protected edit(source: SourcePageView): void {
    openEditDialog<string>(
      this.dialogs,
      SourceDialog,
      {
        sourceId: source.id,
        title: source.untrusted.title,
        notes: source.untrusted.notes,
        isPrivate: source.isPrivate,
        ...sourceDateOf(source),
      },
      () => this.again.next(),
    );
  }

  /** Asks, then deletes the source and opens the list; a refusal shows in a toast. */
  protected remove(source: SourcePageView): void {
    confirmThen(
      this.confirmations,
      { title: 'Delete source', text: `Delete ${source.untrusted.title}? It has no citations or files.${source.holdings.length > 0 ? ' The repositories it is held at stay.' : ''}`, confirmLabel: 'Delete' },
      () => this.edits.deleteSource(source.id),
      () => void this.router.navigateByUrl('/sources'),
      (message) => this.toasts.error('Could not delete the source', message),
    );
  }

  protected addHolding(source: SourcePageView): void {
    openEditDialog(this.dialogs, HoldingDialog, { sourceId: source.id }, () => this.again.next(), 'sm:max-w-md');
  }

  protected editHolding(source: SourcePageView, holding: HoldingView): void {
    openEditDialog(this.dialogs, HoldingDialog, { sourceId: source.id, holding }, () => this.again.next(), 'sm:max-w-md');
  }

  /**
   * Asks, then removes the holding: the source's files stay and only lose it from their lists. A refusal, such as a
   * citation still naming this repository's copy, shows in a toast.
   */
  protected removeHolding(holding: HoldingView): void {
    const name = holding.untrusted.repositoryName;
    confirmThen(
      this.confirmations,
      { title: 'Remove repository', text: `Remove ${name} from this source? Its files stay.`, confirmLabel: 'Remove' },
      () => this.edits.removeHolding(holding.id),
      () => this.again.next(),
      (message) => this.toasts.error(`Could not remove ${name}`, message),
    );
  }
}
