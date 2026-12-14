import { Component, inject } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmDialogService } from '@spartan-ng/helm/dialog';
import { Subject } from 'rxjs';
import { ApiService } from '../core/api.service';
import { LoadFailed } from '../core/load-failed';
import { RepositoryPageView } from '../core/models';
import { SessionService } from '../core/session.service';
import { WebLink } from '../core/web-link';
import { loadByRoute, namePageWhenLoaded, readyValue } from '../core/route-load';
import { openEditDialog } from '../edit/open-dialog';
import { DeleteRepositoryDialog } from './delete-repository-dialog';
import { RepositoryDialog } from './repository-dialog';

/** One repository, its notes, and every source held there, in the order the server gives them. */
@Component({
  imports: [LoadFailed, RouterLink, HlmButton, WebLink],
  template: `
    @switch (state().status) {
      @case ('missing') {
        <p>No such repository.</p>
      }
      @case ('failed') {
        <app-load-failed />
      }
      @case ('ready') {
        @if (ready(); as repository) {
          <header class="mb-4 space-y-1">
            <h1 class="text-2xl font-semibold">{{ repository.untrusted.name }}</h1>
            @if (repository.untrusted.url; as url) {
              <p><app-web-link class="link" [url]="url" /></p>
            }
            @if (repository.untrusted.notes; as notes) {
              <p class="notes whitespace-pre-line">{{ notes }}</p>
            }
            @if (session.canEdit()) {
              <p><button hlmBtn type="button" variant="outline" size="sm" (click)="edit(repository)">Edit</button>
                @if (repository.sources.length === 0) {
                  <button hlmBtn type="button" variant="outline" size="sm" class="ml-2" (click)="remove(repository)">Delete</button>
                }
              </p>
            }
          </header>
          @if (repository.sources.length === 0) {
            <p class="text-muted-foreground">No sources are held here.</p>
          } @else {
            <ul class="sources divide-y divide-border">
              @for (source of repository.sources; track source.holdingId) {
                <li class="py-1.5">
                  <a class="font-medium no-underline hover:underline" [routerLink]="['/sources', source.sourceId]">{{ source.untrusted.title }}</a>
                  @if (source.untrusted.note; as note) {
                    <span class="note ml-2 text-muted-foreground">{{ note }}</span>
                  }
                  @if (source.untrusted.url; as url) {
                    <app-web-link class="link ml-2" [url]="url" />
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
export class RepositoryPage {
  protected readonly session = inject(SessionService);
  private readonly api = inject(ApiService);
  private readonly router = inject(Router);
  private readonly dialogs = inject(HlmDialogService);
  /** Fires when a write has succeeded, so the page loads again. */
  private readonly saved = new Subject<void>();

  protected readonly state = loadByRoute((params) => this.api.repository(params.get('repositoryId') ?? ''), this.saved);
  protected readonly ready = readyValue(this.state);

  constructor() {
    namePageWhenLoaded(this.state, 'repositoryId', (repository) => repository.untrusted.name);
  }

  protected edit(repository: RepositoryPageView): void {
    openEditDialog<string>(
      this.dialogs,
      RepositoryDialog,
      { repository: { id: repository.id, name: repository.untrusted.name, notes: repository.untrusted.notes, url: repository.untrusted.url } },
      () => this.saved.next(),
    );
  }

  protected remove(repository: RepositoryPageView): void {
    openEditDialog(this.dialogs, DeleteRepositoryDialog, { repositoryId: repository.id }, () => void this.router.navigateByUrl('/repositories'));
  }
}
