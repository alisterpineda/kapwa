import { Component, inject, signal, viewChild } from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule } from '@angular/forms';
import { HlmInput } from '@spartan-ng/helm/input';
import { HlmLabel } from '@spartan-ng/helm/label';
import { ApiService } from '../core/api.service';
import { NewSource } from '../core/models';
import { PickerSearch } from './picker-search';
import { RecordPicker } from './record-picker';
import { textOrNull } from './save-state';

/**
 * Picks a source: one a search finds, or a new one the user describes. It sends no write; the page around it asks for
 * `value()` when the user saves.
 */
@Component({
  selector: 'app-source-picker',
  imports: [ReactiveFormsModule, RecordPicker, HlmInput, HlmLabel],
  template: `
    <app-record-picker [found]="found" noun="source" plural="sources" placeholder="Search sources by title">
      <ng-template>
        <div class="grid gap-4" [formGroup]="form">
          <div class="grid gap-2">
            <label hlmLabel for="source-title">Title</label>
            <input hlmInput id="source-title" type="text" formControlName="title" />
            @if (showBlankTitle()) {
              <p class="text-destructive text-sm" role="alert">Enter the source's title.</p>
            }
          </div>
          <div class="grid gap-2">
            <label hlmLabel for="source-repository">Repository name</label>
            <input hlmInput id="source-repository" type="text" formControlName="repositoryName" />
          </div>
          <div class="grid gap-2">
            <label hlmLabel for="source-notes">Source notes</label>
            <textarea hlmInput id="source-notes" rows="3" formControlName="notes"></textarea>
          </div>
        </div>
      </ng-template>
    </app-record-picker>
  `,
})
export class SourcePicker {
  protected readonly found = new PickerSearch(inject(ApiService), 'source');
  private readonly picker = viewChild.required(RecordPicker);
  protected readonly showBlankTitle = signal(false);

  protected readonly form = new FormGroup({
    title: new FormControl('', { nonNullable: true }),
    repositoryName: new FormControl('', { nonNullable: true }),
    notes: new FormControl('', { nonNullable: true }),
  });

  /** The source the user chose or described, or null while none is: nothing chosen, or a new source with no title. */
  value(): { sourceId: string } | { source: NewSource } | null {
    if (!this.picker().creating()) {
      const hit = this.picker().chosen();
      return hit ? { sourceId: hit.id } : null;
    }
    const v = this.form.getRawValue();
    const title = textOrNull(v.title);
    this.showBlankTitle.set(title === null);
    if (title === null) {
      return null;
    }
    const repositoryName = textOrNull(v.repositoryName);
    const notes = textOrNull(v.notes);
    return { source: { title, ...(repositoryName ? { repositoryName } : {}), ...(notes ? { notes } : {}) } };
  }
}
