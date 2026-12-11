import { DatePipe, NgTemplateOutlet } from '@angular/common';
import { Component, DestroyRef, ElementRef, computed, effect, inject, signal, untracked, viewChild } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { HlmAccordionImports } from '@spartan-ng/helm/accordion';
import { HlmBadge } from '@spartan-ng/helm/badge';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmDropdownMenuImports } from '@spartan-ng/helm/dropdown-menu';
import { HlmInput } from '@spartan-ng/helm/input';
import { HlmLabel } from '@spartan-ng/helm/label';
import { HlmNativeSelectImports } from '@spartan-ng/helm/native-select';
import { HlmResizableImports } from '@spartan-ng/helm/resizable';
import { HlmDialogService } from '@spartan-ng/helm/dialog';
import { Subject, catchError, finalize, map, of, switchMap } from 'rxjs';
import { DateInput } from '../edit/date-input';
import { SourceDate, SourceDialog, sourceDateOf, storedHoldingsOf } from '../citations/source-dialog';
import { ApiService } from '../core/api.service';
import { EditService, writeMessage } from '../core/edit.service';
import { formatDate } from '../core/dates';
import { label } from '../core/labels';
import { LoadFailed } from '../core/load-failed';
import { CitationHoldingView, CitationView, HoldingView, MediaView, SearchHit } from '../core/models';
import { loadByRoute, namePageWhenLoaded, scrollToFragmentWhenReady } from '../core/route-load';
import { WebLink } from '../core/web-link';
import { askToConfirm, openEditDialog } from '../edit/open-dialog';
import { RowMenu } from '../edit/row-menu';
import { holdingInputs } from '../sources/holding-rows';
import {
  CitationForm,
  FactLine,
  FamilyLine,
  NameRow,
  RemovalChange,
  RepositoryRow,
  SourceChoice,
  deletionCounts,
  emptyForm,
  emptyRepositoryRow,
  formFromCitation,
  nextCitationForm,
  nextKey,
  namesRepository,
  noImageRepositoryMessage,
  pickImageRepositoryMessage,
  problems,
  toSaveRequest,
  withCitedPersonsFrom,
  withNames,
  withPlacesCreated,
  withRemoval,
  withStoredRelationshipNotesFrom,
  withStoredRelationshipsFrom,
  withStoredRepositoriesFrom,
} from './citation-form';
import { CitationDraft, clearDraft, draftKey, readDraft, saveDraft } from './citation-draft';
import { DeleteCitationDialog } from './delete-citation-dialog';
import { CitationPersons } from './citation-persons';
import { FactLines } from './fact-lines';
import { FamilyLines } from './family-lines';
import { ImagePanel } from './image-panel';
import { ImageCopy } from './image-viewer';
import { NameRows } from './name-rows';
import { Section, factsSummary, nameCounts, relationshipsSummary, sectionsWith, whereSummary } from './section-summaries';
import { Typeahead } from './typeahead';

/** Where the share of the width the user gave the scan and the form is kept, for every citation. */
export const splitKey = 'kapwa.citationSplit';
const defaultSplit = [50, 50];

/**
 * The ID of the citation's copy at the row's repository: by the repository's ID when the row has one, else by its name
 * exactly as the save matched it, since names that differ only in case are different repositories.
 */
function copyOf(view: CitationView, row: RepositoryRow): string | undefined {
  const name = row.repositoryName.trim();
  return (view.repositories ?? []).find((copy) =>
    row.repositoryId !== null ? copy.repositoryId === row.repositoryId : copy.untrusted.repositoryName.trim() === name,
  )?.id;
}

/** The split kept from an earlier visit, or the even one when none was kept or it cannot be read. */
function readSplit(): number[] {
  try {
    const kept: unknown = JSON.parse(window.localStorage.getItem(splitKey) ?? 'null');
    if (Array.isArray(kept) && kept.length === 2 && kept.every((size) => typeof size === 'number' && size > 0 && size < 100)) {
      return kept;
    }
  } catch {
    // Storage that is blocked or holds something else gives the even split.
  }
  return defaultSplit;
}

/** The sections open when a citation opens: all of them for a new one, all but where it is for a stored one. */
function openSections(stored: boolean): Record<Section, boolean> {
  return { where: !stored, names: true, facts: true, relationships: true };
}

/**
 * The screen that enters a register citation, or changes a stored one: a bar with the citation's name and the save
 * buttons, and under it the image on the left and one form on the right, with a handle between them that moves the split.
 */
