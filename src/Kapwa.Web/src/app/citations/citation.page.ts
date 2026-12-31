import { DatePipe, NgTemplateOutlet } from '@angular/common';
import { Component, DestroyRef, ElementRef, Injector, afterNextRender, computed, effect, inject, signal, untracked, viewChild } from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideChevronDown, lucideFileText, lucidePanelLeftClose, lucidePanelLeftOpen, lucidePlus } from '@ng-icons/lucide';
import { HlmBadge } from '@spartan-ng/helm/badge';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmCollapsibleImports } from '@spartan-ng/helm/collapsible';
import { HlmDropdownMenuImports } from '@spartan-ng/helm/dropdown-menu';
import { HlmFieldImports } from '@spartan-ng/helm/field';
import { HlmInput } from '@spartan-ng/helm/input';
import { HlmLabel } from '@spartan-ng/helm/label';
import { HlmResizableImports } from '@spartan-ng/helm/resizable';
import { HlmSwitchImports } from '@spartan-ng/helm/switch';
import { HlmTextarea } from '@spartan-ng/helm/textarea';
import { HlmDialogService } from '@spartan-ng/helm/dialog';
import { Observable, Subject, catchError, concatMap, filter, finalize, from, map, of, switchMap, toArray } from 'rxjs';
import { DateInput } from '../edit/date-input';
import { SourceDate, sourceDateOf } from '../sources/source-dialog';
import { ApiService } from '../core/api.service';
import { EditService, writeMessage } from '../core/edit.service';
import { formatDate } from '../core/dates';
import { filterImageFiles, shownFileName } from '../core/files';
import { label } from '../core/labels';
import { rememberOpened } from '../core/kept-records';
import { LoadFailed } from '../core/load-failed';
import { citationLocator } from '../core/locator';
import { MissingRecord } from '../core/missing-record';
import { CitationHoldingView, CitationView, MediaView, PersonView, SearchHit } from '../core/models';
import { PinButton } from '../core/pin-button';
import { isNotFound, loadByRoute, namePageWhenLoaded, readyValue, scrollToFragmentWhenReady } from '../core/route-load';
import { SessionService } from '../core/session.service';
import { Toasts } from '../core/toasts';
import { WebLink } from '../core/web-link';
import { Confirmations } from '../edit/confirm-dialog';
import { FactDialog, factContext } from '../edit/fact-dialog';
import { askToConfirm, confirmThen, openEditDialog, openReloadingDialog } from '../edit/open-dialog';
import { RecordActions } from '../edit/record-actions';
import { RelationshipDialog, relationshipContext } from '../edit/relationship-dialog';
import { factTitle, joinKnown, personName } from '../persons/person-lines';
import { LinkedMemos } from '../memos/linked-memos';
import {
  CitationForm,
  FactLine,
  FamilyLine,
  NameRow,
  RepositoryRow,
  SourceChoice,
  deletionCounts,
  emptyForm,
  emptyRepositoryRow,
  formFromCitation,
  nextCitationForm,
  nextKey,
  problems,
  toSaveRequest,
  withLinkedFrom,
  withNames,
  withPlacesCreated,
  withStoredCitesFrom,
  withStoredPrivacyFrom,
  withStoredRepositoriesFrom,
  withStoredTextFrom,
  withUnlinked,
  isBlank,
  TextForm,
  sourceChanged,
} from './citation-form';
import { CitationPeople } from './citation-people';
import { CitationText } from './citation-text';
import { CitationDraft, clearDraft, draftKey, readDraft, saveDraft } from './citation-draft';
import { CitationImageDialog, CitationImageDialogContext, CitationImageDialogResult } from './citation-image-dialog';
import { DeleteCitationDialog } from './delete-citation-dialog';
import { CitationPersons } from './citation-persons';
import { scrollToDrawn } from './scroll-to-drawn';
import { ImagePanel } from './image-panel';
import { ImageActionTarget, ImageCopy, PendingImage } from './image-viewer';
import { SupportLine } from './supports';
import { isDetailsProblem, isTextProblem } from './problem-places';
import { Typeahead } from '../edit/typeahead';
import { HlmAlertImports } from '@spartan-ng/helm/alert';
import { HlmItemImports } from '@spartan-ng/helm/item';
import { IssueNotice } from '../issues/issue-notice';

