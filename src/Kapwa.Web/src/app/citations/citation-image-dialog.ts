import { Component, inject } from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule } from '@angular/forms';
import { BrnDialogRef, injectBrnDialogContext } from '@spartan-ng/brain/dialog';
import { HlmAlert } from '@spartan-ng/helm/alert';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmDialogImports } from '@spartan-ng/helm/dialog';
import { HlmFieldImports } from '@spartan-ng/helm/field';
import { HlmInput } from '@spartan-ng/helm/input';
import { HlmNativeSelectImports } from '@spartan-ng/helm/native-select';
import { EditService } from '../core/edit.service';
import { fileTypeLabel, formatBytes } from '../core/files';
import { MediaView } from '../core/models';
import { EditDialog, trackChanges } from '../edit/dialog-changes';
import { SaveState, textOrNull } from '../edit/save-state';
import { ImageCopy, ImageDimensions, PendingImage } from './image-viewer';

export type CitationImageDialogContext =
  | { kind: 'stored'; media: MediaView; copies: ImageCopy[]; dimensions: ImageDimensions | null }
  | { kind: 'pending'; pending: PendingImage; dimensions: ImageDimensions | null };

export type CitationImageDialogResult = true | { name: string | null };

/**
 * Edits a citation image's name and, on a stored citation with copies, the repository copy it was taken from.
 * A stored image saves via the server and closes with `true`; a pending image on a new citation closes with the new name.
 */
@Component({
  selector: 'app-citation-image-dialog',
  imports: [ReactiveFormsModule, HlmAlert, HlmButton, HlmDialogImports, HlmFieldImports, HlmInput, HlmNativeSelectImports],
  host: { class: 'grid gap-6' },
  template: `
    <hlm-dialog-header>
      <h2 hlmDialogTitle>Image details</h2>
      @if (detailsLine) {
        <p hlmDialogDescription class="break-all">{{ detailsLine }}</p>
      }
    </hlm-dialog-header>
    <form hlmFieldGroup novalidate [formGroup]="form" (submit)="save($event)">
      <hlm-field>
        <label hlmFieldLabel for="citation-image-name">Name</label>
        <input
          hlmInput
          id="citation-image-name"
          type="text"
          maxlength="512"
          formControlName="name"
          [placeholder]="originalFileName ?? 'Image name'"
        />
        @if (originalFileName) {
          <hlm-field-description>Leave blank to use the original file name.</hlm-field-description>
        }
      </hlm-field>
      @if (copies.length > 0) {
        <hlm-field>
          <label hlmFieldLabel for="citation-image-copy">Came from</label>
          <hlm-native-select selectId="citation-image-copy" data-image-copy formControlName="citationHoldingId">
            <option hlmNativeSelectOption value="">Not said</option>
            @for (copy of copies; track copy.id) {
              <option hlmNativeSelectOption [value]="copy.id">{{ copy.name }}</option>
            }
          </hlm-native-select>
          <hlm-field-description>The repository copy of this citation the image was taken from.</hlm-field-description>
        </hlm-field>
      }
      @if (message(); as text) {
        <div hlmAlert variant="destructive" role="alert">{{ text }}</div>
      }
      <hlm-dialog-footer>
        <button hlmBtn type="button" variant="outline" [disabled]="saving()" (click)="ref.close(undefined)">Cancel</button>
        <button hlmBtn type="submit" [disabled]="saving()">Save</button>
      </hlm-dialog-footer>
    </form>
  `,
})
export class CitationImageDialog implements EditDialog {
  private readonly edits = inject(EditService);
  protected readonly ref = inject<BrnDialogRef<CitationImageDialogResult>>(BrnDialogRef);
  protected readonly context = injectBrnDialogContext<CitationImageDialogContext>();

  protected readonly copies: ImageCopy[] = this.context.kind === 'stored' ? this.context.copies : [];
  protected readonly originalFileName: string | null =
    this.context.kind === 'stored'
      ? this.context.media.untrusted.originalFileName
      : this.context.pending.file.name || null;

  protected readonly detailsLine: string = (() => {
    const parts: string[] = [];
    if (this.context.kind === 'stored') {
      if (this.originalFileName) {
        parts.push(`Uploaded as ${this.originalFileName}`);
      }
      parts.push(fileTypeLabel(this.context.media.contentType));
      parts.push(formatBytes(this.context.media.byteSize));
    } else {
      if (this.originalFileName) {
        parts.push(this.originalFileName);
      }
      parts.push(fileTypeLabel(this.context.pending.file.type));
      parts.push(formatBytes(this.context.pending.file.size));
    }
    if (this.context.dimensions) {
      parts.push(`${this.context.dimensions.width} × ${this.context.dimensions.height}`);
    }
    return parts.join(' · ');
  })();

  protected readonly form = new FormGroup({
    name: new FormControl(this.initialName(), { nonNullable: true }),
    citationHoldingId: new FormControl(
      this.context.kind === 'stored' ? (this.context.media.citationHoldingId ?? '') : '',
      { nonNullable: true },
    ),
  });

  private readonly write = new SaveState();
  protected readonly saving = this.write.saving;
  protected readonly message = this.write.message;
  readonly changes = trackChanges(() => this.form.getRawValue(), this.write.saving);

  private initialName(): string {
    if (this.context.kind === 'pending') {
      return this.context.pending.name ?? '';
    }
    const { name, originalFileName } = this.context.media.untrusted;
    return name && name !== originalFileName ? name : '';
  }

  protected save(event: Event): void {
    event.preventDefault();
    const { name, citationHoldingId } = this.form.getRawValue();
    const cleaned = textOrNull(name);
    if (this.context.kind === 'pending') {
      const custom = cleaned && cleaned !== this.originalFileName ? cleaned : null;
      this.ref.close({ name: custom });
      return;
    }
    const copyId = this.copies.length > 0 ? (citationHoldingId || null) : this.context.media.citationHoldingId;
    this.write.run(
      this.edits.updateCitationImage(this.context.media.mediaId, cleaned, copyId),
      () => this.ref.close(true),
    );
  }
}
