import { Component, afterNextRender, inject, viewChild } from '@angular/core';
import { ReactiveFormsModule } from '@angular/forms';
import { BrnDialogRef, injectBrnDialogContext } from '@spartan-ng/brain/dialog';
import { HlmAlert } from '@spartan-ng/helm/alert';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmDialogImports } from '@spartan-ng/helm/dialog';
import { HlmFieldGroup } from '@spartan-ng/helm/field';
import { switchMap } from 'rxjs';
import { readableDate } from '../core/dates';
import { EditService } from '../core/edit.service';
import { CitationLinkView, FactDetails, FactView } from '../core/models';
import { FactBox, factBoxes } from '../core/vocabulary';
import { Confirmations } from './confirm-dialog';
import { CitationChooser } from './citation-chooser';
import { EditDialog, trackChanges } from './dialog-changes';
import { FactFields, factFieldsForm } from './fact-fields';
import { existingPlace } from './place-choice';
import { relatedName } from '../persons/person-lines';
import { PersonToName } from './new-citation-dialog';
import { SavesWhileOpen, confirmRemovalIn } from './open-dialog';
import { SaveState, textOrNull } from './save-state';
import { supportingCitations, deletePrompt, sharedText } from './shared-text';

export interface FactContext extends FactDetails {
  factId: string;
  /** The fact's type, which decides which boxes it uses and what its value is called. */
  type: string;
  /** What the fact is called in the dialog's title, as the page that opens it words it, such as "Baptism of a child". */
  title: string;
  value: string | null;
  /** The date as the server words it, which is what the date box takes. */
  date: string | null;
  place: { id: string; name: string } | null;
  notes: string | null;
  /**
   * The fact's citation links. When given, the dialog lets the citations be changed, saving them with the fact, and
   * offers to delete the fact.
   */
  citations?: CitationLinkView[];
  /** The people the fact is about, whom its citations should name; the first is the one whose citations are suggested. */
  people?: PersonToName[];
}

/** What the dialog starts from for a fact the page holds, called by the title given, as seen from the person given. */
export function factContext(fact: FactView, title: string, personId: string): FactContext {
  const people = fact.participants.map((p) => ({ id: p.personId, name: relatedName(p) }));
  return {
    factId: fact.id,
    type: fact.type,
    title,
    value: fact.untrusted.value,
    militaryForce: fact.untrusted.militaryForce,
    unit: fact.untrusted.unit,
    rank: fact.untrusted.rank,
    date: fact.date?.normalized ?? null,
    place: fact.place ? { id: fact.place.id, name: fact.place.untrusted.name } : null,
    notes: fact.untrusted.notes,
    citations: fact.citations,
    people: [...people.filter((p) => p.id === personId), ...people.filter((p) => p.id !== personId)],
  };
}

/**
 * Edits a fact's value or force, unit and rank, its date and place and, when the context gives its citations, the citations it is cited by, and
 * deletes it. Everything changed is saved together on Save, apart from what the citations box saves at once, which is
 * said through `savedWhileOpen`. Closes with `true` once the server has saved the fact or deleted it.
 */
@Component({
  selector: 'app-fact-dialog',
  imports: [CitationChooser, FactFields, ReactiveFormsModule, HlmAlert, HlmButton, HlmDialogImports, HlmFieldGroup],
  host: { class: 'grid gap-6' },
  template: `
    <hlm-dialog-header>
      <h2 hlmDialogTitle>Edit {{ context.title.toLowerCase() }}</h2>
      <p hlmDialogDescription>{{ shared }}</p>
    </hlm-dialog-header>
    <form hlmFieldGroup novalidate [formGroup]="form" (submit)="save($event)">
      <app-fact-fields [form]="form" [type]="context.type" [boxes]="boxes" />
      @if (context.citations; as citations) {
        <app-citation-chooser [people]="context.people ?? []" [links]="citations" (wrote)="context.savedWhileOpen?.()" />
      }
      @if (message(); as text) {
        <div hlmAlert variant="destructive" role="alert">{{ text }}</div>
      }
      <hlm-dialog-footer>
        @if (context.citations) {
          <button hlmBtn type="button" variant="destructive" class="sm:mr-auto" [disabled]="saving()" (click)="remove()">
            Delete fact
          </button>
        }
        <button hlmBtn type="button" variant="outline" [disabled]="saving()" (click)="ref.close(undefined)">Cancel</button>
        <button hlmBtn type="submit" [disabled]="saving()">Save</button>
      </hlm-dialog-footer>
    </form>
  `,
})
export class FactDialog implements EditDialog {
  private readonly edits = inject(EditService);
  private readonly confirmations = inject(Confirmations);
  protected readonly ref = inject<BrnDialogRef<boolean>>(BrnDialogRef);
  protected readonly context = injectBrnDialogContext<FactContext & SavesWhileOpen>();
  private readonly fields = viewChild.required(FactFields);
  private readonly chooser = viewChild(CitationChooser);

  protected readonly shared = sharedText('fact', supportingCitations(this.context));

  protected readonly form = factFieldsForm();
  /** The boxes the fact's type uses, and any it already holds something in, so that it can be cleared. */
  protected readonly boxes: readonly FactBox[] = this.shownBoxes();

  private readonly write = new SaveState();
  protected readonly saving = this.write.saving;
  protected readonly message = this.write.message;
  readonly changes = trackChanges(() => [this.fields().entered(), this.chooser()?.entered() ?? null], this.write.saving);

  constructor() {
    const fact = this.context;
    this.form.setValue({
      value: fact.value ?? '',
      militaryForce: fact.militaryForce ?? '',
      unit: fact.unit ?? '',
      rank: fact.rank ?? '',
      date: fact.date ?? '',
      notes: fact.notes ?? '',
    });
    // The picker exists once the view is built.
    afterNextRender(() => this.fields().setPlace(fact.place ? existingPlace(fact.place.id, fact.place.name) : null));
  }

  private shownBoxes(): readonly FactBox[] {
    const fact = this.context;
    const held: Partial<Record<FactBox, boolean>> = {
      value: (fact.value ?? '').trim() !== '',
      militaryForce: (fact.militaryForce ?? '').trim() !== '',
      unit: (fact.unit ?? '').trim() !== '',
      rank: (fact.rank ?? '').trim() !== '',
      date: (fact.date ?? '').trim() !== '',
      place: fact.place !== null,
    };
    return [...new Set([...factBoxes(fact.type), ...(Object.keys(held) as FactBox[]).filter((box) => held[box])])];
  }

  protected save(event: Event): void {
    event.preventDefault();
    const form = this.form.getRawValue();
    const date = textOrNull(form.date);
    const chooser = this.chooser();
    if (date !== null && readableDate(date) === null) {
      this.fields().revealDateError();
      return;
    }
    this.write.run(
      this.fields()
        .resolvePlace()
        .pipe(
          switchMap((placeId) =>
            this.edits.updateFact(this.context.factId, {
              value: textOrNull(form.value),
              ...this.fields().details(),
              date,
              placeId,
              notes: textOrNull(form.notes),
              ...chooser?.changes(),
            }),
          ),
        ),
      () => this.ref.close(true),
    );
  }

  protected remove(): void {
    const prompt = deletePrompt('fact', supportingCitations(this.context));
    confirmRemovalIn(this.confirmations, this.ref, this.write, prompt, () =>
      this.edits.deleteFact(this.context.factId),
    );
  }
}
