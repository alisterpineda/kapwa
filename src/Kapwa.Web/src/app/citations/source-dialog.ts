import { Component, inject, signal } from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule } from '@angular/forms';
import { BrnDialogRef, injectBrnDialogContext } from '@spartan-ng/brain/dialog';
import { HlmAlert } from '@spartan-ng/helm/alert';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmDialogImports } from '@spartan-ng/helm/dialog';
import { HlmFieldImports } from '@spartan-ng/helm/field';
import { HlmInput } from '@spartan-ng/helm/input';
import { HlmSwitchImports } from '@spartan-ng/helm/switch';
import { HlmTextarea } from '@spartan-ng/helm/textarea';
import { dateFormsMessage } from './citation-form';
import { dateSpelling, readableDate } from '../core/dates';
import { EditService } from '../core/edit.service';
import { DateView } from '../core/models';
import { turnedPrivacy } from '../core/privacy';
import { EditDialog, trackChanges } from '../edit/dialog-changes';
import { DateInput } from '../edit/date-input';
import { SaveState, textOrNull } from '../edit/save-state';

/** A source's date as the dialog's box holds it. */
export interface SourceDate {
  date: string | null;
}

export interface SourceContext extends SourceDate {
  /** Absent for a source that does not exist yet. */
  sourceId?: string;
  title: string;
  notes: string | null;
  isPrivate: boolean;
}

/** The date of a source as read, for the dialog's context. */
export function sourceDateOf(source: { date?: DateView | null }): SourceDate {
  return { date: source.date?.normalized ?? null };
}

/**
 * Edits a source's title, date, notes and whether it is private, or makes a new one, and closes with the source's ID once the server has saved
 * it. Its holdings are added and changed on the source page.
 */
@Component({
  selector: 'app-source-dialog',
  imports: [DateInput, ReactiveFormsModule, HlmAlert, HlmButton, HlmFieldImports, HlmInput, HlmSwitchImports, HlmTextarea, HlmDialogImports],
  host: { class: 'grid gap-6' },
  template: `
    <hlm-dialog-header>
      <h2 hlmDialogTitle>{{ context.sourceId === undefined ? 'New source' : 'Edit source' }}</h2>
    </hlm-dialog-header>
    <form hlmFieldGroup novalidate [formGroup]="form" (submit)="save($event)">
      <hlm-field>
        <label hlmFieldLabel for="source-title">Title</label>
        <input hlmInput id="source-title" type="text" formControlName="title" [forceInvalid]="showBlankTitle()" />
        @if (showBlankTitle()) {
          <hlm-field-error forceShow>Enter a title.</hlm-field-error>
        }
      </hlm-field>
      <hlm-field>
        <label hlmFieldLabel for="source-date">Date</label>
        <app-date-input inputId="source-date" formControlName="date" />
      </hlm-field>
      <hlm-field>
        <label hlmFieldLabel for="source-notes">Notes</label>
        <textarea hlmTextarea id="source-notes" rows="3" formControlName="notes"></textarea>
      </hlm-field>
      <hlm-field orientation="horizontal">
        <hlm-field-content>
          <label hlmFieldLabel class="cursor-pointer" for="source-private">Private</label>
          <hlm-field-description>Only viewers, editors and admins see it, its citations and its files.</hlm-field-description>
        </hlm-field-content>
        <hlm-switch inputId="source-private" formControlName="isPrivate" />
      </hlm-field>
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
export class SourceDialog implements EditDialog {
  private readonly edits = inject(EditService);
  protected readonly ref = inject<BrnDialogRef<string>>(BrnDialogRef);
  protected readonly context = injectBrnDialogContext<SourceContext>();

  protected readonly form = new FormGroup({
    title: new FormControl(this.context.title, { nonNullable: true }),
    notes: new FormControl(this.context.notes ?? '', { nonNullable: true }),
    date: new FormControl(this.context.date ?? '', { nonNullable: true }),
    isPrivate: new FormControl(this.context.isPrivate, { nonNullable: true }),
  });

  /** Whether Save was pressed while the title is blank. */
  protected readonly showBlankTitle = signal(false);

  private readonly write = new SaveState();
  protected readonly saving = this.write.saving;
  protected readonly message = this.write.message;
  readonly changes = trackChanges(() => {
    const fields = this.form.getRawValue();
    return { ...fields, date: dateSpelling(fields.date) };
  }, this.write.saving);

  protected save(event: Event): void {
    event.preventDefault();
    const { title, notes, date, isPrivate } = this.form.getRawValue();
    const text = textOrNull(title);
    this.showBlankTitle.set(text === null);
    if (text === null) {
      return;
    }
    const dateText = textOrNull(date);
    if (dateText !== null && readableDate(dateText) === null) {
      this.message.set(dateFormsMessage);
      return;
    }
    const source = { title: text, notes: textOrNull(notes), date: dateText, ...turnedPrivacy(isPrivate, this.context.isPrivate) };
    const id = this.context.sourceId;
    if (id === undefined) {
      this.write.run(this.edits.createSource(source), ({ id: created }) => this.ref.close(created));
    } else {
      this.write.run(this.edits.updateSource(id, source), () => this.ref.close(id));
    }
  }
}
