import { Component, inject } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmDialogService } from '@spartan-ng/helm/dialog';
import { HlmInput } from '@spartan-ng/helm/input';
import { HlmLabel } from '@spartan-ng/helm/label';
import { ApiService } from '../core/api.service';
import { openEditDialog } from '../edit/open-dialog';
import { PickerSearch } from '../edit/picker-search';
import { PlaceDialog } from './place-dialog';

/** Searches places by name, and creates one. */
@Component({
  imports: [RouterLink, HlmButton, HlmInput, HlmLabel],
  template: `
    <header class="mb-4 flex items-center justify-between gap-2">
      <h1 class="text-2xl font-semibold">Places</h1>
      <button hlmBtn type="button" (click)="create()">New place</button>
    </header>
    <div class="grid gap-2">
      <label hlmLabel for="places-search">Search places by name</label>
      <div class="flex gap-2">
        <input #box hlmInput id="places-search" class="min-w-0 flex-1" type="search" (keydown.enter)="search($event, box.value)" />
        <button hlmBtn type="button" variant="outline" (click)="search(null, box.value)">Search</button>
      </div>
    </div>
    @if (failed()) {
      <p class="text-destructive mt-4 text-sm" role="alert">The search failed. Try again.</p>
    }
    @if (hits(); as found) {
      @if (found.length === 0) {
        <p class="text-muted-foreground mt-4">No places match.</p>
      } @else {
        <ul class="places mt-4 divide-y divide-border">
          @for (hit of found; track hit.id) {
            <li class="py-1.5"><a class="hover:underline" [routerLink]="['/places', hit.id]">{{ hit.untrusted.nameAsWritten }}</a></li>
          }
        </ul>
        @if (truncated()) {
          <p class="text-muted-foreground mt-2 text-sm">More matches than shown. Narrow the search.</p>
        }
      }
    }
  `,
})
export class PlacesPage {
  private readonly dialogs = inject(HlmDialogService);
  private readonly router = inject(Router);
  private readonly found = new PickerSearch(inject(ApiService), 'place');

  protected readonly hits = this.found.hits;
  protected readonly truncated = this.found.truncated;
  protected readonly failed = this.found.failed;

  protected search(event: Event | null, text: string): void {
    this.found.run(event, text);
  }

  protected create(): void {
    openEditDialog<string>(this.dialogs, PlaceDialog, {}, (id) => void this.router.navigate(['/places', id]));
  }
}