@Component({
  imports: [
    DatePipe,
    DateInput,
    LoadFailed,
    RouterLink,
    FactLines,
    FamilyLines,
    ImagePanel,
    NameRows,
    NgTemplateOutlet,
    RowMenu,
    Typeahead,
    HlmAccordionImports,
    HlmBadge,
    HlmButton,
    HlmDropdownMenuImports,
    HlmInput,
    HlmLabel,
    HlmNativeSelectImports,
    HlmResizableImports,
    WebLink,
  ],
  providers: [CitationPersons],
  templateUrl: './citation.page.html',
})
export class CitationPage {
  private readonly edits = inject(EditService);
  private readonly router = inject(Router);
  private readonly persons = inject(CitationPersons);
  private readonly api = inject(ApiService);
  private readonly route = inject(ActivatedRoute);
  private readonly dialogs = inject(HlmDialogService);

  /** The ID of the stored citation the address names, or null at `/citations/new`. */
  protected readonly citationId = toSignal(this.route.paramMap.pipe(map((params) => params.get('citationId'))), {
    initialValue: this.route.snapshot.paramMap.get('citationId'),
  });
  /** Whether the citation the address names was saved before. */
  protected readonly existing = computed(() => this.citationId() !== null);
  /** Whether the citation saved without its image was sent here to add it again. */
  protected readonly imageFailed = toSignal(this.route.queryParamMap.pipe(map((params) => params.get('imageFailed') === '1')), {
    initialValue: false,
  });
  /** Fires when a save has succeeded, so the stored citation is read again. */
  protected readonly saved = new Subject<void>();
  protected readonly state = loadByRoute((params) => {
    const id = params.get('citationId');
    return id ? this.api.citation(id) : of(null);
  }, this.saved);

  protected readonly label = label;
  protected readonly formatDate = formatDate;

  private readonly blank = emptyForm();
  protected readonly form = signal<CitationForm>(this.blank);
  /** The form as the stored citation was read, which what is typed is compared with. */
  protected readonly loaded = signal<CitationForm>(this.blank);
  protected readonly media = signal<MediaView[]>([]);
  /** The stored citation's source holdings, kept outside the form so the source dialog can send them all back. */
  private readonly sourceHoldings = signal<HoldingView[]>([]);
  /** The stored citation's source date, kept outside the form so the draft's shape does not change. */
  protected readonly sourceDate = signal<SourceDate>({ dateAsWritten: null, date: null });
  protected readonly uploading = signal(false);
  protected readonly uploadMessage = signal<string | null>(null);
  /** The stored citation's copies, each shown under the source's title with its link, or its holding's when it has none. */
  protected readonly copies = signal<CitationHoldingView[]>([]);
  /** Whether something on a stored citation differs from what was loaded. */
  protected readonly changed = computed(() => JSON.stringify(this.form()) !== JSON.stringify(this.loaded()));
  /** Where the citation is in its source, which is its heading, or the source's title when it has none. */
  protected readonly heading = computed(() => this.loaded().locator.locator.trim() || this.loaded().source.title);

  /**
   * Which sections are open. A new citation opens with all of them; a stored one with where it is folded away, since
   * that is rarely what is changed.
   */
  protected readonly opened = signal<Record<Section, boolean>>(openSections(this.citationId() !== null));
  /** The stored citation the open sections were set for. */
  private sectionsFor: string | null = this.citationId();
  protected readonly whereSummary = computed(() => whereSummary(this.form(), !this.existing()));
  protected readonly nameCounts = computed(() => nameCounts(this.form().names));
  protected readonly factsSummary = computed(() => factsSummary(this.form().facts));
  protected readonly relationshipsSummary = computed(() => relationshipsSummary(this.form()));
  private readonly attempted = signal(false);
  /** A new citation's chosen image, held until the citation is saved. */
  private readonly file = signal<File | null>(null);
  /** Whether leaving now would lose anything: a change to the form, or a new citation's chosen image. */
  protected readonly unsaved = computed(() => this.changed() || this.file() !== null);
  /**
   * The repositories an image can be of: a stored citation's copies still in the form, since a copy removed there goes
   * with its images on the next save, or a new citation's rows with a repository chosen.
   */
  protected readonly imageTargets = computed<ImageCopy[]>(() =>
    this.existing()
      ? this.copies()
          .filter((copy) => this.form().locator.repositories.some((row) => row.id === copy.id))
          .map((copy) => ({ id: copy.id, name: copy.untrusted.repositoryName }))
      : this.form()
          .locator.repositories.filter(namesRepository)
          .map((row) => ({ id: String(row.key), name: row.repositoryName.trim() })),
  );
  /** Every stored copy, so an image keeps its repository's name while its copy is removed in the form and not yet saved. */
  protected readonly imageLabels = computed<ImageCopy[] | undefined>(() =>
    this.existing() ? this.copies().map((copy) => ({ id: copy.id, name: copy.untrusted.repositoryName })) : undefined,
  );
  /** The one the image panel has picked while there are several. */
  protected readonly imageTarget = signal<string | null>(null);
  private readonly imagePanel = viewChild.required(ImagePanel);
  private readonly formPanel = viewChild.required('formPanel', { read: ElementRef<HTMLElement> });
  /** The share of the width, in percent, the scan and the form opened with. */
  protected readonly split = readSplit();

