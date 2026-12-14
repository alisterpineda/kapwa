import { Component, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmDialogService } from '@spartan-ng/helm/dialog';
import { Subject } from 'rxjs';
import { SourceDialog, sourceDateOf } from '../citations/source-dialog';
import { ApiService } from '../core/api.service';
import { formatDate } from '../core/dates';
import { citationLocator } from '../core/locator';
import { LoadFailed } from '../core/load-failed';
import { SourcePageView } from '../core/models';
import { SessionService } from '../core/session.service';
import { WebLink } from '../core/web-link';
import { loadByRoute, namePageWhenLoaded, readyValue } from '../core/route-load';
import { openEditDialog } from '../edit/open-dialog';
import { holdingInputs } from './holding-rows';
import { SourceFiles } from './source-files';

/** One source and every citation under it, in the order the server gives them. */
@Component({
  imports: [LoadFailed, RouterLink, WebLink, HlmButton, SourceFiles],
  template: `
    @switch (state().status) {
      @case ('missing') {
        <p>No such source.</p>
      }
      @case ('failed') {
        <app-load-failed />
      }
      @case ('ready') {
        @if (ready(); as source) {
          <header class="mb-4 space-y-1">
            <h1 class="text-2xl font-semibold">{{ source.untrusted.title }}</h1>
            @if (source.untrusted.notes; as notes) {
              <p class="notes whitespace-pre-line">{{ notes }}</p>
            }
            @if (source.date; as dated) {
              <p class="source-date">Dated {{ formatDate(dated.normalized) }}</p>
            }
            @if (session.canEdit()) {
              <p><button hlmBtn type="button" variant="outline" size="sm" (click)="edit(source)">Edit</button></p>
            }
          </header>
          @if (source.holdings.length > 0) {
            <section class="holdings mb-6">
              <h2 class="mb-2 font-semibold">Held at</h2>
              <ul class="space-y-3">
                @for (holding of source.holdings; track holding.id) {
                  <li>
                    <div class="rounded-lg border p-4">
                      <a class="font-medium no-underline hover:underline" [routerLink]="['/repositories', holding.repositoryId]">{{ holding.untrusted.repositoryName }}</a>
                      @if (holding.untrusted.note || holding.untrusted.url) {
                        <div class="text-sm text-muted-foreground">
                          @if (holding.untrusted.note; as note) {
                            <span class="note">{{ note }}</span>
                          }
                          @if (holding.untrusted.url; as url) {
                            <app-web-link class="link break-all" [class.ml-2]="holding.untrusted.note" [url]="url" />
                          }
                        </div>
                      }
                    </div>
                  </li>
                }
              </ul>
            </section>
          }
          <app-source-files class="source-files mb-6" [sourceId]="source.id" [files]="source.files" [holdings]="source.holdings" (changed)="saved.next()" />
          <p class="mb-2">{{ source.citations.length === 1 ? '1 citation' : source.citations.length + ' citations' }}</p>
          @if (source.citations.length === 0) {
            <p class="text-muted-foreground">No citations.</p>
          } @else {
            <ul class="citations divide-y divide-border">
              @for (citation of source.citations; track citation.citationId) {
                <li class="py-1.5">
                  <a class="font-medium no-underline hover:underline" [routerLink]="['/citations', citation.citationId]">{{ citationLocator(citation) || 'No locator' }}</a>
                  @if (citation.untrusted.names.length > 0) {
                    <div class="names text-sm">{{ citation.untrusted.names.join(', ') }}</div>
                  }
                </li>
              }
            </ul>
          }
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

  constructor() {
    namePageWhenLoaded(this.state, 'sourceId', (source) => source.untrusted.title);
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
