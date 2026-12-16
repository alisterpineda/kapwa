import { Component, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucidePencil } from '@ng-icons/lucide';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmDialogService } from '@spartan-ng/helm/dialog';
import { HlmSeparator } from '@spartan-ng/helm/separator';
import { Subject } from 'rxjs';
import { SourceDialog, sourceDateOf } from '../citations/source-dialog';
import { ApiService } from '../core/api.service';
import { countText } from '../core/counts';
import { formatDate } from '../core/dates';
import { citationLocator } from '../core/locator';
import { LoadFailed } from '../core/load-failed';
import { SourcePageView } from '../core/models';
import { SessionService } from '../core/session.service';
import { WebLink, webHostLabel } from '../core/web-link';
import { loadByRoute, namePageWhenLoaded, readyValue } from '../core/route-load';
import { openEditDialog } from '../edit/open-dialog';
import { holdingInputs } from './holding-rows';
import { SourceFiles } from './source-files';

/** One source and every citation under it, in the order the server gives them. */
@Component({
  imports: [LoadFailed, RouterLink, NgIcon, WebLink, HlmButton, HlmSeparator, SourceFiles],
  providers: [provideIcons({ lucidePencil })],
  template: `
    @switch (state().status) {
      @case ('missing') {
        <p class="text-sm text-muted-foreground">No such source.</p>
      }
      @case ('failed') {
        <app-load-failed />
      }
      @case ('ready') {
        @if (ready(); as source) {
          <header class="mb-6 flex flex-wrap items-start justify-between gap-x-6 gap-y-4 border-b border-border pb-5">
            <div class="min-w-0 flex-1 space-y-1">
              <h1 class="text-2xl font-semibold tracking-tight leading-tight">{{ source.untrusted.title }}</h1>
              @if (sourceDateText(source); as dated) {
                <p class="source-date text-xs text-muted-foreground">{{ dated }}</p>
              }
              <p class="text-xs text-muted-foreground">{{ summaryCounts(source) }}</p>
            </div>
            @if (session.canEdit()) {
              <button hlmBtn type="button" variant="outline" size="sm" class="shrink-0 gap-1.5" (click)="edit(source)">
                <ng-icon name="lucidePencil" class="text-xs" aria-hidden="true" />
                <span>Edit</span>
              </button>
            }
          </header>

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

              <app-source-files class="source-files" [sourceId]="source.id" [files]="source.files" [holdings]="source.holdings" (changed)="saved.next()" />
            </div>

            @if (hasRail(source)) {
              <aside class="rail min-w-0 border-t border-border pt-6 lg:border-t-0 lg:border-l lg:pt-0 lg:pl-6">
                @if (source.holdings.length > 0) {
                  <section class="holdings space-y-3" aria-labelledby="source-holdings-heading">
                    <h2 id="source-holdings-heading" class="text-sm font-semibold">Held at</h2>
                    <ul class="divide-y divide-border/70">
                      @for (holding of source.holdings; track holding.id) {
                        <li class="space-y-1 py-2.5 first:pt-0">
                          <div class="flex items-baseline justify-between gap-2">
                            <a class="min-w-0 truncate text-sm font-medium no-underline hover:underline" [routerLink]="['/repositories', holding.repositoryId]">{{ holding.untrusted.repositoryName }}</a>
                            @if (holding.untrusted.url; as url) {
                              <app-web-link class="link shrink-0 text-xs text-muted-foreground" [url]="url" [label]="webHostLabel(url)" />
                            }
                          </div>
                          @if (holding.untrusted.note; as note) {
                            <p class="note text-xs leading-relaxed text-muted-foreground">{{ note }}</p>
                          }
                        </li>
                      }
                    </ul>
                  </section>
                }
                @if (source.holdings.length > 0 && source.untrusted.notes) {
                  <hlm-separator class="my-5" />
                }
                @if (source.untrusted.notes; as notes) {
                  <section class="space-y-2" aria-labelledby="source-notes-heading">
                    <h2 id="source-notes-heading" class="text-sm font-semibold">Notes</h2>
                    <p class="notes whitespace-pre-line text-xs leading-relaxed text-muted-foreground">{{ notes }}</p>
                  </section>
                }
              </aside>
            }
          </div>
        }
      }
    }
  `,
})
export class SourcePage {
  protected readonly session = inject(SessionService);
  private readonly api = inject(ApiService);
  private readonly dialogs = inject(HlmDialogService);
  /** Fires when a write has succeeded, so the page loads again. */
  protected readonly saved = new Subject<void>();

  protected readonly state = loadByRoute((params) => this.api.source(params.get('sourceId') ?? ''), this.saved);
  protected readonly ready = readyValue(this.state);
  protected readonly citationLocator = citationLocator;
  protected readonly formatDate = formatDate;
  protected readonly webHostLabel = webHostLabel;

  constructor() {
    namePageWhenLoaded(this.state, 'sourceId', (source) => source.untrusted.title);
  }

  protected hasRail(source: SourcePageView): boolean {
    return source.holdings.length > 0 || !!source.untrusted.notes;
  }

  protected sourceDateText(source: SourcePageView): string | null {
    if (source.date?.normalized) {
      return `Dated ${formatDate(source.date.normalized)}`;
    }
    const written = source.untrusted.dateAsWritten?.trim();
    return written ? written : null;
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
        ...sourceDateOf(source),
        holdings: holdingInputs(source.holdings),
      },
      () => this.saved.next(),
    );
  }
}