  /** The draft kept for this citation from an earlier visit, shown until it is restored or discarded. */
  protected readonly offered = signal<CitationDraft | null>(null);
  private draftTimer: ReturnType<typeof setTimeout> | undefined;
  /** What the timer will keep, which leaving the screen keeps at once. */
  private waiting: { key: string; form: CitationForm } | null = null;

  /** Counts forms started in place, so the name rows, which keep their own searches, begin again with each. */
  protected readonly round = signal(0);
  /** The citation saved without its image, when the next citation was started anyway. */
  protected readonly imageNotSaved = signal<{ citationId: string; locator: string } | null>(null);

  protected readonly saving = signal(false);
  /** Whether a save of a stored citation went through and the citation is being read again, during which nothing more is saved. */
  private reading = false;
  protected readonly message = signal<string | null>(null);

  constructor() {
    inject(DestroyRef).onDestroy(() => this.keepWaiting());
    scrollToFragmentWhenReady(this.state);
    namePageWhenLoaded(this.state, 'citationId', (citation) => citation?.source.untrusted.title ?? '');
    // A load of the stored citation, by a route change or after a save, replaces the form and the copy it is compared with.
    effect(() => {
      const current = this.state();
      untracked(() => {
        if (current.status === 'ready' && current.value !== null) {
          this.openStored(current.value);
        } else if (current.status === 'ready' && this.draftCheckedFor !== draftKey(this.citationId())) {
          this.offerDraft();
        }
        if (current.status !== 'loading' && this.reading) {
          this.reading = false;
          this.saving.set(false);
        }
      });
    });
  }

  /** Keeps what is typed 500 ms after the last change, and forgets it when the form is back to its starting point. */
  private readonly keepDraft = effect(() => {
    const form = this.form();
    const ready = this.state().status === 'ready';
    untracked(() => {
      const key = draftKey(this.citationId());
      if (!ready || this.waiting?.key !== key) {
        // The address moved on to another citation: what was waiting belongs to the one before, and is kept now.
        this.keepWaiting();
      } else {
        this.stopWaiting();
      }
      // Until the citation the address names is opened, the form on the screen is still the one before's.
      if (!ready || this.draftCheckedFor !== key) {
        return;
      }
      const changed = this.changed();
      if (this.offered() !== null) {
        if (!changed) {
          return;
        }
        // Typing past the notice chooses what is on the screen over the draft that was offered.
        this.offered.set(null);
      }
      if (!changed) {
        clearDraft(key);
      } else {
        this.waiting = { key, form };
        this.draftTimer = setTimeout(() => this.keepWaiting(), 500);
      }
    });
  });
  /** The place whose draft was looked for, which is the citation the form on the screen belongs to. */
  private draftCheckedFor: string | null = null;

  private stopWaiting(): void {
    clearTimeout(this.draftTimer);
    this.waiting = null;
  }

  private keepWaiting(): void {
    if (this.waiting) {
      saveDraft(this.waiting.key, this.waiting.form);
    }
    this.stopWaiting();
  }

  /** Looks for a draft kept for the citation the address names. */
  private offerDraft(): void {
    this.draftCheckedFor = draftKey(this.citationId());
    this.offered.set(readDraft(this.draftCheckedFor));
  }

  /** Forgets the draft of the citation the address names, and any still waiting to be kept. */
  protected forgetDraft(): void {
    this.stopWaiting();
    clearDraft(draftKey(this.citationId()));
    this.offered.set(null);
  }

