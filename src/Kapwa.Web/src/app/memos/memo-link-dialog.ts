import { Component, computed, inject, linkedSignal, signal, viewChild } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { BrnDialogRef, injectBrnDialogContext } from '@spartan-ng/brain/dialog';
import { HlmAlert } from '@spartan-ng/helm/alert';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmDialogImports } from '@spartan-ng/helm/dialog';
import { HlmFieldImports } from '@spartan-ng/helm/field';
import { HlmNativeSelectImports } from '@spartan-ng/helm/native-select';
import { HlmRadioGroupImports } from '@spartan-ng/helm/radio-group';
import { catchError, map, of, startWith, switchMap } from 'rxjs';
import { Typeahead } from '../citations/typeahead';
import { ApiService } from '../core/api.service';
import { EditService } from '../core/edit.service';
import { PersonView, MemoTarget } from '../core/models';
import { CitationChooser } from '../edit/citation-chooser';
import { EditDialog, trackChanges } from '../edit/dialog-changes';
import { SavesWhileOpen } from '../edit/open-dialog';
import { PersonPicker } from '../edit/person-picker';
import { SaveState } from '../edit/save-state';
import { personFactText, relationshipText } from '../persons/person-lines';
import { MemoPicker } from './memo-picker';

export interface MemoLinkContext {
  memoId: string;
}

/** What the dialog can link to; a fact and a relationship are chosen from a person, so they share one. */
type LinkKind = 'personId' | 'factOrRelationship' | 'citationId' | 'sourceId' | 'repositoryId' | 'memoId';

/** One fact or relationship of the chosen person, as the radio group offers it. */
interface FactOrRelationship {
  id: string;
  words: string;
  target: MemoTarget;
}

type PersonRows = { personId: string } & ({ status: 'loading' | 'failed' } | { status: 'ready'; rows: FactOrRelationship[] });

function rowsOf(person: PersonView): FactOrRelationship[] {
  return [
    ...person.facts.map((fact) => ({ id: fact.id, words: personFactText(person, fact), target: { factId: fact.id } })),
    ...person.relationships.map((r) => ({ id: r.id, words: relationshipText(person, r), target: { relationshipId: r.id } })),
  ];
}

/**
 * Links a memo to one record of the kind chosen, or to several citations at once. Changing the kind drops what
 * was chosen under the other, so only what shows is sent. Closes with `true` once the server has saved the links.
 */
