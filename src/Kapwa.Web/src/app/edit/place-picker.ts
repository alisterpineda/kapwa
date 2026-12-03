import { Component, inject, signal } from '@angular/core';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmInput } from '@spartan-ng/helm/input';
import { HlmLabel } from '@spartan-ng/helm/label';
import { ApiService } from '../core/api.service';
import { SearchHit } from '../core/models';
import { PickerSearch } from './picker-search';

/** A place the picker holds: its ID and the name to show. */
export interface PickedPlace {
  id: string;
  name: string;
}

/**
 * Picks an existing place by searching for it, or none. It sends no write; the dialog around it asks for `value()`
 * when the user saves.
 */
@Component({
  selector: 'app-place-picker',
  imports: [HlmButton, HlmInput, HlmLabel],
  template: `
    <div class="grid gap-2">
      <label hlmLabel for="place-picker-search">Place</label>
      <p class="text-sm">
        @if (chosen(); as place) {
          {{ place.name }}
          <button hlmBtn type="button" variant="outline" size="sm" class="ml-2" (click)="clear()">Clear</button>
        } @else {
          <span class="text-muted-foreground">No place chosen</span>
        }
      </p>
      <div class="flex gap-2">
        <input
          #box
          hlmInput
          id="place-picker-search"
          class="min-w-0 flex-1"
          type="search"
          placeholder="Search places by name"
          (keydown.enter)="search($event, box.value)"
        />
        <button hlmBtn type="button" variant="outline" size="sm" (click)="search(null, box.value)">Search</button>
      </div>
      @if (failed()) {
        <p class="text-destructive text-sm" role="alert">The search failed. Try again.</p>
      }
      @if (hits(); as found) {
        @if (found.length === 0) {
          <p class="text-muted-foreground text-sm">No places match.</p>
        } @else {
          <ul class="divide-y divide-border">
            @for (hit of found; track hit.id) {
              <li class="py-1">
                <button hlmBtn type="button" class="hit" variant="ghost" size="sm" (click)="choose(hit)">
                  {{ hit.untrusted.nameAsWritten }}
                </button>
              </li>
            }
          </ul>
          @if (truncated()) {
            <p class="text-muted-foreground text-sm">More matches than shown. Narrow the search.</p>
          }
        }
      }
    </div>
  `,
})
export class PlacePicker {
  private readonly found = new PickerSearch(inject(ApiService), 'place');

  protected readonly chosen = signal<PickedPlace | null>(null);
  protected readonly hits = this.found.hits;
  protected readonly truncated = this.found.truncated;
  protected readonly failed = this.found.failed;

  /** Starts the picker on a place that is already chosen, or on none. */
  set(place: PickedPlace | null): void {
    this.chosen.set(place);
  }

  /** The chosen place's ID, or null when none is chosen. */
  value(): string | null {
    return this.chosen()?.id ?? null;
  }

  protected choose(hit: SearchHit): void {
    this.chosen.set({ id: hit.id, name: hit.untrusted.nameAsWritten ?? '' });
    this.hits.set(null);
  }

  protected clear(): void {
    this.chosen.set(null);
  }

  protected search(event: Event | null, text: string): void {
    this.found.run(event, text);
  }
}
