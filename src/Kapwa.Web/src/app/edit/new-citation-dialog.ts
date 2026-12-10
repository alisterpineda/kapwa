import { Component, inject, signal } from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule } from '@angular/forms';
import { BrnDialogRef, injectBrnDialogContext } from '@spartan-ng/brain/dialog';
import { HlmAlert } from '@spartan-ng/helm/alert';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmCheckboxImports } from '@spartan-ng/helm/checkbox';
import { HlmDialogImports } from '@spartan-ng/helm/dialog';
import { HlmInput } from '@spartan-ng/helm/input';
import { HlmLabel } from '@spartan-ng/helm/label';
import { Observable, map, of, switchMap, tap } from 'rxjs';
import { noSourceMessage } from '../citations/citation-form';
import { Typeahead } from '../citations/typeahead';
import { ApiService } from '../core/api.service';
import { dateFormsMessage, readableDate } from '../core/dates';
import { EditService } from '../core/edit.service';
import { CitationListItem, CitationSaveRequest, CitationView, SearchHit } from '../core/models';
import { DateInput } from './date-input';
import { SaveState, textOrNull } from './save-state';

/** A person a citation should name, as the dialogs say them. */
export interface PersonToName {
  id: string;
  name: string;
}

export interface NewCitationContext {
  /** What was typed in the search that found nothing, offered as the source's title. */
  sourceText: string;
  /** The people the new citation is offered to name, each linked to them. */
  people: PersonToName[];
}

/** How many names a citation list row shows, as the server's list does. */
const namesShown = 4;

/** The source as the dialog holds it: one in the tree, one to make with the title typed, or not yet chosen. */
type SourcePick = { mode: 'existing'; id: string; title: string } | { mode: 'new'; title: string } | { mode: 'none'; title: string };

/** The citation as a citation list shows it, from the citation as read. */
function listItem(view: CitationView): CitationListItem {
  return {
    citationId: view.id,
    sourceId: view.source.id,
    createdAt: new Date().toISOString(),
    date: view.recordDate ?? null,
    personIds: view.names.flatMap((name) => (name.person ? [name.person.personId] : [])),
    untrusted: {
      sourceTitle: view.source.untrusted.title,
      locator: view.untrusted.locator,
      names: view.names.flatMap((name) => (name.untrusted.nameAsWritten ? [name.untrusted.nameAsWritten] : [])).slice(0, namesShown),
    },
  };
}

/**
 * Makes a citation from inside another dialog: its source, where in it the record is, its record date and the people
 * it names. Closes with the citation as a citation list shows it once the server has saved it. Anything more, such as
 * its copies, its image or the facts it states, is added on the citation's own page.
 */
@Component({
  selector: 'app-new-citation-dialog',
  imports: [DateInput, ReactiveFormsModule, Typeahead, HlmAlert, HlmButton, HlmCheckboxImports, HlmInput, HlmLabel, HlmDialogImports],
  host: { class: 'grid gap-6' },
  template: `
    <hlm-dialog-header>
      <h2 hlmDialogTitle>New citation</h2>
    </hlm-dialog-header>
    <form class="grid gap-6" novalidate [formGroup]="form" (submit)="save($event)">
      <div class="grid gap-2">
        <app-typeahead
          kind="source"
          label="Source"
          placeholder="Search sources by title"
          extra="New source"
          [text]="context.sourceText"
          (typed)="source.set({ mode: 'none', title: $event })"
          (picked)="picked($event)"
          (extraPicked)="source.set({ mode: 'new', title: $event })"
        />
        @if (source(); as chosen) {
          @if (chosen.mode === 'new') {
            <p class="text-muted-foreground text-sm">A new source, "{{ chosen.title }}", is made when you save.</p>
          }
        }
      </div>
      <div class="grid gap-2">
        <label hlmLabel for="new-citation-locator">Where in the source</label>
        <input hlmInput id="new-citation-locator" type="text" placeholder="p. 42, entry 7" formControlName="locator" />
      </div>
      <div class="grid gap-2">
        <label hlmLabel for="new-citation-date">Record date</label>
        <app-date-input inputId="new-citation-date" formControlName="date" />
      </div>
      @if (context.people.length > 0) {
        <div class="grid gap-2" role="group" aria-labelledby="new-citation-names-label">
          <span hlmLabel id="new-citation-names-label">Names</span>
          @for (person of context.people; track person.id) {
            <label class="flex items-center gap-2 text-sm">
              <hlm-checkbox [checked]="naming().includes(person.id)" (checkedChange)="toggle(person.id, $event)" />
              {{ person.name }}
            </label>
          }
          <p class="text-muted-foreground text-xs">Add the other names it writes on the citation's page.</p>
        </div>
      }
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
export class NewCitationDialog {
  private readonly api = inject(ApiService);
  private readonly edits = inject(EditService);
  protected readonly ref = inject<BrnDialogRef<CitationListItem>>(BrnDialogRef);
  protected readonly context = injectBrnDialogContext<NewCitationContext>();

  protected readonly form = new FormGroup({
    locator: new FormControl('', { nonNullable: true }),
    date: new FormControl('', { nonNullable: true }),
  });
  protected readonly source = signal<SourcePick>({ mode: 'none', title: this.context.sourceText });
  protected readonly naming = signal(this.context.people.map((person) => person.id));

  private readonly write = new SaveState();
  protected readonly saving = this.write.saving;
  protected readonly message = this.write.message;
  /** The citation the server has made, once it has: a Save after its read failed reads it again rather than making another. */
  private made: string | null = null;

  protected picked(hit: SearchHit): void {
    this.source.set({ mode: 'existing', id: hit.id, title: hit.untrusted.nameAsWritten ?? '' });
  }

  protected toggle(personId: string, checked: boolean): void {
    this.naming.update((ids) => (checked ? [...ids.filter((id) => id !== personId), personId] : ids.filter((id) => id !== personId)));
  }

  protected save(event: Event): void {
    event.preventDefault();
    const source = this.source();
    if (source.mode === 'none' || source.title.trim() === '') {
      this.message.set(noSourceMessage);
      return;
    }
    const { locator, date } = this.form.getRawValue();
    const dateText = textOrNull(date);
    if (dateText !== null && readableDate(dateText) === null) {
      this.message.set(dateFormsMessage);
      return;
    }
    const locatorText = textOrNull(locator);
    const request: CitationSaveRequest = {
      ...(source.mode === 'existing' ? { sourceId: source.id } : { source: { title: source.title.trim() } }),
      citation: { ...(locatorText ? { locator: locatorText } : {}), ...(dateText ? { date: dateText } : {}) },
      names: this.context.people
        .filter((person) => this.naming().includes(person.id))
        .map((person, index) => ({ ref: `name${index}`, nameAsWritten: person.name, personId: person.id })),
    };
    const saved: Observable<string> =
      this.made !== null
        ? of(this.made)
        : this.edits.saveNewCitation(request).pipe(
            map(({ citationId }) => citationId),
            tap((citationId) => (this.made = citationId)),
          );
    this.write.run(
      saved.pipe(
        switchMap((citationId) => this.api.citation(citationId)),
        map(listItem),
      ),
      (item) => this.ref.close(item),
    );
  }
}