@Component({
  selector: 'app-memo-link-dialog',
  imports: [
    CitationChooser,
    PersonPicker,
    MemoPicker,
    Typeahead,
    HlmAlert,
    HlmButton,
    HlmFieldImports,
    HlmNativeSelectImports,
    HlmRadioGroupImports,
    HlmDialogImports,
  ],
  host: { class: 'grid gap-6' },
  template: `
    <hlm-dialog-header>
      <h2 hlmDialogTitle>Add link</h2>
    </hlm-dialog-header>
    <form hlmFieldGroup novalidate (submit)="save($event)">
      <hlm-field>
        <label hlmFieldLabel for="memo-link-kind">Link to</label>
        <hlm-native-select selectId="memo-link-kind" [value]="kind()" (valueChange)="chooseKind($any($event))">
          @for (option of kinds; track option.value) {
            <option hlmNativeSelectOption [value]="option.value">{{ option.label }}</option>
          }
        </hlm-native-select>
      </hlm-field>
      @switch (kind()) {
        @case ('personId') {
          <app-person-picker [describes]="false" />
        }
        @case ('factOrRelationship') {
          <app-person-picker [describes]="false" />
          @if (found(); as found) {
            @switch (found.status) {
              @case ('loading') {
                <p class="text-sm text-muted-foreground">Loading…</p>
              }
              @case ('failed') {
                <hlm-field-error forceShow>Could not load this person's facts and relationships.</hlm-field-error>
              }
              @case ('ready') {
                @if (rows().length > 0) {
                  <fieldset hlmFieldSet>
                    <legend hlmFieldLegend variant="label">Fact or relationship</legend>
                    <hlm-radio-group name="memo-link-choice" [value]="choice()" (valueChange)="choice.set($any($event))">
                      @for (row of rows(); track row.id) {
                        <hlm-field orientation="horizontal">
                          <hlm-radio [value]="row.id" [inputId]="'memo-link-choice-' + row.id"><hlm-radio-indicator indicator /></hlm-radio>
                          <label hlmFieldLabel class="font-normal" [for]="'memo-link-choice-' + row.id">{{ row.words }}</label>
                        </hlm-field>
                      }
                    </hlm-radio-group>
                  </fieldset>
                } @else {
                  <p class="text-sm text-muted-foreground">No facts or relationships recorded.</p>
                }
              }
            }
          }
        }
        @case ('citationId') {
          <app-citation-chooser (wrote)="context.savedWhileOpen?.()" />
        }
        @case ('sourceId') {
          <app-typeahead
            kind="source"
            label="Source"
            placeholder="Search sources by title"
            (picked)="record.set($event.id)"
            (typed)="record.set(null)"
          />
        }
        @case ('repositoryId') {
          <app-typeahead
            kind="repository"
            label="Repository"
            placeholder="Search repositories by name"
            (picked)="record.set($event.id)"
            (typed)="record.set(null)"
          />
        }
        @case ('memoId') {
          <app-memo-picker [exclude]="context.memoId" (picked)="record.set($event.id)" (typed)="record.set(null)" />
        }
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
export class MemoLinkDialog implements EditDialog {
  private readonly api = inject(ApiService);
  private readonly edits = inject(EditService);
  protected readonly ref = inject<BrnDialogRef<boolean>>(BrnDialogRef);
  protected readonly context = injectBrnDialogContext<MemoLinkContext & SavesWhileOpen>();
  private readonly picker = viewChild(PersonPicker);
  private readonly chooser = viewChild(CitationChooser);

  protected readonly kinds: { value: LinkKind; label: string }[] = [
    { value: 'personId', label: 'Person' },
    { value: 'factOrRelationship', label: 'Fact or relationship' },
    { value: 'citationId', label: 'Citation' },
    { value: 'sourceId', label: 'Source' },
    { value: 'repositoryId', label: 'Repository' },
    { value: 'memoId', label: 'Memo' },
  ];
  protected readonly kind = signal<LinkKind>('personId');
  /** The source, repository or memo chosen. */
  protected readonly record = signal<string | null>(null);

  /** The person whose facts and relationships are offered. */
  private readonly factsPerson = computed(() => (this.kind() === 'factOrRelationship' ? (this.picker()?.chosenPerson()?.id ?? null) : null));
  private readonly loaded = toSignal(
    toObservable(this.factsPerson).pipe(
      // Switching drops the load still open, so an earlier person's answer never arrives.
      switchMap((personId) =>
        personId === null
          ? of(null)
          : this.api.person(personId).pipe(
              map((person): PersonRows => ({ personId, status: 'ready', rows: rowsOf(person) })),
              catchError(() => of<PersonRows>({ personId, status: 'failed' })),
              startWith<PersonRows>({ personId, status: 'loading' }),
            ),
      ),
    ),
  );
  /** What was loaded for the person now chosen; the load for a new choice starts a moment after it is made. */
  protected readonly found = computed(() => {
    const loaded = this.loaded();
    return loaded && loaded.personId === this.factsPerson() ? loaded : null;
  });
  protected readonly rows = computed(() => {
    const found = this.found();
    return found?.status === 'ready' ? found.rows : [];
  });
  /** The ID of the fact or relationship chosen, which a change of person drops. */
  protected readonly choice = linkedSignal<string | null, string | null>({ source: this.factsPerson, computation: () => null });

  private readonly write = new SaveState();
  protected readonly saving = this.write.saving;
  protected readonly message = this.write.message;
  readonly changes = trackChanges(() => ({
    record: this.record(),
    choice: this.choice(),
    // Not the kind: choosing one draws an empty picker, which is nothing picked.
    person: this.picker()?.entered() ?? null,
    citations: this.chooser()?.entered() ?? [],
  }), this.write.saving);

  protected chooseKind(kind: LinkKind): void {
    this.kind.set(kind);
    this.record.set(null);
    this.message.set(null);
  }

  protected save(event: Event): void {
    event.preventDefault();
    const links = this.links();
    if (typeof links === 'string') {
      this.message.set(links);
      return;
    }
    this.write.run(this.edits.addMemoLinks(this.context.memoId, links), () => this.ref.close(true));
  }

  /** The links the choice on screen stands for, or what to tell the user to choose. */
  private links(): MemoTarget[] | string {
    const record = this.record();
    switch (this.kind()) {
      case 'personId': {
        const person = this.picker()?.chosenPerson();
        return person ? [{ personId: person.id }] : 'Choose a person.';
      }
      case 'factOrRelationship': {
        if (this.factsPerson() === null) {
          return 'Choose a person.';
        }
        const row = this.rows().find((r) => r.id === this.choice());
        return row ? [row.target] : 'Choose a fact or relationship.';
      }
      case 'citationId': {
        const citations = this.chooser()?.value() ?? [];
        return citations.length > 0 ? citations : 'Choose a citation.';
      }
      case 'sourceId':
        return record ? [{ sourceId: record }] : 'Choose a source.';
      case 'repositoryId':
        return record ? [{ repositoryId: record }] : 'Choose a repository.';
      case 'memoId':
        return record ? [{ memoId: record }] : 'Choose a memo.';
    }
  }
}
