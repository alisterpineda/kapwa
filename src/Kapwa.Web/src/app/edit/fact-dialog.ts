import { Component, afterNextRender, inject, viewChild } from '@angular/core';
import { ReactiveFormsModule } from '@angular/forms';
import { BrnDialogRef, injectBrnDialogContext } from '@spartan-ng/brain/dialog';
import { HlmAlert } from '@spartan-ng/helm/alert';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmDialogImports, HlmDialogService } from '@spartan-ng/helm/dialog';
import { EditService } from '../core/edit.service';
import { CitationLinkView, FactView } from '../core/models';
import { FactBox, factBoxes, maritalStatuses } from '../core/vocabulary';
import { ConfirmContext } from './confirm-dialog';
import { DialogCitations } from './dialog-citations';
import { FactFields, factFieldsForm } from './fact-fields';
import { SavesWhileOpen, confirmRemovalIn } from './open-dialog';
import { SaveState, textOrNull } from './save-state';

/** What the user confirms before a fact is removed. */
export const removeFactPrompt: ConfirmContext = {
  title: 'Remove fact',
  text: 'Remove this fact? Its citation links are removed with it.',
  confirmLabel: 'Remove',
};

export interface FactContext {
  factId: string;
  /** The fact's type, which decides whether the value is a text box or the marital statuses. */
  type: string;
  /** What the fact is called in the dialog's title, as the page that opens it words it, such as "Baptism of a child". */
  title: string;
  value: string | null;
  dateAsWritten: string | null;
  /** The date as the server words it, which is what the date box takes. */
  date: string | null;
  placeAsWritten: string | null;
  place: { id: string; name: string } | null;
  notes: string | null;
  /**
   * The fact's citation links. When given, the dialog lists them to be edited or removed, and offers to remove the
   * fact.
   */
  citations?: CitationLinkView[];
}

/** What the dialog starts from for a fact the page holds, called by the title given. */
export function factContext(fact: FactView, title: string): FactContext {
  return {
    factId: fact.id,
    type: fact.type,
    title,
    value: fact.untrusted.value,
    dateAsWritten: fact.untrusted.dateAsWritten,
    date: fact.date?.normalized ?? null,
    placeAsWritten: fact.untrusted.placeAsWritten,
    place: fact.place ? { id: fact.place.id, name: fact.place.untrusted.name } : null,
    notes: fact.untrusted.notes,
    citations: fact.citations,
  };
}

/**
 * Edits a fact's value, date and place and, when the context gives its citations, its citation links, and removes it.
 * Closes with `true` once the server has saved the fact or removed it. A citation link changed in it is saved while
 * it stays open, keeping what is typed in its form, and said through `savedWhileOpen`.
 */
@Component({
  selector: 'app-fact-dialog',
  imports: [DialogCitations, FactFields, ReactiveFormsModule, HlmAlert, HlmButton, HlmDialogImports],
  host: { class: 'grid gap-6' },
  template: `
    <hlm-dialog-header>
      <h2 hlmDialogTitle>Edit {{ context.title.toLowerCase() }}</h2>
    </hlm-dialog-header>
    <form class="grid gap-6" novalidate [formGroup]="form" (submit)="save($event)">
      <app-fact-fields [form]="form" [type]="context.type" [boxes]="boxes" />
      @if (context.citations; as citations) {
        <app-dialog-citations [citations]="citations" (changed)="context.savedWhileOpen?.()" />
      }
      @if (message(); as text) {
        <div hlmAlert variant="destructive" role="alert">{{ text }}</div>
      }
      <hlm-dialog-footer>
        @if (context.citations) {
          <button hlmBtn type="button" variant="destructive" class="sm:mr-auto" [disabled]="saving()" (click)="remove()">
            Remove fact
          </button>
        }
        <button hlmBtn type="button" variant="outline" (click)="ref.close(undefined)">Cancel</button>
        <button hlmBtn type="submit" [disabled]="saving()">Save</button>
      </hlm-dialog-footer>
    </form>
  `,
})
export class FactDialog {
  private readonly edits = inject(EditService);
  private readonly dialogs = inject(HlmDialogService);
  protected readonly ref = inject<BrnDialogRef<boolean>>(BrnDialogRef);
  protected readonly context = injectBrnDialogContext<FactContext & SavesWhileOpen>();
  private readonly fields = viewChild.required(FactFields);

  protected readonly form = factFieldsForm();
  /** The boxes the fact's type uses, and any it already holds something in, so that it can be cleared. */
  protected readonly boxes: readonly FactBox[] = this.shownBoxes();

  private readonly write = new SaveState();
  protected readonly saving = this.write.saving;
  protected readonly message = this.write.message;

  constructor() {
    const fact = this.context;
    const value = fact.value ?? '';
    this.form.setValue({
      value: fact.type === 'marital_status' && !maritalStatuses.includes(value) ? maritalStatuses[0] : value,
      dateAsWritten: fact.dateAsWritten ?? '',
      date: fact.date ?? '',
      placeAsWritten: fact.placeAsWritten ?? '',
      notes: fact.notes ?? '',
    });
    // The picker exists once the view is built.
    afterNextRender(() => this.fields().setPlace(fact.place));
  }

  private shownBoxes(): readonly FactBox[] {
    const fact = this.context;
    const held: Record<FactBox, boolean> = {
      value: (fact.value ?? '').trim() !== '',
      dateAsWritten: (fact.dateAsWritten ?? '').trim() !== '',
      date: (fact.date ?? '').trim() !== '',
      placeAsWritten: (fact.placeAsWritten ?? '').trim() !== '',
      place: fact.place !== null,
    };
    return [...new Set([...factBoxes(fact.type), ...(Object.keys(held) as FactBox[]).filter((box) => held[box])])];
  }

  protected save(event: Event): void {
    event.preventDefault();
    const form = this.form.getRawValue();
    this.write.run(
      this.edits.updateFact(this.context.factId, {
        value: textOrNull(form.value),
        dateAsWritten: textOrNull(form.dateAsWritten),
        date: textOrNull(form.date),
        placeAsWritten: textOrNull(form.placeAsWritten),
        placeId: this.fields().placeId(),
        notes: textOrNull(form.notes),
      }),
      () => this.ref.close(true),
    );
  }

  protected remove(): void {
    confirmRemovalIn(this.dialogs, this.ref, this.write, removeFactPrompt, () =>
      this.edits.deleteFact(this.context.factId),
    );
  }
}
