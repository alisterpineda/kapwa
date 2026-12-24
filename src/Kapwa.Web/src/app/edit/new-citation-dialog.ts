import { Component, ElementRef, Injector, afterNextRender, inject, signal } from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule } from '@angular/forms';
import { BrnDialogRef, injectBrnDialogContext } from '@spartan-ng/brain/dialog';
import { HlmAlert } from '@spartan-ng/helm/alert';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmCheckboxImports } from '@spartan-ng/helm/checkbox';
import { HlmDialogImports } from '@spartan-ng/helm/dialog';
import { HlmFieldImports } from '@spartan-ng/helm/field';
import { HlmInput } from '@spartan-ng/helm/input';
import { Observable, map, of, switchMap, tap } from 'rxjs';
import { noSourceMessage } from '../citations/citation-form';
import { Typeahead } from '../citations/typeahead';
import { ApiService } from '../core/api.service';
import { dateFormsMessage, dateSpelling, readableDate } from '../core/dates';
import { EditService } from '../core/edit.service';
import { CitationListItem, CitationSaveRequest, CitationView, SearchHit } from '../core/models';
import { DateInput } from './date-input';
import { EditDialog, trackChanges } from './dialog-changes';
import { SaveState, textOrNull } from './save-state';

/** A person a citation should name, as the dialogs say them. */
export interface PersonToName {
  id: string;
  name: string;
}

/** The people a citation of a tie between two people should name: the person whose page it is, and the other once known. */
export function citationPeople(page: PersonToName, other: PersonToName | null): PersonToName[] {
  return other && other.id !== page.id ? [page, other] : [page];
}

export interface NewCitationContext {
  /** What was typed in the search, offered as the source's title when no source is given. */
  sourceText: string;
  /** The source the citation is in, already chosen, or null to choose one in the dialog. */
  source?: { id: string; title: string } | null;
  /** The people the new citation is offered to name, each linked to them. */
  people: PersonToName[];
}

/** What a Save says when a person ticked has no name typed. */
const blankNameMessage = 'Type each name as the record writes it, or untick it.';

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
    isPrivate: view.isPrivate || view.source.isPrivate,
    untrusted: {
      sourceTitle: view.source.untrusted.title,
      locator: view.untrusted.locator,
      names: view.names.flatMap((name) => (name.untrusted.nameAsWritten ? [name.untrusted.nameAsWritten] : [])).slice(0, namesShown),
    },
  };
}

/**
 * Makes a citation from inside another dialog: its source, where in it the record is, its record date and the people
 * it names, each as the record writes them, which starts as their name in the tree. Closes with the citation as a
 * citation list shows it once the server has saved it. Anything more, such as its copies, its image or the facts it
 * states, is added on the citation's own page.
 */
