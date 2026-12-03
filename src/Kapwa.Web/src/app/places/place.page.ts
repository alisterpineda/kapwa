import { Component, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmDialogService } from '@spartan-ng/helm/dialog';
import { Subject } from 'rxjs';
import { ApiService } from '../core/api.service';
import { PlacePageView } from '../core/models';
import { LoadFailed } from '../core/load-failed';
import { loadByRoute, namePageWhenLoaded, readyValue } from '../core/route-load';
import { openEditDialog } from '../edit/open-dialog';
import { PlaceDialog } from './place-dialog';

/** One place: where it sits, the places under it, and how many facts are there. */
@Component({
  imports: [LoadFailed, RouterLink, HlmButton],
  template: `
    @switch (state().status) {
      @case ('missing') {
        <p>No such place.</p>
      }
      @case ('failed') {
        <app-load-failed />
      }
      @case ('ready') {
        @if (ready(); as place) {
          <header class="mb-4 space-y-1">
            <h1 class="text-2xl font-semibold">{{ place.untrusted.name }}</h1>
            <p><button hlmBtn type="button" variant="outline" size="sm" (click)="edit(place)">Edit</button></p>
          </header>
          @if (place.ancestors.length > 0) {
            <p class="ancestors mb-2">
              In
              @for (above of place.ancestors; track above.id; let last = $last) {<a class="hover:underline" [routerLink]="['/places', above.id]">{{ above.untrusted.name }}</a>{{ last ? '' : ', ' }}}
            </p>
          }
          <p class="mb-2">{{ place.factCount === 1 ? '1 fact' : place.factCount + ' facts' }} here.</p>
          <h2 class="mb-1 text-lg font-semibold">Places in {{ place.untrusted.name }}</h2>
          @if (place.children.length === 0) {
            <p class="text-muted-foreground">None.</p>
          } @else {
            <ul class="children divide-y divide-border">
              @for (child of place.children; track child.id) {
                <li class="py-1"><a class="hover:underline" [routerLink]="['/places', child.id]">{{ child.untrusted.name }}</a></li>
              }
            </ul>
          }
        }
      }
    }
  `,
})
export class PlacePage {
  private readonly api = inject(ApiService);
  private readonly dialogs = inject(HlmDialogService);
  /** Fires when a write has succeeded, so the page loads again. */
  private readonly saved = new Subject<void>();

  protected readonly state = loadByRoute((params) => this.api.place(params.get('placeId') ?? ''), this.saved);
  protected readonly ready = readyValue(this.state);

  constructor() {
    namePageWhenLoaded(this.state, 'placeId', (place) => place.untrusted.name);
  }

  protected edit(place: PlacePageView): void {
    const parent = place.ancestors[0];
    openEditDialog(
      this.dialogs,
      PlaceDialog,
      { place: { id: place.id, name: place.untrusted.name, parent: parent ? { id: parent.id, name: parent.untrusted.name } : null } },
      () => this.saved.next(),
    );
  }
}
