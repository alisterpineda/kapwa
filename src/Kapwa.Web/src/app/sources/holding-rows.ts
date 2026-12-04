import { Component, signal } from '@angular/core';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmInput } from '@spartan-ng/helm/input';
import { HlmLabel } from '@spartan-ng/helm/label';
import { Typeahead } from '../citations/typeahead';
import { noRepositoryMessage } from '../citations/citation-form';
import { NewHolding, SearchHit } from '../core/models';
import { textOrNull } from '../edit/save-state';

interface HoldingRow {
  key: number;
  repositoryName: string;
  chosen: boolean;
  note: string;
}

let nextKey = 0;

/**
 * The holdings of one source as rows, each a repository picked by searching or added by name, and a note. It sends no
 * write; the dialog around it asks for `value()` when the user saves.
 */
@Component({
  selector: 'app-holding-rows',
  imports: [Typeahead, HlmButton, HlmInput, HlmLabel],
  template: `
    <div class="grid gap-4">
      @for (row of rows(); track row.key) {
        <div class="holding grid gap-2">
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
            <p class="text-destructive text-sm" role="alert">{{ noRepositoryMessage }}</p>
          }
          <label hlmLabel [for]="'holding-note-' + row.key">Note</label>
          <input hlmInput type="text" [id]="'holding-note-' + row.key" [value]="row.note" (input)="noted(row.key, $event)" />
          <div>
            <button hlmBtn type="button" variant="outline" size="sm" (click)="remove(row.key)">Remove</button>
          </div>
        </div>
      }
      <div>
        <button hlmBtn type="button" variant="outline" size="sm" (click)="add()">Add repository</button>
      </div>
    </div>
  `,
})
export class HoldingRows {
  protected readonly noRepositoryMessage = noRepositoryMessage;
  protected readonly rows = signal<HoldingRow[]>([]);

  /** Starts the rows on holdings that are stored, each one chosen. */
  set(rows: { repositoryName: string; note: string }[]): void {
    this.rows.set(rows.map((row) => ({ key: nextKey++, repositoryName: row.repositoryName, chosen: true, note: row.note })));
  }

  /** What to tell the user when a row has a name that is neither a stored repository nor added as new, or null. */
  problem(): string | null {
    return this.rows().some((row) => row.repositoryName.trim() !== '' && !row.chosen) ? noRepositoryMessage : null;
  }

  /** The chosen rows with a name, as holdings; blank rows are left out. */
  value(): NewHolding[] {
    return this.rows()
      .filter((row) => row.chosen && row.repositoryName.trim() !== '')
      .map((row) => ({ repositoryName: row.repositoryName.trim(), note: textOrNull(row.note) }));
  }

  protected add(): void {
    this.rows.update((rows) => [...rows, { key: nextKey++, repositoryName: '', chosen: false, note: '' }]);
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

  private change(key: number, change: Partial<HoldingRow>): void {
    this.rows.update((rows) => rows.map((row) => (row.key === key ? { ...row, ...change } : row)));
  }
}
