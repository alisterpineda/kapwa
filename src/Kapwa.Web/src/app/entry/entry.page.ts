import { Component, computed, inject, signal, viewChild } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmInput } from '@spartan-ng/helm/input';
import { HlmLabel } from '@spartan-ng/helm/label';
import { HlmNativeSelectImports } from '@spartan-ng/helm/native-select';
import { catchError, finalize, map, of, switchMap } from 'rxjs';
import { EditService, writeMessage } from '../core/edit.service';
import { label } from '../core/labels';
import { SearchHit } from '../core/models';
import { folioSides } from '../core/vocabulary';
import { CoupleLine, EntryForm, FactLine, FamilyLine, NameRow, LocatorForm, SourceChoice, emptyForm, nextEntryForm, problems, toSaveRequest, withNames } from './entry-form';
import { EntryPersons } from './entry-persons';
import { FactLines } from './fact-lines';
import { FamilyLines } from './family-lines';
import { ImagePanel } from './image-panel';
import { NameRows } from './name-rows';
import { Typeahead } from './typeahead';

/** The screen that enters a register entry: the image on the left, one form on the right. */
@Component({
  imports: [RouterLink, FactLines, FamilyLines, ImagePanel, NameRows, Typeahead, HlmButton, HlmInput, HlmLabel, HlmNativeSelectImports],
  providers: [EntryPersons],
  templateUrl: './entry.page.html',
})
export class EntryPage {
  private readonly edits = inject(EditService);
  private readonly router = inject(Router);
  private readonly persons = inject(EntryPersons);

  protected readonly label = label;
  protected readonly sides = folioSides;

  protected readonly form = signal<EntryForm>(emptyForm());
  protected readonly moreDetails = signal(false);
  private readonly attempted = signal(false);
  private file: File | null = null;
  private readonly imagePanel = viewChild.required(ImagePanel);

  /** Counts forms started in place, so the name rows, which keep their own searches, begin again with each. */
  protected readonly round = signal(0);
  /** The entry saved without its image, when the next entry was started anyway. */
  protected readonly imageNotSaved = signal<{ citationId: string; entryNumber: string } | null>(null);

  protected readonly saving = signal(false);
  protected readonly message = signal<string | null>(null);

  protected readonly shownProblems = computed(() => (this.attempted() ? problems(this.form()) : {}));

  /** How many names, facts and relationships a save would send. */
  protected readonly counts = computed(() => {
    const request = toSaveRequest(this.form());
    return { names: request.names?.length ?? 0, facts: request.facts?.length ?? 0, relationships: request.relationships?.length ?? 0 };
  });

  protected holdImage(file: File): void {
    this.file = file;
  }

  protected setSource(change: Partial<SourceChoice>): void {
    this.form.update((form) => ({ ...form, source: { ...form.source, ...change } }));
  }

  protected typedSource(title: string): void {
    this.setSource({ mode: 'none', id: null, title });
  }

  protected pickedSource(hit: SearchHit): void {
    this.setSource({ mode: 'existing', id: hit.id, title: hit.untrusted.nameAsWritten ?? '' });
  }

  protected newSource(title: string): void {
    this.setSource({ mode: 'new', id: null, title });
  }

  protected setNames(names: NameRow[]): void {
    this.form.update((form) => withNames(form, names));
  }

  protected setFacts(facts: FactLine[]): void {
    this.form.update((form) => ({ ...form, facts }));
  }

  protected setFamilies(families: FamilyLine[]): void {
    this.form.update((form) => ({ ...form, families }));
  }

  protected setCouples(couples: CoupleLine[]): void {
    this.form.update((form) => ({ ...form, couples }));
  }

  protected setLocator(key: keyof LocatorForm, event: Event): void {
    const value = (event.target as HTMLInputElement | HTMLTextAreaElement).value;
    this.setLocatorValue(key, value);
  }

  protected setLocatorValue(key: keyof LocatorForm, value: string | null | undefined): void {
    this.form.update((form) => ({ ...form, locator: { ...form.locator, [key]: value ?? '' } }));
  }

  protected setSourceText(key: 'repositoryName' | 'notes', event: Event): void {
    this.setSource({ [key]: (event.target as HTMLInputElement | HTMLTextAreaElement).value });
  }

  protected save(event: Event, startNext = false): void {
    event.preventDefault();
    if (this.saving()) {
      return;
    }
    this.attempted.set(true);
    const form = this.form();
    if (Object.keys(problems(form)).length > 0) {
      return;
    }
    const file = this.file;
    this.message.set(null);
    this.imageNotSaved.set(null);
    this.saving.set(true);
    this.edits
      .saveNewEntry(toSaveRequest(form))
      .pipe(
        switchMap(({ citationId, sourceId }) =>
          file
            ? this.edits.uploadMedia(citationId, file).pipe(
                map(() => ({ citationId, sourceId, imageFailed: false })),
                catchError(() => of({ citationId, sourceId, imageFailed: true })),
              )
            : of({ citationId, sourceId, imageFailed: false }),
        ),
        finalize(() => this.saving.set(false)),
      )
      .subscribe({
        next: ({ citationId, sourceId, imageFailed }) => {
          if (startNext) {
            this.startNext(form, sourceId, citationId, imageFailed);
          } else {
            void this.router.navigate(['/citations', citationId], imageFailed ? { queryParams: { imageFailed: 1 } } : {});
          }
        },
        error: (error: unknown) => this.message.set(writeMessage(error)),
      });
  }

  /** Replaces the form with the one for the next entry in the same register, and goes back to its top. */
  private startNext(saved: EntryForm, sourceId: string, citationId: string, imageFailed: boolean): void {
    // The save may have given the people it named new facts and relationships.
    this.persons.forget();
    this.file = null;
    this.imagePanel().clear();
    this.attempted.set(false);
    this.round.update((n) => n + 1);
    this.form.set(nextEntryForm(saved, sourceId));
    this.imageNotSaved.set(imageFailed ? { citationId, entryNumber: saved.locator.entryNumber.trim() } : null);
    window.scrollTo(0, 0);
  }
}
