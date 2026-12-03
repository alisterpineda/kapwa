import { Component, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmInput } from '@spartan-ng/helm/input';
import { HlmLabel } from '@spartan-ng/helm/label';
import { ApiService } from '../core/api.service';
import { PickerSearch } from '../edit/picker-search';

/** Searches sources by title. */
@Component({
  imports: [RouterLink, HlmButton, HlmInput, HlmLabel],
  template: `
    <header class="mb-4 flex items-center justify-between gap-2">
      <h1 class="text-2xl font-semibold">Sources</h1>
    </header>
    <div class="grid gap-2">
      <label hlmLabel for="sources-search">Search sources by title</label>
      <div class="flex gap-2">
        <input #box hlmInput id="sources-search" class="min-w-0 flex-1" type="search" (keydown.enter)="search($event, box.value)" />
        <button hlmBtn type="button" variant="outline" (click)="search(null, box.value)">Search</button>
      </div>
    </div>
    @if (failed()) {
      <p class="text-destructive mt-4 text-sm" role="alert">The search failed. Try again.</p>
    } @else if (hits(); as found) {
      @if (found.length === 0) {
        <p class="text-muted-foreground mt-4">No sources match.</p>
      } @else {
        <ul class="sources mt-4 divide-y divide-border">
          @for (hit of found; track hit.id) {
            <li class="py-1.5"><a class="hover:underline" [routerLink]="['/sources', hit.id]">{{ hit.untrusted.nameAsWritten }}</a></li>
          }
        </ul>
        @if (truncated()) {
          <p class="text-muted-foreground mt-2 text-sm">More matches than shown. Narrow the search.</p>
        }
      }
    }
  `,
})
export class SourcesPage {
  private readonly found = new PickerSearch(inject(ApiService), 'source');

  protected readonly hits = this.found.hits;
  protected readonly truncated = this.found.truncated;
  protected readonly failed = this.found.failed;

  protected search(event: Event | null, text: string): void {
    this.found.run(event, text);
  }
}
