import { NgTemplateOutlet } from '@angular/common';
import { Component, TemplateRef, computed, contentChild, input, output, signal } from '@angular/core';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmFieldImports } from '@spartan-ng/helm/field';
import { HlmInput } from '@spartan-ng/helm/input';
import { SearchHit } from '../core/models';
import { PickerSearch } from './picker-search';

/**
 * The find-or-describe part every picker of a record shares: a search box with its hits to choose from, and a switch
 * to describing a new record instead, unless the picker around it allows only a found one. The picker around it gives
 * the form for a new record as an `ng-template`, and reads `creating` and `chosen` to work out its value.
 */
@Component({
  selector: 'app-record-picker',
  imports: [NgTemplateOutlet, HlmButton, HlmFieldImports, HlmInput],
  template: `
    <div class="grid gap-3">
      @if (!creating()) {
        <hlm-field>
          <label hlmFieldLabel [for]="noun() + '-picker-search'">Find a {{ noun() }}</label>
          <div class="flex gap-2">
            <input
              #box
              hlmInput
              [id]="noun() + '-picker-search'"
              class="min-w-0 flex-1"
              type="search"
              [placeholder]="placeholder()"
              (keydown.enter)="found().run($event, box.value)"
            />
            <button hlmBtn type="button" variant="outline" (click)="found().run(null, box.value)">Search</button>
          </div>
          @if (found().failed()) {
            <hlm-field-error forceShow>The search failed. Try again.</hlm-field-error>
          }
        </hlm-field>
        @if (hits(); as hits) {
          @if (hits.length === 0) {
            <p class="text-muted-foreground text-sm">No {{ plural() }} match.</p>
          } @else {
            <ul class="divide-y divide-border">
              @for (hit of hits; track hit.id) {
                <li class="py-1">
                  <button
                    hlmBtn
                    type="button"
                    class="hit w-full justify-start"
                    [variant]="chosen()?.id === hit.id ? 'secondary' : 'ghost'"
                    size="sm"
                    [attr.aria-pressed]="chosen()?.id === hit.id"
                    (click)="choose(hit)"
                  >
                    {{ hit.untrusted.nameAsWritten ?? unnamed() }}
                  </button>
                </li>
              }
            </ul>
            @if (found().truncated()) {
              <p class="text-muted-foreground text-sm">More matches than shown. Narrow the search.</p>
            }
          }
        }
        @if (chosen(); as hit) {
          <p class="text-sm">Chosen: {{ hit.untrusted.nameAsWritten ?? unnamed() }}</p>
        }
        @if (describes()) {
          <div>
            <button hlmBtn type="button" variant="outline" size="sm" (click)="creating.set(true)">New {{ noun() }}</button>
          </div>
        }
      } @else {
        <ng-container [ngTemplateOutlet]="describe()" />
        <div>
          <button hlmBtn type="button" variant="outline" size="sm" (click)="creating.set(false)">Find an existing {{ noun() }}</button>
        </div>
      }
    </div>
  `,
})
export class RecordPicker {
  readonly found = input.required<PickerSearch>();
  /** The record's kind as the user reads it, in the singular and the plural: "person" and "people". */
  readonly noun = input.required<string>();
  readonly plural = input.required<string>();
  readonly placeholder = input.required<string>();
  /** What a hit with no name shows as. */
  readonly unnamed = input('');
  /** Whether the user may describe a new record; without it only a found one can be chosen. */
  readonly describes = input(true);
  /** The ID of a record left out of the hits, or null to show them all. */
  readonly except = input<string | null>(null);
  /** The hit the user pressed. */
  readonly picked = output<SearchHit>();

  /** The form that describes a new record. */
  protected readonly describe = contentChild.required(TemplateRef);

  /** Whether the user is describing a new record, not choosing a found one. */
  readonly creating = signal(false);
  readonly chosen = signal<SearchHit | null>(null);
  /** The hits of the last search but the one left out, or null before the first search answers. */
  protected readonly hits = computed(() => this.found().hits()?.filter((hit) => hit.id !== this.except()) ?? null);

  protected choose(hit: SearchHit): void {
    this.chosen.set(hit);
    this.picked.emit(hit);
  }
}
