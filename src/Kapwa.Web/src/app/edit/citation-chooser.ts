import { Component, ElementRef, OnDestroy, computed, inject, signal } from '@angular/core';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmInput } from '@spartan-ng/helm/input';
import { HlmLabel } from '@spartan-ng/helm/label';
import { ApiService } from '../core/api.service';
import { citationLocator } from '../core/locator';
import { CitationListItem } from '../core/models';
import { ComboboxList } from './combobox-list';
import { TypedSearch } from './picker-search';

let nextId = 0;

/**
 * Chooses the citation a new tie is cited by: a search box that finds citations by source title or by a name they
 * write, then the one chosen. It sends no write; the dialog around it asks for `value()` when the user saves.
 */
@Component({
  selector: 'app-citation-chooser',
  imports: [HlmButton, HlmInput, HlmLabel],
  host: { class: 'relative block', '(focusout)': 'onFocusOut($event)' },
  template: `
    <div class="grid gap-3">
      @if (chosen(); as citation) {
        <div class="grid gap-2">
          <span hlmLabel>Cited by</span>
          <div class="flex items-start gap-2">
            <div class="min-w-0 flex-1 text-sm">
              <span>{{ citation.untrusted.sourceTitle }}</span>
              @if (locator(citation); as where) {
                <span> · {{ where }}</span>
              }
              @if (citation.untrusted.names.length > 0) {
                <span class="text-muted-foreground block text-xs">{{ citation.untrusted.names.join(', ') }}</span>
              }
            </div>
            <button hlmBtn type="button" variant="outline" size="sm" (click)="remove()">Remove</button>
          </div>
        </div>
      } @else {
        <div class="grid gap-2">
          <label hlmLabel [for]="inputId">Cited by</label>
          <input
            hlmInput
            class="w-full"
            type="text"
            role="combobox"
            autocomplete="off"
            aria-autocomplete="list"
            placeholder="Search by source title or name"
            [id]="inputId"
            [value]="text()"
            [attr.aria-expanded]="open()"
            [attr.aria-controls]="open() ? listId : null"
            [attr.aria-activedescendant]="activeId()"
            (input)="onInput($event)"
            (keydown)="onKeydown($event)"
          />
        </div>
        @if (failed()) {
          <p class="text-destructive text-sm" role="alert">The search failed. Try again.</p>
        }
        @if (open()) {
          <ul
            role="listbox"
            [id]="listId"
            aria-label="Cited by"
            class="bg-popover text-popover-foreground absolute z-10 mt-1 max-h-64 w-full overflow-auto rounded-md border shadow-md"
            style="top: 100%"
          >
            @for (hit of hits(); track hit.citationId; let i = $index) {
              <li
                role="option"
                [id]="optionId(i)"
                class="cursor-pointer px-3 py-2 text-sm"
                [class.bg-accent]="active() === i"
                [attr.aria-selected]="active() === i"
                (mousedown)="$event.preventDefault()"
                (click)="choose(i)"
              >
                <span>{{ hit.untrusted.sourceTitle }}</span>
                @if (locator(hit); as where) {
                  <span> · {{ where }}</span>
                }
                @if (hit.untrusted.names.length > 0) {
                  <span class="text-muted-foreground block text-xs">{{ hit.untrusted.names.join(', ') }}</span>
                }
              </li>
            }
            @if (hits()?.length === 0) {
              <li class="text-muted-foreground px-3 py-2 text-sm">No citations match.</li>
            }
          </ul>
        }
      }
    </div>
  `,
})
export class CitationChooser implements OnDestroy {
  private readonly number = nextId++;
  protected readonly inputId = `citation-chooser-${this.number}`;
  protected readonly listId = `${this.inputId}-list`;

  private readonly api = inject(ApiService);
  private readonly search = new TypedSearch<CitationListItem>((q) => this.api.citations(q, 8));
  private readonly list = new ComboboxList(inject<ElementRef<HTMLElement>>(ElementRef).nativeElement);

  protected readonly text = signal('');
  protected readonly hits = this.search.hits;
  protected readonly failed = this.search.failed;
  protected readonly active = this.list.active;
  protected readonly chosen = signal<CitationListItem | null>(null);

  protected readonly locator = citationLocator;
  protected readonly open = computed(() => this.list.shown() && this.hits() !== null);
  protected readonly activeId = computed(() => (this.open() && this.active() >= 0 ? this.optionId(this.active()) : null));

  /** The citation chosen, or null while none is chosen. */
  value(): { citationId: string } | null {
    const citation = this.chosen();
    return citation ? { citationId: citation.citationId } : null;
  }

  ngOnDestroy(): void {
    this.search.cancel();
  }

  protected optionId(index: number): string {
    return `${this.listId}-${index}`;
  }

  protected onInput(event: Event): void {
    const text = (event.target as HTMLInputElement).value;
    this.text.set(text);
    this.active.set(-1);
    this.list.shown.set(text.trim().length >= 2);
    this.search.runSoon(text);
  }

  protected onKeydown(event: KeyboardEvent): void {
    this.list.keydown(event, this.open(), this.hits()?.length ?? 0, (index) => this.choose(index));
  }

  protected onFocusOut(event: FocusEvent): void {
    this.list.focusOut(event);
  }

  protected choose(index: number): void {
    const hit = this.hits()?.[index];
    if (!hit) {
      return;
    }
    this.search.cancel();
    this.list.close();
    this.chosen.set(hit);
  }

  protected remove(): void {
    this.chosen.set(null);
    this.text.set('');
    this.search.clear();
  }
}
