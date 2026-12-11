import { Component, afterNextRender, inject, viewChild } from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule } from '@angular/forms';
import { BrnDialogRef, injectBrnDialogContext } from '@spartan-ng/brain/dialog';
import { HlmAlert } from '@spartan-ng/helm/alert';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmDialogImports, HlmDialogService } from '@spartan-ng/helm/dialog';
import { HlmInput } from '@spartan-ng/helm/input';
import { HlmLabel } from '@spartan-ng/helm/label';
import { dateFormsMessage } from './citation-form';
import { readableDate } from '../core/dates';
import { EditService } from '../core/edit.service';
import { DateView, HoldingView, SourceSave } from '../core/models';
import { DateInput } from '../edit/date-input';
import { askToConfirm } from '../edit/open-dialog';
import { SaveState, textOrNull } from '../edit/save-state';
import { HoldingInput, HoldingRows } from '../sources/holding-rows';

/** A source's date as the dialog's boxes hold it. */
export interface SourceDate {
  dateAsWritten: string | null;
  date: string | null;
}

export interface SourceContext extends SourceDate {
  /** Absent for a source that does not exist yet. */
  sourceId?: string;
  title: string;
  notes: string | null;
  holdings: HoldingInput[];
  /** The stored holdings and how many files each has, for the question before a save drops one; absent reads as none. */
  storedHoldings?: StoredHolding[];
}

/** A stored holding as the dialog needs it to warn before a save removes it. */
export interface StoredHolding {
  repositoryName: string;
  fileCount: number;
}

/** A source's stored holdings as the dialog's context takes them. */
export function storedHoldingsOf(holdings: HoldingView[]): StoredHolding[] {
  return holdings.map((h) => ({ repositoryName: h.untrusted.repositoryName, fileCount: h.files.length }));
}

/** The date of a source as read, for the dialog's context. */
export function sourceDateOf(source: { date?: DateView | null; untrusted: { dateAsWritten: string | null } }): SourceDate {
  return { dateAsWritten: source.untrusted.dateAsWritten, date: source.date?.normalized ?? null };
}

/** Edits a source's title, notes and holdings, or makes a new one. Closes with the source's ID once the server has saved it. */
@Component({
  selector: 'app-source-dialog',
  imports: [DateInput, ReactiveFormsModule, HoldingRows, HlmAlert, HlmButton, HlmInput, HlmLabel, HlmDialogImports],
  host: { class: 'grid gap-6' },
  template: `
    <hlm-dialog-header>
      <h2 hlmDialogTitle>{{ context.sourceId === undefined ? 'New source' : 'Edit source' }}</h2>
    </hlm-dialog-header>
    <form class="grid gap-6" novalidate [formGroup]="form" (submit)="save($event)">
      <div class="grid gap-2">
        <label hlmLabel for="source-title">Title</label>
        <input hlmInput id="source-title" type="text" formControlName="title" />
      </div>
      <div class="grid gap-2">
        <label hlmLabel for="source-date-as-written">Date, in the source's words</label>
        <input hlmInput id="source-date-as-written" type="text" formControlName="dateAsWritten" />
      </div>
      <div class="grid gap-2">
        <label hlmLabel for="source-date">Date</label>
        <app-date-input inputId="source-date" formControlName="date" />
      </div>
      <div class="grid gap-2">
        <span hlmLabel>Held at</span>
        <app-holding-rows />
      </div>
      <div class="grid gap-2">
        <label hlmLabel for="source-notes">Notes</label>
        <textarea hlmInput id="source-notes" rows="3" formControlName="notes"></textarea>
      </div>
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
export class SourceDialog {
  private readonly edits = inject(EditService);
  private readonly dialogs = inject(HlmDialogService);
  protected readonly ref = inject<BrnDialogRef<string>>(BrnDialogRef);
  protected readonly context = injectBrnDialogContext<SourceContext>();
  private readonly rows = viewChild.required(HoldingRows);

  protected readonly form = new FormGroup({
    title: new FormControl(this.context.title, { nonNullable: true }),
    notes: new FormControl(this.context.notes ?? '', { nonNullable: true }),
    dateAsWritten: new FormControl(this.context.dateAsWritten ?? '', { nonNullable: true }),
    date: new FormControl(this.context.date ?? '', { nonNullable: true }),
  });

  private readonly write = new SaveState();
  protected readonly saving = this.write.saving;
  protected readonly message = this.write.message;

  constructor() {
    afterNextRender(() => this.rows().set(this.context.holdings));
  }

  protected save(event: Event): void {
    event.preventDefault();
    const { title, notes, dateAsWritten, date } = this.form.getRawValue();
    const text = textOrNull(title);
    if (text === null) {
      this.message.set('Enter a title.');
      return;
    }
    const dateText = textOrNull(date);
    if (dateText !== null && readableDate(dateText) === null) {
      this.message.set(dateFormsMessage);
      return;
    }
    const problem = this.rows().problem();
    if (problem !== null) {
      this.message.set(problem);
      return;
    }
    const source = { title: text, notes: textOrNull(notes), dateAsWritten: textOrNull(dateAsWritten), date: dateText, holdings: this.rows().value() };
    const dropped = (this.context.storedHoldings ?? []).filter(
      (stored) => stored.fileCount > 0 && !source.holdings.some((row) => row.repositoryName === stored.repositoryName),
    );
    if (dropped.length === 0) {
      this.send(source);
      return;
    }
    const question = dropped
      .map((h) => `Saving will remove ${h.repositoryName} from this source, and its ${h.fileCount === 1 ? '1 file' : `${h.fileCount} files`} with it.`)
      .join(' ');
    askToConfirm(this.dialogs, { title: 'Remove repository', text: question, confirmLabel: 'Remove' }, () => this.send(source));
  }

  private send(source: SourceSave): void {
    const id = this.context.sourceId;
    if (id === undefined) {
      this.write.run(this.edits.createSource(source), ({ id: created }) => this.ref.close(created));
    } else {
      this.write.run(this.edits.updateSource(id, source), () => this.ref.close(id));
    }
  }
}
