import { Component, inject, signal, viewChild } from '@angular/core';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmInput } from '@spartan-ng/helm/input';
import { HlmLabel } from '@spartan-ng/helm/label';
import { ApiService } from '../core/api.service';
import { unnamedPersonName } from '../core/labels';
import { NewPerson, SearchHit } from '../core/models';
import { PersonForm } from './person-form';
import { PickerSearch } from './picker-search';

/**
 * Picks a person: one a search finds, or a new one the user describes. It sends no write; the dialog around it asks for
 * `value()` when the user saves.
 */
@Component({
  selector: 'app-person-picker',
  imports: [PersonForm, HlmButton, HlmInput, HlmLabel],
  template: `
    <div class="grid gap-3">
      @if (!creating()) {
        <div class="grid gap-2">
          <label hlmLabel for="person-picker-search">Find a person</label>
          <div class="flex gap-2">
            <input
              #box
              hlmInput
              id="person-picker-search"
              class="min-w-0 flex-1"
              type="search"
              placeholder="Search persons by name"
              (keydown.enter)="search($event, box.value)"
            />
            <button hlmBtn type="button" variant="outline" size="sm" (click)="search(null, box.value)">Search</button>
          </div>
        </div>
        @if (failed()) {
          <p class="text-destructive text-sm" role="alert">The search failed. Try again.</p>
        }
        @if (hits(); as found) {
          @if (found.length === 0) {
            <p class="text-muted-foreground text-sm">No persons match.</p>
          } @else {
            <ul class="divide-y divide-border">
              @for (hit of found; track hit.id) {
                <li class="py-1">
                  <button
                    hlmBtn
                    type="button"
                    class="hit"
                    [variant]="chosen()?.id === hit.id ? 'secondary' : 'ghost'"
                    size="sm"
                    [attr.aria-pressed]="chosen()?.id === hit.id"
                    (click)="chosen.set(hit)"
                  >
                    {{ hit.untrusted.nameAsWritten ?? unnamedPersonName }}
                  </button>
                </li>
              }
            </ul>
            @if (truncated()) {
              <p class="text-muted-foreground text-sm">More matches than shown. Narrow the search.</p>
            }
          }
        }
        @if (chosen(); as hit) {
          <p class="text-sm">Chosen: {{ hit.untrusted.nameAsWritten ?? unnamedPersonName }}</p>
        }
        <div>
          <button hlmBtn type="button" variant="outline" size="sm" (click)="creating.set(true)">New person</button>
        </div>
      } @else {
        <app-person-form />
        <div>
          <button hlmBtn type="button" variant="outline" size="sm" (click)="creating.set(false)">Find an existing person</button>
        </div>
      }
    </div>
  `,
})
export class PersonPicker {
  private readonly found = new PickerSearch(inject(ApiService), 'person');
  private readonly form = viewChild(PersonForm);

  protected readonly unnamedPersonName = unnamedPersonName;
  protected readonly creating = signal(false);
  protected readonly hits = this.found.hits;
  protected readonly truncated = this.found.truncated;
  protected readonly failed = this.found.failed;
  protected readonly chosen = signal<SearchHit | null>(null);

  protected search(event: Event | null, text: string): void {
    this.found.run(event, text);
  }

  /** The person the user chose or described, or null while none is: nothing chosen, or a new person with no name. */
  value(): { personId: string } | { person: NewPerson } | null {
    if (this.creating()) {
      const person = this.form()?.value();
      return person ? { person } : null;
    }
    const hit = this.chosen();
    return hit ? { personId: hit.id } : null;
  }
}