/** Where the share of the width the user gave the scan and the form is kept, for every citation. */
export const splitKey = 'kapwa.citationSplit';
const recordSplitKey = 'kapwa.citationRecordSplit';

/** The split kept under a key from an earlier visit, or the default when none was kept or it cannot be read. */
function readSplit(key: string, fallback: number[]): number[] {
  try {
    const kept: unknown = JSON.parse(window.localStorage.getItem(key) ?? 'null');
    if (Array.isArray(kept) && kept.length === 2 && kept.every((size) => typeof size === 'number' && size > 0 && size < 100)) {
      return kept;
    }
  } catch {
    // Storage that is blocked or holds something else gives the even split.
  }
  return fallback;
}

/** Keeps a split under a key for the next visit. */
function writeSplit(key: string, sizes: number[]): void {
  try {
    window.localStorage.setItem(key, JSON.stringify(sizes));
  } catch {
    // Without storage the split lasts as long as the screen.
  }
}

/** Whether a new citation's folded away part holds anything, so it has to be seen. */
function holdsRepositoriesOrNotes(form: CitationForm): boolean {
  return form.locator.repositories.length > 0 || form.locator.notes.trim() !== '';
}

/**
 * The screen that enters a register citation, or changes a stored one: a header with the citation's name, and under it
 * the image on the left and one form on the right, with a handle between them that moves the split. Save buttons appear
 * in a full-width bar pinned to the bottom whenever anything is unsaved; a new citation with nothing unsaved keeps them
 * in its header so a prefilled form can be saved at once.
 */
@Component({
  imports: [IssueNotice, HlmItemImports, HlmAlertImports, 
    DatePipe,
    DateInput,
    LoadFailed,
    MissingRecord,
    RouterLink,
    CitationText,
    ImagePanel,
    CitationPeople,
    NgIcon,
    NgTemplateOutlet,
    Typeahead,
    HlmBadge,
    HlmButton,
    HlmCollapsibleImports,
    HlmDropdownMenuImports,
    HlmFieldImports,
    HlmInput,
    HlmLabel,
    HlmResizableImports,
    HlmSwitchImports,
    HlmTextarea,
    PinButton,
    RecordActions,
    WebLink,
    LinkedMemos,
  ],
  providers: [CitationPersons, provideIcons({ lucideChevronDown, lucideFileText, lucidePanelLeftClose, lucidePanelLeftOpen, lucidePlus })],
  templateUrl: './citation.page.html',
})
export class CitationPage {
  protected readonly session = inject(SessionService);
  private readonly edits = inject(EditService);
  private readonly router = inject(Router);
  private readonly toasts = inject(Toasts);
  private readonly persons = inject(CitationPersons);
  private readonly api = inject(ApiService);
  private readonly route = inject(ActivatedRoute);
  private readonly dialogs = inject(HlmDialogService);
  private readonly confirmations = inject(Confirmations);
  private readonly injector = inject(Injector);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly imagePanel = viewChild(ImagePanel);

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
  /** Fires when a save has succeeded, or the user asks after a failed load, so the stored citation is read again. */
  protected readonly again = new Subject<void>();
  protected readonly state = loadByRoute((params) => {
    const id = params.get('citationId');
    return id ? this.api.citation(id) : of(null);
  }, this.again);
  /** The stored citation as last read, or null while it is loading and for a new one. */
  protected readonly stored = readyValue(this.state);

  protected readonly label = label;
  protected readonly formatDate = formatDate;

