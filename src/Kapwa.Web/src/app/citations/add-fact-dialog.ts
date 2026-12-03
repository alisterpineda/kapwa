import { Component, computed, inject, signal, viewChild } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { FormControl, FormGroup, ReactiveFormsModule } from '@angular/forms';
import { BrnDialogRef, injectBrnDialogContext } from '@spartan-ng/brain/dialog';
import { catchError, distinctUntilChanged, map, of, startWith, switchMap } from 'rxjs';
import { HlmAlert } from '@spartan-ng/helm/alert';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmDialogImports } from '@spartan-ng/helm/dialog';
import { HlmInput } from '@spartan-ng/helm/input';
import { HlmLabel } from '@spartan-ng/helm/label';
import { HlmNativeSelectImports } from '@spartan-ng/helm/native-select';
import { ApiService } from '../core/api.service';
import { EditService } from '../core/edit.service';
import { label } from '../core/labels';
import { FactView, NewCitedFact } from '../core/models';
import { factTypes, maritalStatuses } from '../core/vocabulary';
import { FactFields, factFieldsForm } from '../edit/fact-fields';
import { blankToUndefined, SaveState } from '../edit/save-state';
import { EntryPeopleContext, EntryPersonSelect } from './entry-person-select';

/** The part a person plays in a fact of this type. */
export function roleFor(type: string): string {
  if (type === 'birth' || type === 'baptism' || type === 'legitimacy') {
    return 'child';
  }
  return type === 'marriage' ? 'spouse' : 'subject';
}

/** Words for a fact the person already has, so the user can tell which one to cite. */
function describe(fact: FactView): string {
  const when = fact.untrusted.dateAsWritten ?? fact.date?.normalized ?? null;
  const where = fact.untrusted.placeAsWritten ?? fact.place?.untrusted.name ?? null;
  const words = [fact.untrusted.value, when, where].filter((part): part is string => !!part);
  return words.length > 0 ? words.join(', ') : label(fact.type);
}

/** Adds a fact the entry states about a person it names, or cites a fact the person already has. Closes with `true` once saved. */
@Component({
  selector: 'app-add-fact-dialog',
  imports: [EntryPersonSelect, FactFields, ReactiveFormsModule, HlmAlert, HlmButton, HlmInput, HlmLabel, HlmNativeSelectImports, HlmDialogImports],
  host: { class: 'grid gap-6' },
  template: `
    <hlm-dialog-header>
      <h2 hlmDialogTitle>Add fact</h2>
    </hlm-dialog-header>
    <form class="grid gap-6" novalidate [formGroup]="form" (submit)="save($event)">
      <div class="grid gap-2">
        <label hlmLabel for="add-fact-type">Type</label>
        <hlm-native-select selectId="add-fact-type" formControlName="type">
          <option hlmNativeSelectOption value="">Choose a type</option>
          @for (type of types; track type) {
            <option hlmNativeSelectOption [value]="type">{{ label(type) }}</option>
          }
        </hlm-native-select>
      </div>
      <app-entry-person-select selectId="add-fact-person" [label]="marriage() ? 'First person' : 'Person'" [control]="form.controls.personId" [people]="context.people" />
      @if (marriage()) {
        <app-entry-person-select selectId="add-fact-person-2" [label]="'Second person'" [control]="form.controls.secondPersonId" [people]="context.people" />
      }
      <div class="grid gap-2">
        <label hlmLabel for="add-fact-role-as-written">Role as written</label>
        <input hlmInput id="add-fact-role-as-written" type="text" formControlName="roleAsWritten" />
      </div>

      @if (existing().length > 0) {
        <div class="grid gap-2">
          <h3 class="text-sm font-medium">Cite a fact already in the tree</h3>
          <ul class="grid gap-1">
            @for (fact of existing(); track fact.id) {
              <li>
                <button
                  hlmBtn
                  type="button"
                  class="existing-fact"
                  size="sm"
                  [variant]="citedFactId() === fact.id ? 'default' : 'outline'"
                  [attr.aria-pressed]="citedFactId() === fact.id"
                  (click)="chosenFactId.set(fact.id)"
                >
                  {{ describe(fact) }}
                </button>
              </li>
            }
          </ul>
          <div>
            <button
              hlmBtn
              type="button"
              class="write-new-fact"
              size="sm"
              [variant]="citedFactId() === null ? 'default' : 'outline'"
              [attr.aria-pressed]="citedFactId() === null"
              (click)="chosenFactId.set(null)"
            >
              Write a new fact
            </button>
          </div>
        </div>
      }
      @if (citedFactId() === null) {
        <app-fact-fields [form]="fields" [type]="type()" />
      }

      <div class="grid gap-2">
        <label hlmLabel for="add-fact-quote">Quoted words</label>
        <input hlmInput id="add-fact-quote" type="text" formControlName="quote" />
      </div>
      <div class="grid gap-2">
        <label hlmLabel for="add-fact-note">Note</label>
        <input hlmInput id="add-fact-note" type="text" formControlName="note" />
      </div>
      @if (message(); as text) {
        <div hlmAlert variant="destructive" role="alert">{{ text }}</div>
      }
      <hlm-dialog-footer>
        <button hlmBtn type="button" variant="outline" (click)="ref.close(undefined)">Cancel</button>
        <button hlmBtn type="submit" [disabled]="saving() || !ready()">Save</button>
      </hlm-dialog-footer>
    </form>
  `,
})
export class AddFactDialog {
  private readonly api = inject(ApiService);
  private readonly edits = inject(EditService);
  protected readonly ref = inject<BrnDialogRef<boolean>>(BrnDialogRef);
  protected readonly context = injectBrnDialogContext<EntryPeopleContext>();
  private readonly factFields = viewChild(FactFields);

