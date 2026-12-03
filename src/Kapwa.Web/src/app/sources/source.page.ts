import { Component, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmDialogService } from '@spartan-ng/helm/dialog';
import { Subject } from 'rxjs';
import { SourceDialog } from '../citations/source-dialog';
import { ApiService } from '../core/api.service';
import { entryLocator } from '../core/locator';
import { LoadFailed } from '../core/load-failed';
import { SourcePageView } from '../core/models';
import { loadByRoute, namePageWhenLoaded, readyValue } from '../core/route-load';
import { openEditDialog } from '../edit/open-dialog';

/** One source and every entry under it, in the order the server gives them. */
@Component({
  imports: [LoadFailed, RouterLink, HlmButton],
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
            @if (source.untrusted.repositoryName; as repository) {
              <p class="repository text-muted-foreground">{{ repository }}</p>
            }
            @if (source.untrusted.notes; as notes) {
              <p class="notes whitespace-pre-line">{{ notes }}</p>
            }
            <p><button hlmBtn type="button" variant="outline" size="sm" (click)="edit(source)">Edit</button></p>
          </header>
          <p class="mb-2">{{ source.entries.length === 1 ? '1 entry' : source.entries.length + ' entries' }}</p>
          @if (source.entries.length === 0) {
            <p class="text-muted-foreground">No entries.</p>
          } @else {
            <ul class="entries divide-y divide-border">
              @for (entry of source.entries; track entry.citationId) {
                <li class="py-1.5">
                  <a class="font-medium hover:underline" [routerLink]="['/citations', entry.citationId]">{{ entryLocator(entry) || 'No locator' }}</a>
                  @if (entry.untrusted.names.length > 0) {
                    <div class="names text-sm">{{ entry.untrusted.names.join(', ') }}</div>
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
  private readonly api = inject(ApiService);
  private readonly dialogs = inject(HlmDialogService);
  /** Fires when a write has succeeded, so the page loads again. */
  private readonly saved = new Subject<void>();

  protected readonly state = loadByRoute((params) => this.api.source(params.get('sourceId') ?? ''), this.saved);
  protected readonly ready = readyValue(this.state);
  protected readonly entryLocator = entryLocator;

  constructor() {
    namePageWhenLoaded(this.state, 'sourceId', (source) => source.untrusted.title);
  }

  protected edit(source: SourcePageView): void {
    openEditDialog(
      this.dialogs,
      SourceDialog,
      { sourceId: source.id, title: source.untrusted.title, notes: source.untrusted.notes },
      () => this.saved.next(),
    );
  }
}