@Component({
  selector: 'app-new-citation-dialog',
  imports: [DateInput, ReactiveFormsModule, Typeahead, HlmAlert, HlmButton, HlmCheckboxImports, HlmFieldImports, HlmInput, HlmDialogImports],
  host: { class: 'grid gap-6' },
  template: `
    <hlm-dialog-header>
      <h2 hlmDialogTitle>New citation</h2>
    </hlm-dialog-header>
    <form hlmFieldGroup novalidate [formGroup]="form" (submit)="save($event)">
      @if (source(); as chosen) {
        @if (chosen.mode === 'existing') {
          <hlm-field aria-labelledby="new-citation-source-label">
            <span hlmFieldTitle id="new-citation-source-label">Source</span>
            <div class="border-input flex min-h-8 items-center gap-2 rounded-lg border py-0.5 ps-2.5 pe-1 text-sm" data-chosen-source>
              <span class="min-w-0 flex-1 truncate font-medium">{{ chosen.title }}</span>
              <button hlmBtn type="button" variant="ghost" size="xs" aria-label="Change source" (click)="changeSource()">Change</button>
            </div>
          </hlm-field>
        } @else {
          <div class="grid gap-1.5">
            <app-typeahead
              kind="source"
              label="Source"
              placeholder="Search sources by title"
              extra="New source"
              [text]="typeaheadText"
              (typed)="source.set({ mode: 'none', title: $event })"
              (picked)="picked($event)"
              (extraPicked)="source.set({ mode: 'new', title: $event })"
            />
            @if (chosen.mode === 'new') {
              <hlm-field-description>A new source, "{{ chosen.title }}", is made when you save.</hlm-field-description>
            }
          </div>
        }
      }
      <hlm-field>
        <label hlmFieldLabel for="new-citation-locator">Where in the source</label>
        <input
          hlmInput
          id="new-citation-locator"
          type="text"
          placeholder="p. 42, entry 7"
          formControlName="locator"
          [attr.cdkFocusInitial]="context.source ? '' : null"
        />
      </hlm-field>
      <hlm-field>
        <label hlmFieldLabel for="new-citation-date">Record date</label>
        <app-date-input inputId="new-citation-date" formControlName="date" />
      </hlm-field>
      @if (context.people.length > 0) {
        <hlm-field aria-labelledby="new-citation-names-label">
          <span hlmFieldTitle id="new-citation-names-label">Names on this record</span>
          @for (person of context.people; track person.id) {
            <div class="grid gap-1" [attr.data-name-for]="person.id">
              <div class="flex items-center gap-2">
                <hlm-checkbox
                  [aria-label]="'Name ' + person.name"
                  [checked]="naming().includes(person.id)"
                  (checkedChange)="toggle(person.id, $event)"
                />
                <input
                  hlmInput
                  type="text"
                  class="h-8 flex-1"
                  autocomplete="off"
                  [attr.aria-label]="person.name + ', as the record writes it'"
                  [value]="writtenAs()[person.id]"
                  [disabled]="!naming().includes(person.id)"
                  (input)="spell(person.id, $event)"
                />
              </div>
              @if (naming().includes(person.id) && writtenAs()[person.id].trim() !== person.name) {
                <p class="text-muted-foreground ps-6 text-xs">For {{ person.name }}</p>
              }
            </div>
          }
          <hlm-field-description>As the record writes them. Add other names on the citation's page.</hlm-field-description>
        </hlm-field>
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
export class NewCitationDialog implements EditDialog {
  private readonly api = inject(ApiService);
  private readonly edits = inject(EditService);
  protected readonly ref = inject<BrnDialogRef<CitationListItem>>(BrnDialogRef);
  protected readonly context = injectBrnDialogContext<NewCitationContext>();
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly injector = inject(Injector);

  protected readonly form = new FormGroup({
    locator: new FormControl('', { nonNullable: true }),
    date: new FormControl('', { nonNullable: true }),
  });
  protected readonly source = signal<SourcePick>(
    this.context.source ? { mode: 'existing', ...this.context.source } : { mode: 'none', title: this.context.sourceText },
  );
  /** The text the source search starts with: what was typed in the chooser, until the user changes the source. */
  protected typeaheadText = this.context.sourceText;
  protected readonly naming = signal(this.context.people.map((person) => person.id));
  /** Each person's name as the record writes it, by person ID: their name in the tree until the user changes it. */
  protected readonly writtenAs = signal<Record<string, string>>(Object.fromEntries(this.context.people.map((person) => [person.id, person.name])));

  private readonly write = new SaveState();
  protected readonly saving = this.write.saving;
  protected readonly message = this.write.message;
  readonly changes = trackChanges(() => {
    const { locator, date } = this.form.getRawValue();
    const source = this.source();
    return {
      locator,
      date: dateSpelling(date),
      naming: [...this.naming()].sort(),
      writtenAs: this.writtenAs(),
      // A title still being searched for is nothing picked.
      source: source.mode === 'none' ? null : source,
    };
  }, this.write.saving);
  /** The citation the server has made, once it has: a Save after its read failed reads it again rather than making another. */
  private made: string | null = null;

  /** Shows the source picked in place of the search, and moves on to where in it the citation is. */
  protected picked(hit: SearchHit): void {
    this.source.set({ mode: 'existing', id: hit.id, title: hit.untrusted.nameAsWritten ?? '' });
    this.focusSoon('#new-citation-locator');
  }

  /** Puts the source search back in place of the source chosen, empty and focused, to choose another. */
  protected changeSource(): void {
    this.typeaheadText = '';
    this.source.set({ mode: 'none', title: '' });
    this.focusSoon('app-typeahead input');
  }

  /** Focuses the element once it is drawn: the one that had focus has just been taken off the page. */
  private focusSoon(selector: string): void {
    afterNextRender(() => this.host.nativeElement.querySelector<HTMLElement>(selector)?.focus(), { injector: this.injector });
  }

  protected spell(personId: string, event: Event): void {
    const text = (event.target as HTMLInputElement).value;
    this.writtenAs.update((written) => ({ ...written, [personId]: text }));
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
    const named = this.context.people.filter((person) => this.naming().includes(person.id));
    if (named.some((person) => this.writtenAs()[person.id].trim() === '')) {
      this.message.set(blankNameMessage);
      return;
    }
    const locatorText = textOrNull(locator);
    const request: CitationSaveRequest = {
      ...(source.mode === 'existing' ? { sourceId: source.id } : { source: { title: source.title.trim() } }),
      citation: { ...(locatorText ? { locator: locatorText } : {}), ...(dateText ? { date: dateText } : {}) },
      names: named.map((person, index) => ({ ref: `name${index}`, nameAsWritten: this.writtenAs()[person.id].trim(), personId: person.id })),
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
