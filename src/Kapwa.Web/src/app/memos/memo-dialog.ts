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
import { dateFormsMessage, dateSpelling, readableDate } from '../core/dates';
import { EditService } from '../core/edit.service';
import { label } from '../core/labels';
import { MemoDetails, MemoTarget, MemoView } from '../core/models';
import { turnedPrivacy } from '../core/privacy';
import { memoStates } from '../core/vocabulary';
import { EditDialog, trackChanges } from '../edit/dialog-changes';
import { DateInput } from '../edit/date-input';
import { SaveState, textOrNull } from '../edit/save-state';
import { citationName, citationsByNumber } from './memo-lines';

/** The memo being edited, or nothing for a new one, which is linked to `links` as it is created. */
export interface MemoContext {
  memo?: MemoView;
  links?: MemoTarget[];
}

/**
 * Creates a memo, or edits its title, state, date, text and whether it is private. Closes with the memo's ID once the server has
 * saved it, which is the new memo's ID for a new one.
 */
@Component({
  selector: 'app-memo-dialog',
  imports: [DateInput, ReactiveFormsModule, HlmAlert, HlmButton, HlmFieldImports, HlmInput, HlmNativeSelectImports, HlmSwitchImports, HlmTextarea, HlmDialogImports],
  host: { class: 'grid gap-6' },
  template: `
    <hlm-dialog-header>
      <h2 hlmDialogTitle>{{ context.memo ? 'Edit memo' : 'New memo' }}</h2>
    </hlm-dialog-header>
    <form hlmFieldGroup novalidate [formGroup]="form" (submit)="save($event)">
      <hlm-field>
        <label hlmFieldLabel for="memo-title">Title</label>
        <input hlmInput id="memo-title" type="text" formControlName="title" [forceInvalid]="showBlankTitle()" />
        @if (showBlankTitle()) {
          <hlm-field-error forceShow>Enter a title.</hlm-field-error>
        }
      </hlm-field>
      <div class="grid items-start gap-4 sm:grid-cols-[10rem_minmax(0,1fr)]">
        <hlm-field>
          <label hlmFieldLabel for="memo-state">State</label>
          <hlm-native-select selectId="memo-state" formControlName="state">
            <option hlmNativeSelectOption value="">No state</option>
            @for (state of states; track state) {
              <option hlmNativeSelectOption [value]="state">{{ label(state) }}</option>
            }
          </hlm-native-select>
        </hlm-field>
        <hlm-field>
          <label hlmFieldLabel for="memo-date">Date</label>
          <app-date-input inputId="memo-date" formControlName="date" />
        </hlm-field>
      </div>
      <hlm-field>
        <label hlmFieldLabel for="memo-text">Text</label>
        <textarea hlmTextarea id="memo-text" rows="10" class="min-h-[calc(10lh+1rem)]" formControlName="text"></textarea>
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
          <label hlmFieldLabel class="cursor-pointer" for="memo-private">Private</label>
          <hlm-field-description>Only viewers, editors and admins see it.</hlm-field-description>
        </hlm-field-content>
        <hlm-switch inputId="memo-private" formControlName="isPrivate" />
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
export class MemoDialog implements EditDialog {
  private readonly edits = inject(EditService);
  protected readonly ref = inject<BrnDialogRef<string>>(BrnDialogRef);
  protected readonly context = injectBrnDialogContext<MemoContext>();

  protected readonly states = memoStates;
  protected readonly label = label;
  protected readonly citationName = citationName;
  protected readonly citations = citationsByNumber(this.context.memo);

  protected readonly form = new FormGroup({
    title: new FormControl(this.context.memo?.untrusted.title ?? '', { nonNullable: true }),
    state: new FormControl(this.context.memo?.state ?? '', { nonNullable: true }),
    date: new FormControl(this.context.memo?.date ?? '', { nonNullable: true }),
    text: new FormControl(this.context.memo?.untrusted.text ?? '', { nonNullable: true }),
    isPrivate: new FormControl(this.context.memo?.isPrivate ?? false, { nonNullable: true }),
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
    const memo = this.context.memo;
    const privacy = turnedPrivacy(isPrivate, memo?.isPrivate ?? false);
    const details: MemoDetails = { title, text: textOrNull(text), date, state: textOrNull(state), ...privacy };
    if (memo) {
      this.write.run(this.edits.updateMemo(memo.id, details), () => this.ref.close(memo.id));
    } else {
      this.write.run(this.edits.createMemo(details, this.context.links), ({ id }) => this.ref.close(id));
    }
  }
}