  private readonly blank = emptyForm();
  protected readonly form = signal<CitationForm>(this.blank);
  /** The form as the stored citation was read, which what is typed is compared with. */
  protected readonly loaded = signal<CitationForm>(this.blank);
  protected readonly media = signal<MediaView[]>([]);
  /** The stored citation's source date, kept outside the form so the draft's shape does not change. */
  protected readonly sourceDate = signal<SourceDate>({ date: null });
  /** Whether the public and guests are kept from the stored citation, by its own switch or by its source's. */
  protected readonly hidden = signal(false);
  protected readonly uploading = signal(false);
  protected readonly uploadMessage = signal<string | null>(null);
  /** The stored citation's copies, each shown under the source's title with its link, or its holding's when it has none. */
  protected readonly copies = signal<CitationHoldingView[]>([]);
  /** Whether something on a stored citation differs from what was loaded. */
  protected readonly changed = computed(() => JSON.stringify(this.form()) !== JSON.stringify(this.loaded()));
  /** Where the citation is in its source, which is its heading, or just that it is a citation when it does not say. */
  protected readonly heading = computed(() => this.loaded().locator.locator.trim() || 'Citation');

  /** Whether a stored citation shows the boxes of its own details in place of their text. */
  protected readonly detailsOpen = signal(false);
  /** Whether the Source box holds a source other than the one the stored citation is under. */
  protected readonly sourceChanged = computed(() => {
    return sourceChanged(this.form().source, this.loaded());
  });
  /** Whether a new citation's repositories and notes are unfolded. Nothing but the user folds them again. */
  protected readonly repositoriesOpen = signal(false);
  private readonly attempted = signal(false);
  /** A new citation's staged images, held in the browser until the citation is saved. */
  protected readonly pendingImages = signal<PendingImage[]>([]);
  private nextPendingId = 0;
  /** How many stored or staged images the citation currently holds. */
  protected readonly imageCount = computed(() => (this.pendingImages().length > 0 ? this.pendingImages().length : this.media().length));
  /** Whether the citation currently holds at least one stored or pending image. */
  protected readonly hasImage = computed(() => this.imageCount() > 0);
  /** Whether the user collapsed the desktop image pane to give the form full width. */
  protected readonly imageHidden = signal(false);
  /** Whether the citation has a transcription or a translation, in the form or as stored. */
  protected readonly hasText = computed(() => {
    const has = (text: TextForm) => !isBlank(text.transcription) || text.translations.length > 0;
    return has(this.form().text) || has(this.loaded().text);
  });
  /** Whether the record pane holds the texts; it does not change while the user types. */
  protected readonly showsText = computed(() => this.hasText() || this.session.canEdit());
  /** Whether there is an image or a text to show in the record pane. */
  protected readonly hasRecord = computed(() => this.hasImage() || this.hasText() || this.textStarted());
  /** Shows the side-by-side split whenever the record pane has something and is not hidden. */
  protected readonly showSplit = computed(() => this.hasRecord() && !this.imageHidden());
  /** Whether the form holds the buttons that add an image or a transcription: the citation has no image, and the record pane is not showing. */
  protected readonly offersRecord = computed(() => !this.hasImage() && !this.showSplit() && this.session.canEdit());
  /** Formatted record date shown in the header metadata line. */
  protected readonly recordDateDisplay = computed(() => formatDate(this.loaded().locator.date.trim()));
  /** Whether leaving now would lose anything: a change to the form, or a new citation's staged images. */
  protected readonly unsaved = computed(() => this.changed() || this.pendingImages().length > 0);
  /** The copies the From choice lists: the stored citation's, as loaded, since a copy must exist to be named. */
  protected readonly imageCopies = computed<ImageCopy[]>(() =>
    this.copies().map((copy) => ({ id: copy.id, name: copy.untrusted.repositoryName })),
  );
  private readonly formPanel = viewChild<ElementRef<HTMLElement>>('formPanel');
  /** The share of the width, in percent, the image and the form opened with (updated as the user drags). */
  protected split = readSplit(splitKey, [50, 50]);
  /** The share of the pane's height, in percent, the image and the text opened with. */
  protected recordSplit = readSplit(recordSplitKey, [60, 40]);