  protected readonly label = label;
  protected readonly describe = describe;
  protected readonly types = factTypes;

  /** The fields of a new fact, kept apart so the fact's own boxes are the ones the edit dialog uses. */
  protected readonly fields = factFieldsForm();
  protected readonly form = new FormGroup({
    type: new FormControl('', { nonNullable: true }),
    personId: new FormControl('', { nonNullable: true }),
    secondPersonId: new FormControl('', { nonNullable: true }),
    roleAsWritten: new FormControl('', { nonNullable: true }),
    quote: new FormControl('', { nonNullable: true }),
    note: new FormControl('', { nonNullable: true }),
  });

  private readonly chosen = toSignal(this.form.valueChanges.pipe(startWith(this.form.getRawValue())), {
    initialValue: this.form.getRawValue(),
  });
  protected readonly type = computed(() => this.chosen().type ?? '');
  protected readonly marriage = computed(() => this.type() === 'marriage');

  /** The fact the user last picked to cite, or null to write a new one. */
  protected readonly chosenFactId = signal<string | null>(null);

  /** The chosen person's facts of the chosen type. */
  protected readonly existing = toSignal(
    this.form.valueChanges.pipe(
      startWith(this.form.getRawValue()),
      map((value) => ({ type: value.type ?? '', personId: value.personId ?? '' })),
      distinctUntilChanged((a, b) => a.type === b.type && a.personId === b.personId),
      switchMap(({ type, personId }) => {
        this.chosenFactId.set(null);
        if (!type || !personId) {
          return of<FactView[]>([]);
        }
        // The list is empty while the person loads, so the last person's facts are not offered meanwhile.
        return this.api.person(personId).pipe(
          map((person) => person.facts.filter((fact) => fact.type === type)),
          catchError(() => of<FactView[]>([])),
          startWith<FactView[]>([]),
        );
      }),
    ),
    { initialValue: [] as FactView[] },
  );

  /** The fact to cite: the user's pick, as long as it is one of the facts now offered. */
  protected readonly citedFactId = computed(() => {
    const picked = this.chosenFactId();
    return picked !== null && this.existing().some((fact) => fact.id === picked) ? picked : null;
  });

  protected readonly ready = computed(() => {
    const value = this.chosen();
    if (!value.type || !value.personId) {
      return false;
    }
    if (this.citedFactId() !== null) {
      // A fact already in the tree holds its own people, so no second person is asked for.
      return true;
    }
    return !this.marriage() || (!!value.secondPersonId && value.secondPersonId !== value.personId);
  });

  private readonly write = new SaveState();
  protected readonly saving = this.write.saving;
  protected readonly message = this.write.message;

  constructor() {
    this.form.controls.type.valueChanges.subscribe((type) => {
      // A marital status is one of a list, so the value box starts on the first of them.
      const value = this.fields.controls.value;
      if (type === 'marital_status') {
        if (!maritalStatuses.includes(value.value)) {
          value.setValue(maritalStatuses[0]);
        }
      } else if (maritalStatuses.includes(value.value)) {
        value.setValue('');
      }
    });
  }

  protected save(event: Event): void {
    event.preventDefault();
    if (!this.ready()) {
      return;
    }
    const form = this.form.getRawValue();
    const quote = blankToUndefined(form.quote);
    const note = blankToUndefined(form.note);
    let request: NewCitedFact;
    const factId = this.citedFactId();
    if (factId !== null) {
      request = { factId, quote, note };
    } else {
      const roleAsWritten = blankToUndefined(form.roleAsWritten);
      const role = roleFor(form.type);
      const people = this.marriage() ? [form.personId, form.secondPersonId] : [form.personId];
      const boxes = this.fields.getRawValue();
      request = {
        fact: {
          type: form.type,
          participants: people.map((personId) => ({ personId, role, roleAsWritten })),
          value: blankToUndefined(boxes.value),
          dateAsWritten: blankToUndefined(boxes.dateAsWritten),
          date: blankToUndefined(boxes.date),
          placeAsWritten: blankToUndefined(boxes.placeAsWritten),
          placeId: this.factFields()?.placeId() ?? undefined,
        },
        quote,
        note,
      };
    }
    this.write.run(this.edits.addCitedFact(this.context.citationId, request), () => this.ref.close(true));
  }
}
