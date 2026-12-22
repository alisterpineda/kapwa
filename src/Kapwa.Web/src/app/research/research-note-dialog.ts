import { Component, inject, signal } from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule } from '@angular/forms';
import { BrnDialogRef, injectBrnDialogContext } from '@spartan-ng/brain/dialog';
import { HlmAlert } from '@spartan-ng/helm/alert';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmDialogImports } from '@spartan-ng/helm/dialog';
import { HlmFieldImports } from '@spartan-ng/helm/field';
import { HlmInput } from '@spartan-ng/helm/input';
import { HlmNativeSelectImports } from '@spartan-ng/helm/native-select';
import { HlmSwitchImports } from '@spartan-ng/helm/switch';
import { HlmTextarea } from '@spartan-ng/helm/textarea';
import { dateFormsMessage, readableDate } from '../core/dates';
import { EditService } from '../core/edit.service';
import { label } from '../core/labels';
import { ResearchNoteDetails, ResearchNoteTarget, ResearchNoteView } from '../core/models';
import { turnedPrivacy } from '../core/privacy';
import { researchNoteStates } from '../core/vocabulary';
import { DateInput } from '../edit/date-input';
import { SaveState, textOrNull } from '../edit/save-state';
import { citationName, citationsByNumber } from './research-lines';

/** The note being edited, or nothing for a new one, which is linked to `links` as it is created. */
export interface ResearchNoteContext {
  note?: ResearchNoteView;
  links?: ResearchNoteTarget[];
}

/**
 * Creates a research note, or edits its title, state, date, text and whether it is private. Closes with the note's ID once the server has
 * saved it, which is the new note's ID for a new one.
 */
@Component({
  selector: 'app-research-note-dialog',
  imports: [DateInput, ReactiveFormsModule, HlmAlert, HlmButton, HlmFieldImports, HlmInput, HlmNativeSelectImports, HlmSwitchImports, HlmTextarea, HlmDialogImports],
  host: { class: 'grid gap-6' },
  template: `
    <hlm-dialog-header>
      <h2 hlmDialogTitle>{{ context.note ? 'Edit research note' : 'New research note' }}</h2>
    </hlm-dialog-header>
    <form hlmFieldGroup novalidate [formGroup]="form" (submit)="save($event)">
      <hlm-field>
        <label hlmFieldLabel for="research-note-title">Title</label>
        <input hlmInput id="research-note-title" type="text" formControlName="title" [forceInvalid]="showBlankTitle()" />
        @if (showBlankTitle()) {
          <hlm-field-error forceShow>Enter a title.</hlm-field-error>
        }
      </hlm-field>
      <div class="grid items-start gap-4 sm:grid-cols-[10rem_minmax(0,1fr)]">
        <hlm-field>
          <label hlmFieldLabel for="research-note-state">State</label>
          <hlm-native-select selectId="research-note-state" formControlName="state">
            <option hlmNativeSelectOption value="">No state</option>
            @for (state of states; track state) {
              <option hlmNativeSelectOption [value]="state">{{ label(state) }}</option>
            }
          </hlm-native-select>
        </hlm-field>
        <hlm-field>
          <label hlmFieldLabel for="research-note-date">Date</label>
          <app-date-input inputId="research-note-date" formControlName="date" />
        </hlm-field>
      </div>
      <hlm-field>
        <label hlmFieldLabel for="research-note-text">Text</label>
        <textarea hlmTextarea id="research-note-text" rows="10" class="min-h-[calc(10lh+1rem)]" formControlName="text"></textarea>
        @if (citations.length > 0) {
          <p hlmFieldDescription>Type [{{ citations[0].number }}] to point to citation {{ citations[0].number }}.</p>
          <ul class="citations space-y-1 text-sm text-muted-foreground">
            @for (citation of citations; track citation.linkId) {
              <li class="flex items-baseline gap-2">
                <span class="w-8 shrink-0 tabular-nums">[{{ citation.number }}]</span>
                <span class="min-w-0"> {{ citationName(citation) }}</span>
              </li>
            }
          </ul>
        }
      </hlm-field>
      <hlm-field orientation="horizontal">
        <hlm-field-content>
          <label hlmFieldLabel class="cursor-pointer" for="research-note-private">Private</label>
          <hlm-field-description>Only editors and admins see it.</hlm-field-description>
        </hlm-field-content>
        <hlm-switch inputId="research-note-private" formControlName="isPrivate" />
      </hlm-field>
      @if (message(); as text) {
        <div hlmAlert variant="destructive" role="alert">{{ text }}</div>
      }
      <hlm-dialog-footer>
        <button hlmBtn type="button" variant="outline" (click)="ref.close(undefined)">Cancel</button>
        <button hlmBtn type="submit" [disabled]="saving()">Save</button>
      </hlm-dialog-footer>
    </form>
  `,
})
export class ResearchNoteDialog {
  private readonly edits = inject(EditService);
  protected readonly ref = inject<BrnDialogRef<string>>(BrnDialogRef);
  protected readonly context = injectBrnDialogContext<ResearchNoteContext>();

  protected readonly states = researchNoteStates;
  protected readonly label = label;
  protected readonly citationName = citationName;
  protected readonly citations = citationsByNumber(this.context.note);

  protected readonly form = new FormGroup({
    title: new FormControl(this.context.note?.untrusted.title ?? '', { nonNullable: true }),
    state: new FormControl(this.context.note?.state ?? '', { nonNullable: true }),
    date: new FormControl(this.context.note?.date ?? '', { nonNullable: true }),
    text: new FormControl(this.context.note?.untrusted.text ?? '', { nonNullable: true }),
    isPrivate: new FormControl(this.context.note?.isPrivate ?? false, { nonNullable: true }),
  });

  /** Whether Save was pressed while the title is blank. */
  protected readonly showBlankTitle = signal(false);

  private readonly write = new SaveState();
  protected readonly saving = this.write.saving;
  protected readonly message = this.write.message;

  protected save(event: Event): void {
    event.preventDefault();
    const { title: typed, state, date: typedDate, text, isPrivate } = this.form.getRawValue();
    const title = textOrNull(typed);
    this.showBlankTitle.set(title === null);
    if (title === null) {
      return;
    }
    const date = textOrNull(typedDate);
    if (date !== null && readableDate(date) === null) {
      this.message.set(dateFormsMessage);
      return;
    }
    const note = this.context.note;
    const privacy = turnedPrivacy(isPrivate, note?.isPrivate ?? false);
    const details: ResearchNoteDetails = { title, text: textOrNull(text), date, state: textOrNull(state), ...privacy };
    if (note) {
      this.write.run(this.edits.updateResearchNote(note.id, details), () => this.ref.close(note.id));
    } else {
      this.write.run(this.edits.createResearchNote(details, this.context.links), ({ id }) => this.ref.close(id));
    }
  }
}