  /** The draft kept for this citation from an earlier visit, shown until it is restored or discarded. */
  protected readonly offered = signal<CitationDraft | null>(null);
  private draftTimer: ReturnType<typeof setTimeout> | undefined;
  /** What the timer will keep, which leaving the screen keeps at once. */
  private waiting: { key: string; form: CitationForm; wasPrivate: boolean } | null = null;

  /** Counts forms started in place, so the name rows, which keep their own searches, begin again with each. */
  protected readonly round = signal(0);
  /** Whether an editor pressed Add transcription on a citation with neither an image nor a text. */
  protected readonly textStarted = signal(false);
  /** How many saves a problem in a text has blocked. */
  protected readonly blockedSaves = signal(0);

  /** Starts the forms over, and with them the pane a started text opened. */
  private nextRound(): void {
    this.round.update((n) => n + 1);
    this.textStarted.set(false);
  }
  /** The citation saved without its image, when the next citation was started anyway. */
  protected readonly imageNotSaved = signal<{ citationId: string; locator: string } | null>(null);

  protected readonly saving = signal(false);
  /** Whether a save of a stored citation went through and the citation is being read again, during which nothing more is saved. */
  private reading = false;
  /** How many saves of a stored citation went through. A read started before one of them holds what it replaced. */
  private savesDone = 0;
  protected readonly message = signal<string | null>(null);

  private readonly destroyed = inject(DestroyRef);

