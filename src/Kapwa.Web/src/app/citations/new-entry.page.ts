import { Component, inject, signal, viewChild } from '@angular/core';
import { Router } from '@angular/router';
import { HlmAlert } from '@spartan-ng/helm/alert';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmInput } from '@spartan-ng/helm/input';
import { HlmLabel } from '@spartan-ng/helm/label';
import { catchError, map, of, switchMap } from 'rxjs';
import { EditService } from '../core/edit.service';
import { CitationFields } from '../edit/citation-fields';
import { SaveState } from '../edit/save-state';
import { SourcePicker } from '../edit/source-picker';

/** The page that creates an entry under a source, takes its image, and then opens its page. */
@Component({
  imports: [SourcePicker, CitationFields, HlmAlert, HlmButton, HlmInput, HlmLabel],
  template: `
    <h1 class="mb-4 text-2xl font-semibold">New entry</h1>
    <form class="grid max-w-xl gap-6" novalidate (submit)="save($event)">
      <fieldset class="grid gap-3">
        <legend class="mb-1 text-sm font-medium">Source</legend>
        <app-source-picker />
        @if (noSource()) {
          <p class="text-destructive text-sm" role="alert">Choose a source or describe a new one.</p>
        }
      </fieldset>
      <app-citation-fields />
      <div class="grid gap-2">
        <label hlmLabel for="entry-image">Image</label>
        <input
          hlmInput
          id="entry-image"
          type="file"
          accept="image/jpeg,image/png,image/webp"
          (change)="chooseFile($event)"
        />
      </div>
      @if (message(); as text) {
        <div hlmAlert variant="destructive" role="alert">{{ text }}</div>
      }
      <div>
        <button hlmBtn type="submit" [disabled]="saving()">Save</button>
      </div>
    </form>
  `,
})
export class NewEntryPage {
  private readonly edits = inject(EditService);
  private readonly router = inject(Router);
  private readonly source = viewChild.required(SourcePicker);
  private readonly fields = viewChild.required(CitationFields);
  private file: File | null = null;

  private readonly write = new SaveState();
  protected readonly saving = this.write.saving;
  protected readonly message = this.write.message;
  protected readonly noSource = signal(false);

  protected chooseFile(event: Event): void {
    this.file = (event.target as HTMLInputElement).files?.item(0) ?? null;
  }

  protected save(event: Event): void {
    event.preventDefault();
    const source = this.source().value();
    this.noSource.set(source === null);
    if (!source) {
      return;
    }
    const file = this.file;
    const request = this.edits.createCitation({ ...source, citation: this.fields().value() }).pipe(
      switchMap(({ id }) =>
        file
          ? this.edits.uploadMedia(id, file).pipe(
              map(() => ({ id, imageFailed: false })),
              catchError(() => of({ id, imageFailed: true })),
            )
          : of({ id, imageFailed: false }),
      ),
    );
    this.write.run(
      request,
      ({ id, imageFailed }) =>
        void this.router.navigate(['/citations', id], imageFailed ? { queryParams: { imageFailed: 1 } } : {}),
    );
  }
}
