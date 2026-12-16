import { Component, signal } from '@angular/core';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucidePlus } from '@ng-icons/lucide';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmFieldImports } from '@spartan-ng/helm/field';
import { HlmInput } from '@spartan-ng/helm/input';
import { Typeahead } from '../citations/typeahead';
import { noRepositoryMessage } from '../citations/citation-form';
import { HoldingView, NewHolding, SearchHit } from '../core/models';
import { textOrNull } from '../edit/save-state';

interface HoldingRow {
  key: number;
  repositoryName: string;
  chosen: boolean;
  note: string;
  url: string;
}

/** A stored holding as the rows start on it: its repository's name, its note and its link, each blank when not stored. */
export interface HoldingInput {
  repositoryName: string;
  note: string;
  url: string;
}

/** A source's stored holdings as the rows take them. */
export function holdingInputs(holdings: HoldingView[]): HoldingInput[] {
  return holdings.map((h) => ({ repositoryName: h.untrusted.repositoryName, note: h.untrusted.note ?? '', url: h.untrusted.url ?? '' }));
}

let nextKey = 0;

/**
 * The holdings of one source as rows, each a repository picked by searching or added by name, a note and a link. It
 * sends no write; the dialog around it asks for `value()` when the user saves.
 */
@Component({
  selector: 'app-holding-rows',
  imports: [Typeahead, NgIcon, HlmButton, HlmFieldImports, HlmInput],
  providers: [provideIcons({ lucidePlus })],
  template: `
    <div class="grid gap-2.5">
      @if (rows().length > 0) {
        <div class="divide-y divide-border/70 border-y border-border/70">
          @for (row of rows(); track row.key) {
            <div class="holding grid gap-3 py-3">
              <div class="flex items-end justify-between gap-2">
                <div class="grid min-w-0 flex-1 gap-1.5">
                  <app-typeahead
                    kind="repository"
                    label="Repository"
                    placeholder="Search repositories by name"
                    extra="New repository"
                    [text]="row.repositoryName"
                    (typed)="typed(row.key, $event)"
                    (picked)="picked(row.key, $event)"
                    (extraPicked)="added(row.key, $event)"
                  />
                  @if (!row.chosen && row.repositoryName.trim() !== '') {
                    <hlm-field-error forceShow>{{ noRepositoryMessage }}</hlm-field-error>
                  }
                </div>
                <button
                  hlmBtn
                  type="button"
                  variant="ghost"
                  size="sm"
                  class="text-muted-foreground hover:text-foreground shrink-0"
                  (click)="remove(row.key)"
                >
                  Remove
                </button>
              </div>
              <div class="grid gap-3 sm:grid-cols-2">
                <hlm-field>
                  <label hlmFieldLabel [for]="'holding-note-' + row.key">Note</label>
                  <input hlmInput type="text" [id]="'holding-note-' + row.key" [value]="row.note" (input)="noted(row.key, $event)" />
                </hlm-field>
                <hlm-field>
                  <label hlmFieldLabel [for]="'holding-url-' + row.key">Link</label>
                  <input hlmInput type="text" [id]="'holding-url-' + row.key" [value]="row.url" (input)="linked(row.key, $event)" />
                </hlm-field>
              </div>
            </div>
          }
        </div>
      }
      <div>
        <button hlmBtn type="button" variant="ghost" size="xs" class="text-muted-foreground hover:text-foreground -ml-2 gap-1" (click)="add()">
          <ng-icon name="lucidePlus" class="text-xs" aria-hidden="true" />
          <span>Add repository</span>
        </button>
      </div>
    </div>
  `,
})
export class HoldingRows {
  protected readonly noRepositoryMessage = noRepositoryMessage;
  protected readonly rows = signal<HoldingRow[]>([]);

  /** Starts the rows on holdings that are stored, each one chosen. */
  set(rows: HoldingInput[]): void {
    this.rows.set(rows.map((row) => ({ key: nextKey++, repositoryName: row.repositoryName, chosen: true, note: row.note, url: row.url })));
  }

  /** What to tell the user when a row has a name that is neither a stored repository nor added as new, or null. */
  problem(): string | null {
    return this.rows().some((row) => row.repositoryName.trim() !== '' && !row.chosen) ? noRepositoryMessage : null;
  }

  /** The chosen rows with a name, as holdings; blank rows are left out. */
  value(): NewHolding[] {
    return this.rows()
      .filter((row) => row.chosen && row.repositoryName.trim() !== '')
      .map((row) => ({ repositoryName: row.repositoryName.trim(), note: textOrNull(row.note), url: textOrNull(row.url) }));
  }

  protected add(): void {
    this.rows.update((rows) => [...rows, { key: nextKey++, repositoryName: '', chosen: false, note: '', url: '' }]);
  }

  protected remove(key: number): void {
    this.rows.update((rows) => rows.filter((row) => row.key !== key));
  }

  protected typed(key: number, repositoryName: string): void {
    this.change(key, { repositoryName, chosen: false });
  }

  protected picked(key: number, hit: SearchHit): void {
    this.change(key, { repositoryName: hit.untrusted.nameAsWritten ?? '', chosen: true });
  }

  protected added(key: number, repositoryName: string): void {
    this.change(key, { repositoryName, chosen: true });
  }

  protected noted(key: number, event: Event): void {
    this.change(key, { note: (event.target as HTMLInputElement).value });
  }

  protected linked(key: number, event: Event): void {
    this.change(key, { url: (event.target as HTMLInputElement).value });
  }

  private change(key: number, change: Partial<HoldingRow>): void {
    this.rows.update((rows) => rows.map((row) => (row.key === key ? { ...row, ...change } : row)));
  }
}