  constructor() {
    this.destroyed.onDestroy(() => {
      this.keepWaiting();
      this.clearPendingImages();
    });
    scrollToFragmentWhenReady(this.state);
    // Citations of one source share its title, so the tab puts where in the source before it.
    namePageWhenLoaded(
      this.state,
      'citationId',
      (citation) => citation?.source.untrusted.title ?? '',
      (citation) => (citation ? joinKnown([citationLocator(citation), citation.source.untrusted.title], ', ') : ''),
    );
    rememberOpened('citation', computed(() => this.stored()?.id ?? null));
    // Another citation opens with its image showing and any earlier upload state cleared; the same one read again keeps it hidden.
    effect(() => {
      this.citationId();
      untracked(() => {
        this.imageHidden.set(false);
        this.uploading.set(false);
        this.uploadMessage.set(null);
      });
    });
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
          this.toasts.success('Saved');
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
        this.waiting = { key, form, wasPrivate: this.loaded().locator.isPrivate };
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
      saveDraft(this.waiting.key, this.waiting.form, this.waiting.wasPrivate);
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
      this.nextRound();
      const loaded = this.loaded();
      const form = withStoredPrivacyFrom(draft.form, loaded, draft.wasPrivate);
      const restored = withStoredTextFrom(withStoredRepositoriesFrom(withStoredCitesFrom(form, loaded), loaded), loaded);
      this.form.set(restored);
      if (holdsRepositoriesOrNotes(restored)) {
        this.repositoriesOpen.set(true);
      }
    }
  }

  private openStored(view: CitationView): void {
    const form = formFromCitation(view);
    this.offerDraft();
    this.persons.forget();
    this.attempted.set(false);
    this.message.set(null);
    this.detailsOpen.set(false);
    this.nextRound();
    this.form.set(form);
    this.loaded.set(form);
    this.media.set(view.media);
    this.copies.set(view.repositories ?? []);
    this.sourceDate.set(sourceDateOf(view.source));
    this.hidden.set(view.isPrivate || view.source.isPrivate);
  }

  /** Opens the boxes of the details, which may be drawn above or below what is on the screen. */
  protected editDetails(): void {
    this.detailsOpen.set(true);
    scrollToDrawn(this.host, this.injector, '[data-source-box]');
  }

  protected startText(): void {
    this.textStarted.set(true);
  }

  protected setText(text: TextForm): void {
    this.form.update((form) => ({ ...form, text }));
  }

  /** Keeps the split of the record pane the user dragged to, for the next citation opened. */
  protected keepRecordSplit(sizes: number[]): void {
    this.recordSplit = sizes;
    writeSplit(recordSplitKey, sizes);
  }

  protected toggleImagePane(): void {
    this.imageHidden.update((hidden) => !hidden);
  }

  /** Puts back what was loaded. */
  protected discard(): void {
    this.attempted.set(false);
    this.message.set(null);
    this.detailsOpen.set(false);
    this.nextRound();
    this.form.set(this.loaded());
    this.forgetDraft();
  }

  /** Keeps the split the user dragged to, for the next citation opened. */
  protected keepSplit(sizes: number[]): void {
    this.split = sizes;
    writeSplit(splitKey, sizes);
  }

  protected readonly shownProblems = computed(() => (this.attempted() ? problems(this.form()) : {}));

  protected onFormDragOver(event: Event): void {
    const types = (event as DragEvent).dataTransfer?.types;
    if (types && Array.from(types).includes('Files')) {
      event.preventDefault();
    }
  }

  protected onFormDrop(event: Event): void {
    if ((event.target as HTMLElement | null)?.closest('[data-drop-area]')) {
      return;
    }
    const files = Array.from((event as DragEvent).dataTransfer?.files ?? []);
    if (files.length === 0) {
      return;
    }
    event.preventDefault();
    if (!this.session.canEdit() || this.uploading()) {
      return;
    }
    const { valid, message } = filterImageFiles(files);
    if (valid.length === 0) {
      this.uploadMessage.set(message);
      return;
    }
    this.imagesChosen(valid, message);
  }

  /** Stages a new citation's images until it is saved; a stored citation's upload at once, one after another. */
  protected imagesChosen(files: File[], warning: string | null = null): void {
    if (files.length === 0) {
      return;
    }
    const id = this.citationId();
    if (id === null) {
      this.uploadMessage.set(warning);
      const hadImages = this.pendingImages().length > 0;
      const added: PendingImage[] = files.map((file) => ({
        id: `pending-${++this.nextPendingId}`,
        file,
        url: URL.createObjectURL(file),
        name: null,
      }));
      this.pendingImages.update((current) => [...current, ...added]);
      this.imageHidden.set(false);
      if (hadImages) {
        afterNextRender(() => this.imagePanel()?.showLast(), { injector: this.injector });
      }
      return;
    }
    const hadImages = this.media().length > 0;
    this.uploadMessage.set(warning);
    this.uploading.set(true);
    from(files)
      .pipe(
        concatMap((file) =>
          this.edits.uploadMedia(id, file).pipe(
            map(() => ({ ok: true as const })),
            catchError((error: unknown) => of({ ok: false as const, error })),
          ),
        ),
        toArray(),
        takeUntilDestroyed(this.destroyed),
        filter(() => this.citationId() === id),
      )
      .subscribe((results) => {
        this.uploading.set(false);
        const anySaved = results.some((r) => r.ok);
        const failed = results.find((r) => !r.ok);
        if (failed && !failed.ok) {
          this.uploadMessage.set(writeMessage(failed.error));
        }
        if (anySaved) {
          this.imageHidden.set(false);
          if (this.imageFailed()) {
            // The citation has its image now, so the address stops saying it has none.
            void this.router.navigate([], { relativeTo: this.route, queryParams: { imageFailed: null }, queryParamsHandling: 'merge', replaceUrl: true });
          }
          // Only the images are read again, so what is typed stays as it is.
          this.readAgain((view) => {
            this.media.set(view.media);
            if (hadImages) {
              afterNextRender(() => this.imagePanel()?.showLast(), { injector: this.injector });
            }
          });
        }
      });
  }

  /** Opens the details dialog to rename an image or, on a stored citation, change the repository copy it came from. */
  protected editImage(target: ImageActionTarget): void {
    this.uploadMessage.set(null);
    if (target.kind === 'pending') {
      const context: CitationImageDialogContext = { kind: 'pending', pending: target.pending, dimensions: target.dimensions };
      openEditDialog<CitationImageDialogResult>(this.dialogs, CitationImageDialog, context, (result) => {
        if (result && result !== true) {
          this.pendingImages.update((list) =>
            list.map((item) => (item.id === target.pending.id ? { ...item, name: result.name } : item)),
          );
        }
      });
      return;
    }
    const context: CitationImageDialogContext = {
      kind: 'stored',
      media: target.media,
      copies: this.imageCopies(),
      dimensions: target.dimensions,
    };
    openEditDialog<CitationImageDialogResult>(this.dialogs, CitationImageDialog, context, () => {
      this.readAgain((view) => this.media.set(view.media));
      this.toasts.success('Saved');
    });
  }

  /** Confirms and removes the current stored or staged image. */
  protected removeImage(target: ImageActionTarget): void {
    this.uploadMessage.set(null);
    if (target.kind === 'pending') {
      const name = shownFileName(target.pending.name ?? (target.pending.file.name || null));
      askToConfirm(
        this.confirmations,
        { title: 'Remove image', text: `Remove ${name} from this unsaved citation?`, confirmLabel: 'Remove' },
        () => {
          URL.revokeObjectURL(target.pending.url);
          this.pendingImages.update((list) => list.filter((item) => item.id !== target.pending.id));
        },
      );
      return;
    }
    const name = shownFileName(target.media.untrusted.name ?? target.media.untrusted.originalFileName);
    confirmThen(
      this.confirmations,
      { title: 'Remove image', text: `Remove ${name} from this citation?`, confirmLabel: 'Remove' },
      () => this.edits.deleteMedia(target.media.mediaId),
      () => {
        this.readAgain((view) => this.media.set(view.media));
        this.toasts.success('Image removed');
      },
      (text) => this.uploadMessage.set(text),
    );
  }

  /**
   * Reads a stored citation again outside the page's own load. An answer that comes after the address moved on, or after a
   * save went through, is dropped: the save's own read brings what is stored now.
   */
  private readStored(citationId: string): Observable<CitationView> {
    const savesDone = this.savesDone;
    return this.api
      .citation(citationId)
      .pipe(
        takeUntilDestroyed(this.destroyed),
        filter(() => this.citationId() === citationId && this.savesDone === savesDone),
      );
  }

  /** Reads the stored citation again without replacing the form, for the part of it that something other than a save changed. */
  private readAgain(take: (view: CitationView) => void): void {
    const id = this.citationId();
    if (id !== null) {
      this.readStored(id).subscribe(take);
    }
  }

  /** Whether the person of a clicked line is being read, during which another click opens nothing. */
  private opening = false;

  /**
   * Opens the dialog of the fact or relationship a supported line stands for, which saves on its own. The dialog starts
   * from the person read now, since the citation's read lacks much of what it edits. A new citation has such lines too,
   * the ones linked there.
   */
  protected openSupport(line: SupportLine): void {
    const citationId = this.citationId();
    const { kind, targetId, personId } = line;
    if (this.opening || targetId === null || personId === null) {
      return;
    }
    this.opening = true;
    // Discard changes and the next citation start the form over, so what was asked for is no longer wanted.
    const round = this.round();
    const moved = () => this.citationId() !== citationId;
    const takeCitation = () => {
      if (citationId !== null) {
        this.takeStored(citationId);
      } else {
        this.persons.forget();
      }
    };
    const missing = () => {
      this.toasts.error(`That ${kind} is no longer in the tree`);
      takeCitation();
      if (line.state === 'linked') {
        this.form.update((form) => withLinkedFrom(form, kind, targetId, null));
      }
    };
    const reload = () => {
      takeCitation();
      if (line.state === 'linked') {
        this.takeLinked(kind, targetId, personId, () => !moved() && this.round() === round);
      }
    };
    this.api
      .person(personId)
      .pipe(
        finalize(() => (this.opening = false)),
        takeUntilDestroyed(this.destroyed),
      )
      .subscribe({
        next: (person) => {
          // The address may have moved on to another citation while the person was read.
          if (moved()) {
            return;
          }
          if (kind === 'fact') {
            const fact = person.facts.find((f) => f.id === targetId);
            if (fact) {
              openReloadingDialog(this.dialogs, FactDialog, factContext(fact, factTitle(person, fact), person.id), reload);
              return;
            }
          } else {
            const relationship = person.relationships.find((r) => r.id === targetId);
            if (relationship) {
              const context = relationshipContext(relationship, { id: person.id, name: personName(person) });
              openReloadingDialog(this.dialogs, RelationshipDialog, context, reload);
              return;
            }
          }
          missing();
        },
        error: (error: unknown) => {
          if (isNotFound(error)) {
            missing();
          } else {
            this.toasts.error(`Could not open the ${kind}`, writeMessage(error));
          }
        },
      });
  }

  /**
   * Reads the person again after the dialog of a fact or relationship linked here saved, and gives the line what the tree
   * holds now, or drops it when the person no longer has it. The line is not part of the citation yet, so reading the
   * citation says nothing of it.
   */
  private takeLinked(kind: 'fact' | 'relationship', targetId: string, personId: string, wanted: () => boolean): void {
    const take = (person: PersonView | null) => {
      if (wanted()) {
        this.form.update((form) => withLinkedFrom(form, kind, targetId, person));
      }
    };
    this.api
      .person(personId)
      .pipe(takeUntilDestroyed(this.destroyed))
      .subscribe({
        next: take,
        error: (error: unknown) => {
          if (isNotFound(error)) {
            take(null);
          } else {
            this.toasts.error(`Could not read the ${kind} again`, writeMessage(error));
          }
        },
      });
  }

  /**
   * Reads the stored citation again after a fact or relationship it supports changed outside the page's save. With
   * nothing unsaved the citation is opened whole. Otherwise only what it cites is taken, into both the form and the copy
   * it is compared with, so what was typed stays and what was changed elsewhere is not counted as unsaved.
   */
  private takeStored(citationId: string): void {
    this.persons.forget();
    this.readStored(citationId).subscribe({
      next: (view) => {
        if (!this.changed()) {
          this.openStored(view);
          return;
        }
        const read = formFromCitation(view);
        this.form.update((form) => withStoredCitesFrom(form, read));
        this.loaded.update((form) => withStoredCitesFrom(form, read));
      },
      error: (error: unknown) => this.toasts.error('Could not read the citation again', writeMessage(error)),
    });
  }

  protected deleteCitation(): void {
    const id = this.citationId();
    if (id !== null) {
      const context = { citationId: id, ...deletionCounts(this.loaded()) };
      openEditDialog(
        this.dialogs,
        DeleteCitationDialog,
        context,
        () => {
          this.forgetDraft();
          void this.router.navigateByUrl('/citations');
        },
        undefined,
        { role: 'alertdialog', closeOnOutsidePointerEvents: false, showCloseButton: false },
      );
    }
  }

  protected setUnlinked({ citationLinkId, unlinked }: { citationLinkId: string; unlinked: boolean }): void {
    this.form.update((form) => withUnlinked(form, citationLinkId, unlinked));
  }

  protected setSource(change: Partial<SourceChoice>): void {
    this.form.update((form) => ({ ...form, source: { ...form.source, ...change } }));
  }

  protected typedSource(title: string): void {
    this.setSource({ mode: 'none', id: null, title, ...this.withoutStoredNotes() });
  }

  protected pickedSource(hit: SearchHit): void {
    const stored = this.loaded().source;
    const notes = this.existing() && hit.id === stored.id ? { notes: stored.notes } : this.withoutStoredNotes();
    this.setSource({ mode: 'existing', id: hit.id, title: hit.untrusted.nameAsWritten ?? '', ...notes });
  }

  protected newSource(title: string): void {
    this.setSource({ mode: 'new', id: null, title, ...this.withoutStoredNotes() });
  }

  /**
   * Empty notes when the Source box still holds the stored citation's source, and nothing otherwise: the notes of the
   * source a citation leaves are never carried into a new one, and notes typed for a new source stay through a change of its title.
   */
  private withoutStoredNotes(): Partial<SourceChoice> {
    const source = this.form().source;
    return this.existing() && source.mode === 'existing' && source.id === this.loaded().source.id ? { notes: '' } : {};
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

  protected setPrivate(isPrivate: boolean): void {
    this.form.update((form) => ({ ...form, locator: { ...form.locator, isPrivate } }));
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

  /** Takes the row out of the list; a stored copy's images stay on the citation when it is saved. */
  protected removeRepository(row: RepositoryRow): void {
    this.form.update((form) => ({ ...form, locator: { ...form.locator, repositories: form.locator.repositories.filter((r) => r.key !== row.key) } }));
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
      // A problem in something folded away would go unseen, so it opens.
      if (found.some(isDetailsProblem)) {
        this.detailsOpen.set(true);
      }
      if (found.includes('repositories')) {
        this.repositoriesOpen.set(true);
      }
      this.blockedSaves.update((n) => n + 1);
      if (found.some(isTextProblem)) {
        this.imageHidden.set(false);
      }
      scrollToDrawn(this.host, this.injector, 'hlm-field-error:not([hidden])');
      return;
    }
    const id = this.citationId();
    const pending = id === null ? [...this.pendingImages()] : [];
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
          this.saveNew(ready, pending, startNext);
        }
      },
      error: (error: unknown) => {
        this.saving.set(false);
        this.message.set(writeMessage(error));
      },
    });
  }

  private saveNew(form: CitationForm, pending: PendingImage[], startNext: boolean): void {
    this.imageNotSaved.set(null);
    this.saving.set(true);
    this.edits
      .saveNewCitation(toSaveRequest(form))
      .pipe(
        switchMap(({ citationId, sourceId }) =>
          pending.length > 0
            ? from(pending).pipe(
                concatMap((item) =>
                  this.edits.uploadMedia(citationId, item.file, { name: item.name }).pipe(
                    map(() => true),
                    catchError(() => of(false)),
                  ),
                ),
                toArray(),
                map((results) => ({ citationId, sourceId, imageFailed: results.some((ok) => !ok) })),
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
          this.savesDone++;
          this.reading = true;
          this.again.next();
        },
        error: (error: unknown) => {
          this.saving.set(false);
          this.message.set(writeMessage(error));
        },
      });
  }

  private clearPendingImages(): void {
    for (const item of this.pendingImages()) {
      URL.revokeObjectURL(item.url);
    }
    this.pendingImages.set([]);
  }

  /** Replaces the form with the one for the next citation in the same register, and goes back to its top. */
  private startNext(saved: CitationForm, sourceId: string, citationId: string, imageFailed: boolean): void {
    // The save may have given the people it named new facts and relationships.
    this.persons.forget();
    this.clearPendingImages();
    this.imageHidden.set(false);
    this.uploadMessage.set(null);
    this.attempted.set(false);
    this.nextRound();
    const next = nextCitationForm(saved, sourceId);
    this.form.set(next);
    // The prefilled form is where the next citation starts, so it alone is not a change.
    this.loaded.set(next);
    if (holdsRepositoriesOrNotes(next)) {
      this.repositoriesOpen.set(true);
    }
    this.imageNotSaved.set(imageFailed ? { citationId, locator: saved.locator.locator.trim() } : null);
    // Below the wide layout the page scrolls; from it the form scrolls in its own panel.
    window.scrollTo(0, 0);
    const panel = this.formPanel()?.nativeElement;
    if (panel) {
      panel.scrollTop = 0;
    }
  }
}