  protected restoreDraft(): void {
    const draft = this.offered();
    if (draft !== null) {
      this.offered.set(null);
      this.attempted.set(false);
      this.round.update((n) => n + 1);
      const loaded = this.loaded();
      this.form.set(withStoredRepositoriesFrom(withCitedPersonsFrom(withStoredRelationshipNotesFrom(draft.form, loaded), loaded), loaded));
    }
  }

  private openStored(view: CitationView): void {
    const form = formFromCitation(view);
    this.offerDraft();
    this.persons.forget();
    this.attempted.set(false);
    this.message.set(null);
    this.round.update((n) => n + 1);
    this.form.set(form);
    this.loaded.set(form);
    // Another citation opens as a stored one does; the same one read again after a save keeps the sections as they were.
    if (this.sectionsFor !== view.id) {
      this.sectionsFor = view.id;
      this.opened.set(openSections(true));
    }
    this.media.set(view.media);
    this.copies.set(view.repositories ?? []);
    this.sourceHoldings.set(view.source.holdings);
    this.sourceDate.set(sourceDateOf(view.source));
  }

  /** Puts back what was loaded. */
  protected discard(): void {
    this.attempted.set(false);
    this.message.set(null);
    this.round.update((n) => n + 1);
    this.form.set(this.loaded());
    this.forgetDraft();
  }

  /** Keeps the split the user dragged to, for the next citation opened. */
  protected keepSplit(sizes: number[]): void {
    try {
      window.localStorage.setItem(splitKey, JSON.stringify(sizes));
    } catch {
      // Without storage the split lasts as long as the screen.
    }
  }

  protected readonly shownProblems = computed(() => (this.attempted() ? problems(this.form()) : {}));
  /** The sections that hold a problem being shown, which their headings flag. */
  protected readonly troubled = computed(() => sectionsWith(Object.keys(this.shownProblems())));

  protected setOpened(section: Section, open: boolean): void {
    this.opened.update((opened) => ({ ...opened, [section]: open }));
  }

  /** How many names, facts and relationships a save would send. */
  protected readonly counts = computed(() => {
    if (this.existing()) {
      return { names: 0, facts: 0, relationships: 0 };
    }
    const request = toSaveRequest(this.form());
    return { names: request.names?.length ?? 0, facts: request.facts?.length ?? 0, relationships: request.relationships?.length ?? 0 };
  });

  /** Holds a new citation's image until it is saved; a stored citation's goes up at once. */
  protected imageChosen(file: File): void {
    const id = this.citationId();
    if (id === null) {
      this.file.set(file);
      return;
    }
    this.uploadMessage.set(null);
    this.uploading.set(true);
    const targets = this.imageTargets();
    const holding = targets.length === 1 ? targets[0].id : this.imageTarget();
    this.edits.uploadMedia(id, file, undefined, holding ?? undefined).subscribe({
      next: () => {
        this.uploading.set(false);
        if (this.imageFailed()) {
          // The citation has its image now, so the address stops saying it has none.
          void this.router.navigate([], { relativeTo: this.route, queryParams: { imageFailed: null }, queryParamsHandling: 'merge', replaceUrl: true });
        }
        // Only the images are read again, so what is typed stays as it is.
        this.readAgain((view) => this.media.set(view.media));
      },
      error: (error: unknown) => {
        this.uploading.set(false);
        this.uploadMessage.set(writeMessage(error));
      },
    });
  }

  protected editSource(): void {
    const source = this.loaded().source;
    const holdings = holdingInputs(this.sourceHoldings());
    const storedHoldings = storedHoldingsOf(this.sourceHoldings());
    openEditDialog<string>(
      this.dialogs,
      SourceDialog,
      { sourceId: source.id, title: source.title, notes: source.notes, ...this.sourceDate(), holdings, storedHoldings },
      () => this.sourceEdited(),
    );
  }

  /** Reads the stored citation again without replacing the form, for the part of it that something other than a save changed. */
  private readAgain(take: (view: CitationView) => void): void {
    const id = this.citationId();
    if (id !== null) {
      this.api.citation(id).subscribe(take);
    }
  }

  /** Reads the stored citation again and takes one part of it into both the form and the copy it is compared with. */
  private takeFromStored(take: (form: CitationForm, view: CitationView) => CitationForm): void {
    this.readAgain((view) => {
      this.form.update((form) => take(form, view));
      this.loaded.update((form) => take(form, view));
    });
  }

