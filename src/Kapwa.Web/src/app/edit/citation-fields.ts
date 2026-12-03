import { Component, input } from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule } from '@angular/forms';
import { HlmInput } from '@spartan-ng/helm/input';
import { HlmLabel } from '@spartan-ng/helm/label';
import { HlmNativeSelectImports } from '@spartan-ng/helm/native-select';
import { label } from '../core/labels';
import { CitationView, NewCitationFields } from '../core/models';
import { folioSides } from '../core/vocabulary';
import { textOrNull } from './save-state';

const externalIdSystem = 'familysearch';

/**
 * The locator fields of a citation: book, folio, folio side, entry number, film, image number, URL, access date,
 * FamilySearch record ID and notes. It holds no Save button and sends nothing; the page around it asks for `value()`.
 */
@Component({
  selector: 'app-citation-fields',
  imports: [ReactiveFormsModule, HlmInput, HlmLabel, HlmNativeSelectImports],
  template: `
    <div class="grid gap-4" [formGroup]="form">
      @if (recordIdField()) {
        <p class="text-muted-foreground text-sm">An entry needs a FamilySearch record ID, or all of film, image number and entry number.</p>
      }
      <div class="grid gap-4 sm:grid-cols-2">
        <div class="grid gap-2">
          <label hlmLabel for="citation-book">Book</label>
          <input hlmInput id="citation-book" type="text" formControlName="book" />
        </div>
        <div class="grid gap-2">
          <label hlmLabel for="citation-folio">Folio</label>
          <input hlmInput id="citation-folio" type="text" formControlName="folio" />
        </div>
        <div class="grid gap-2">
          <label hlmLabel for="citation-folio-side">Folio side</label>
          <hlm-native-select selectId="citation-folio-side" formControlName="folioSide">
            <option hlmNativeSelectOption value=""></option>
            @for (side of sides; track side) {
              <option hlmNativeSelectOption [value]="side">{{ label(side) }}</option>
            }
          </hlm-native-select>
        </div>
        <div class="grid gap-2">
          <label hlmLabel for="citation-entry-number">Entry number</label>
          <input hlmInput id="citation-entry-number" type="text" formControlName="entryNumber" />
        </div>
        <div class="grid gap-2">
          <label hlmLabel for="citation-film">Film</label>
          <input hlmInput id="citation-film" type="text" formControlName="film" />
        </div>
        <div class="grid gap-2">
          <label hlmLabel for="citation-image-number">Image number</label>
          <input hlmInput id="citation-image-number" type="text" formControlName="imageNumber" />
        </div>
        <div class="grid gap-2">
          <label hlmLabel for="citation-url">URL</label>
          <input hlmInput id="citation-url" type="text" formControlName="url" />
        </div>
        <div class="grid gap-2">
          <label hlmLabel for="citation-access-date">Access date</label>
          <input hlmInput id="citation-access-date" type="date" formControlName="accessDate" />
        </div>
      </div>
      @if (recordIdField()) {
        <div class="grid gap-2">
          <label hlmLabel for="citation-record-id">FamilySearch record ID</label>
          <input hlmInput id="citation-record-id" type="text" formControlName="recordId" />
        </div>
      }
      <div class="grid gap-2">
        <label hlmLabel for="citation-notes">Notes</label>
        <textarea hlmInput id="citation-notes" rows="3" formControlName="notes"></textarea>
      </div>
    </div>
  `,
})
export class CitationFields {
  /** Whether the FamilySearch record ID box is shown. An entry that exists keeps the ID it has. */
  readonly recordIdField = input(true);
  protected readonly label = label;
  protected readonly sides = folioSides;

  protected readonly form = new FormGroup({
    book: new FormControl('', { nonNullable: true }),
    folio: new FormControl('', { nonNullable: true }),
    folioSide: new FormControl('', { nonNullable: true }),
    entryNumber: new FormControl('', { nonNullable: true }),
    film: new FormControl('', { nonNullable: true }),
    imageNumber: new FormControl('', { nonNullable: true }),
    url: new FormControl('', { nonNullable: true }),
    accessDate: new FormControl('', { nonNullable: true }),
    recordId: new FormControl('', { nonNullable: true }),
    notes: new FormControl('', { nonNullable: true }),
  });

  /** Fills the boxes with what an entry holds now. */
  fill(citation: CitationView): void {
    const u = citation.untrusted;
    this.form.patchValue({
      book: u.book ?? '',
      folio: u.folio ?? '',
      folioSide: citation.folioSide ?? '',
      entryNumber: u.entryNumber ?? '',
      film: u.film ?? '',
      imageNumber: u.imageNumber ?? '',
      url: u.url ?? '',
      accessDate: citation.accessDate ?? '',
      notes: u.notes ?? '',
    });
  }

  /** The fields the user filled in. A box or select left blank is left out. */
  value(): NewCitationFields {
    const v = this.form.getRawValue();
    const fields: NewCitationFields = {};
    const set = <K extends Exclude<keyof NewCitationFields, 'externalId'>>(key: K, text: string): void => {
      const value = textOrNull(text);
      if (value !== null) {
        fields[key] = value;
      }
    };
    set('book', v.book);
    set('folio', v.folio);
    set('folioSide', v.folioSide);
    set('entryNumber', v.entryNumber);
    set('film', v.film);
    set('imageNumber', v.imageNumber);
    set('url', v.url);
    set('accessDate', v.accessDate);
    set('notes', v.notes);
    const recordId = textOrNull(v.recordId);
    if (recordId !== null) {
      fields.externalId = { system: externalIdSystem, value: recordId };
    }
    return fields;
  }
}