  /** Takes the source's new title, notes and holdings, and only those. */
  private sourceEdited(): void {
    this.readAgain((view) => {
      const { title, notes } = view.source.untrusted;
      const take = (form: CitationForm): CitationForm => ({ ...form, source: { ...form.source, title, notes: notes ?? '' } });
      this.form.update(take);
      this.loaded.update(take);
      this.sourceHoldings.set(view.source.holdings);
      this.sourceDate.set(sourceDateOf(view.source));
    });
  }

  protected deleteCitation(): void {
    const id = this.citationId();
    if (id !== null) {
      const context = { citationId: id, ...deletionCounts(this.loaded()) };
      openEditDialog(this.dialogs, DeleteCitationDialog, context, () => {
        this.forgetDraft();
        void this.router.navigateByUrl('/');
      });
    }
  }

  protected changeRemoval(change: RemovalChange): void {
    this.form.update((form) => withRemoval(form, change));
  }

  /** Takes the relationships' new types, statuses and counts, and only those. */
  protected relationshipEdited(): void {
    this.takeFromStored(withStoredRelationshipsFrom);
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

  protected setLocator(key: 'locator' | 'date' | 'notes', event: Event): void {
    const value = (event.target as HTMLInputElement | HTMLTextAreaElement).value;
    this.setLocatorValue(key, value);
  }

  protected setLocatorValue(key: 'locator' | 'date' | 'notes', value: string | null | undefined): void {
    this.form.update((form) => ({ ...form, locator: { ...form.locator, [key]: value ?? '' } }));
  }

  protected setSourceNotes(event: Event): void {
    this.setSource({ notes: (event.target as HTMLTextAreaElement).value });
  }

  /** Adds a row to the Repositories list, with nothing chosen yet. */
  protected addRepository(): void {
    this.form.update((form) => ({
      ...form,
      locator: { ...form.locator, repositories: [...form.locator.repositories, emptyRepositoryRow(nextKey(form.locator.repositories))] },
    }));
  }

  /** Changes the row with this key. */
  protected changeRepository(key: number, change: Partial<RepositoryRow>): void {
    this.form.update((form) => ({
      ...form,
      locator: { ...form.locator, repositories: form.locator.repositories.map((row) => (row.key === key ? { ...row, ...change } : row)) },
    }));
  }

  protected setRepositoryText(key: number, field: 'locator' | 'url', event: Event): void {
    this.changeRepository(key, { [field]: (event.target as HTMLInputElement).value });
  }

  protected typedRepository(key: number, repositoryName: string): void {
    this.changeRepository(key, { repositoryName, repositoryId: null, chosen: false });
  }

  protected pickedRepository(key: number, hit: SearchHit): void {
    this.changeRepository(key, { repositoryName: hit.untrusted.nameAsWritten ?? '', repositoryId: hit.id, chosen: true });
  }

  protected newRepository(key: number, repositoryName: string): void {
    this.changeRepository(key, { repositoryName, repositoryId: null, chosen: true });
  }

  /** Takes the row out of the list, after asking when it is a stored copy that holds images, which go with it when the citation is saved. */
  protected removeRepository(row: RepositoryRow): void {
    const drop = () =>
      this.form.update((form) => ({ ...form, locator: { ...form.locator, repositories: form.locator.repositories.filter((r) => r.key !== row.key) } }));
    // Counted from the images shown now, which include any uploaded since the citation was read.
    const count = row.id === null ? 0 : this.media().filter((item) => item.citationHoldingId === row.id).length;
    if (count === 0) {
      drop();
      return;
    }
    const images = `${count} ${count === 1 ? 'image' : 'images'}`;
    askToConfirm(
      this.dialogs,
      {
        title: 'Remove repository',
        text: `Saving will remove ${row.repositoryName} from this citation, and its ${images} with it.`,
        confirmLabel: 'Remove',
      },
      drop,
    );
  }

  protected save(event: Event, startNext = false): void {
    event.preventDefault();
    if (this.saving()) {
      return;
    }
    this.attempted.set(true);
    const form = this.form();
    const found = Object.keys(problems(form));
    if (found.length > 0) {
      // A problem in a folded section would go unseen, so its section opens.
      this.opened.update((opened) => {
        const next = { ...opened };
        sectionsWith(found).forEach((section) => (next[section] = true));
        return next;
      });
      return;
    }
    const id = this.citationId();
    const file = id === null ? this.file() : null;
    const rows = form.locator.repositories.filter(namesRepository);
    // With several rows the image goes to the one picked in the panel; with one the server takes the only copy.
    const row = rows.length > 1 ? rows.find((r) => String(r.key) === this.imageTarget()) : undefined;
    if (file && (rows.length === 0 || (rows.length > 1 && !row))) {
      this.message.set(rows.length === 0 ? noImageRepositoryMessage : pickImageRepositoryMessage);
      return;
    }
    this.message.set(null);
    this.saving.set(true);
    // New places a fact line typed are created first; the form then holds them, so a save that fails does not create them twice.
    withPlacesCreated(form, (names, parentPlaceId) => this.edits.createPlacePath(names, parentPlaceId)).subscribe({
      next: (ready) => {
        if (ready !== form) {
          // Only the places change, on the lines that still hold the new places that were created, so what was typed
          // while they were being created stays.
          const created = new Map(form.facts.map((line, i) => [line.key, { chosen: line.place, place: ready.facts[i].place }]));
          this.form.update((current) => ({
            ...current,
            facts: current.facts.map((line) => {
              const done = created.get(line.key);
              return done && done.chosen !== done.place && line.place === done.chosen ? { ...line, place: done.place } : line;
            }),
          }));
        }
        if (id !== null) {
          this.saveChanges(id, ready);
        } else {
          this.saveNew(ready, file, row, startNext);
        }
      },
      error: (error: unknown) => {
        this.saving.set(false);
        this.message.set(writeMessage(error));
      },
    });
  }

  private saveNew(form: CitationForm, file: File | null, row: RepositoryRow | undefined, startNext: boolean): void {
    this.imageNotSaved.set(null);
    this.saving.set(true);
    const upload = (citationId: string) =>
      file && row
        ? this.api.citation(citationId).pipe(
            switchMap((view) => this.edits.uploadMedia(citationId, file, undefined, copyOf(view, row))),
          )
        : this.edits.uploadMedia(citationId, file!);
    this.edits
      .saveNewCitation(toSaveRequest(form))
      .pipe(
        switchMap(({ citationId, sourceId }) =>
          file
            ? upload(citationId).pipe(
                map(() => ({ citationId, sourceId, imageFailed: false })),
                catchError(() => of({ citationId, sourceId, imageFailed: true })),
              )
            : of({ citationId, sourceId, imageFailed: false }),
        ),
        finalize(() => this.saving.set(false)),
      )
      .subscribe({
        next: ({ citationId, sourceId, imageFailed }) => {
          this.forgetDraft();
          if (startNext) {
            this.startNext(form, sourceId, citationId, imageFailed);
          } else {
            void this.router.navigate(['/citations', citationId], imageFailed ? { queryParams: { imageFailed: 1 } } : {});
          }
        },
        error: (error: unknown) => this.message.set(writeMessage(error)),
      });
  }

  private saveChanges(id: string, form: CitationForm): void {
    this.message.set(null);
    this.saving.set(true);
    this.edits
      .saveCitation(id, toSaveRequest(form, this.loaded()))
      .subscribe({
        // The form still differs from the loaded copy until the citation is read again, so the save stays closed until then.
        next: () => {
          this.forgetDraft();
          this.reading = true;
          this.saved.next();
        },
        error: (error: unknown) => {
          this.saving.set(false);
          this.message.set(writeMessage(error));
        },
      });
  }

  /** Replaces the form with the one for the next citation in the same register, and goes back to its top. */
  private startNext(saved: CitationForm, sourceId: string, citationId: string, imageFailed: boolean): void {
    // The save may have given the people it named new facts and relationships.
    this.persons.forget();
    this.file.set(null);
    this.imagePanel().clear();
    this.imageTarget.set(null);
    this.attempted.set(false);
    this.round.update((n) => n + 1);
    const next = nextCitationForm(saved, sourceId);
    this.form.set(next);
    // The prefilled form is where the next citation starts, so it alone is not a change.
    this.loaded.set(next);
    this.imageNotSaved.set(imageFailed ? { citationId, locator: saved.locator.locator.trim() } : null);
    // Below the wide layout the page scrolls; from it the form scrolls in its own panel.
    window.scrollTo(0, 0);
    this.formPanel().nativeElement.scrollTop = 0;
  }
}
