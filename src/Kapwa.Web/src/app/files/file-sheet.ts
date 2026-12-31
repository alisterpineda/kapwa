import { Component, DestroyRef, Injector, afterNextRender, computed, effect, inject, input, linkedSignal, output, signal, untracked, viewChild } from '@angular/core';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideDownload, lucideTrash } from '@ng-icons/lucide';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmCheckboxImports } from '@spartan-ng/helm/checkbox';
import { HlmFieldImports } from '@spartan-ng/helm/field';
import { HlmInput } from '@spartan-ng/helm/input';
import { HlmSheet, HlmSheetImports } from '@spartan-ng/helm/sheet';
import { HlmSpinner } from '@spartan-ng/helm/spinner';
import { HlmTextarea } from '@spartan-ng/helm/textarea';
import { Subscription } from 'rxjs';
import { mediaUrl } from '../core/api.service';
import { EditService, writeMessage } from '../core/edit.service';
import { fileTypeLabel, formatBytes, sameIds, shownFileName } from '../core/files';
import { HoldingView, MediaView } from '../core/models';
import { SessionService } from '../core/session.service';
import { FilePreview } from './file-preview';
import { confirmRemoveFile } from './remove-file';
import { Confirmations } from '../edit/confirm-dialog';
import { HlmAlertImports } from '@spartan-ng/helm/alert';

/** What the server holds for a source file that the sheet changes: its name, its notes and the holdings it came from. */
interface FileState {
  name: string;
  notes: string;
  holdingIds: string[];
}

/**
 * A source file in a sheet at the side of the page: it shows the file, edits its name, its notes and the holdings of
 * its source it came from, and downloads or removes it. The page says which file is shown; the sheet tells it when the
 * file was changed or removed so it can load again.
 */
@Component({
  selector: 'app-file-sheet',
  imports: [HlmAlertImports, HlmButton, HlmCheckboxImports, HlmFieldImports, HlmInput, HlmSheetImports, HlmSpinner, HlmTextarea, NgIcon, FilePreview],
  providers: [provideIcons({ lucideDownload, lucideTrash })],
  template: `
    <hlm-sheet side="right" (closed)="closedSheet()">
      <hlm-sheet-content *hlmSheetPortal="let ctx" class="file-sheet gap-0 overflow-hidden">
        @if (file(); as file) {
          <div hlmSheetHeader class="shrink-0 pr-12">
            <h2 hlmSheetTitle class="break-words">{{ titleOf(file) }}</h2>
            <div class="flex items-baseline justify-between gap-3">
              <p hlmSheetDescription class="details">
                {{ typeLabel(file.contentType) }} · {{ formatBytes(file.byteSize) }}@if (preview.size(); as size) {<span> · {{ size.width }} × {{ size.height }}</span>}
              </p>
              <p class="save-state shrink-0 text-xs text-muted-foreground" role="status">{{ stateText(file) }}</p>
            </div>
            @if (uploadedAs(file); as original) {
              <p class="uploaded-as text-muted-foreground break-all text-xs">Uploaded as {{ original }}</p>
            }
          </div>
          <div hlmFieldGroup class="min-h-0 flex-1 overflow-y-auto px-4 pb-4">
            <app-file-preview #preview [file]="file" />
            <hlm-field>
              <label hlmFieldLabel [for]="nameId">Name</label>
              <input
                hlmInput
                class="name-box"
                maxlength="512"
                [id]="nameId"
                [value]="nameDraft()"
                [readOnly]="!session.canEdit()"
                (input)="typedName($any($event.target).value)"
                (blur)="saveName()"
                (keydown.enter)="$event.preventDefault(); saveName()"
                (keydown.escape)="saveName()"
              />
            </hlm-field>
            <hlm-field>
              <label hlmFieldLabel [for]="notesId">Notes</label>
              <textarea
                hlmTextarea
                class="notes-box w-full"
                rows="3"
                maxlength="65536"
                [id]="notesId"
                [value]="notesDraft()"
                [readOnly]="!session.canEdit()"
                (input)="typedNotes($any($event.target).value)"
                (blur)="saveNotes()"
                (keydown.escape)="saveNotes()"
              ></textarea>
            </hlm-field>
            @if (holdings().length > 0) {
              <fieldset hlmFieldSet class="file-holdings">
                <legend hlmFieldLegend variant="label">Came from</legend>
                <div class="flex flex-wrap gap-x-4 gap-y-2">
                  @for (holding of holdings(); track holding.id) {
                    <hlm-field orientation="horizontal" class="w-auto">
                      <hlm-checkbox
                        [inputId]="holdingCheckboxId(holding.id)"
                        [disabled]="!session.canEdit()"
                        [checked]="intendedState(file).holdingIds.includes(holding.id)"
                        (checkedChange)="toggleHolding(file, holding.id)"
                      />
                      <label hlmFieldLabel class="cursor-pointer font-normal" [for]="holdingCheckboxId(holding.id)">{{ holding.untrusted.repositoryName }}</label>
                    </hlm-field>
                  }
                </div>
              </fieldset>
            }
            @if (message(); as text) {
              <div hlmAlert variant="destructive"><p hlmAlertDescription>{{ text }}</p></div>
            }
          </div>
          <hlm-sheet-footer class="bg-muted/30 shrink-0 flex-row items-center justify-between border-t py-3">
            @if (session.canEdit()) {
              <button hlmBtn type="button" variant="ghost" size="sm" class="sheet-remove text-destructive hover:text-destructive" (click)="remove(file)">
                <ng-icon name="lucideTrash" data-icon="inline-start" aria-hidden="true" />
                <span>Remove</span>
              </button>
            }
            <a hlmBtn size="sm" class="sheet-download ml-auto" [href]="url(file)" [attr.download]="file.untrusted.name ?? ''">
              <ng-icon name="lucideDownload" data-icon="inline-start" aria-hidden="true" />
              <span>Download</span>
            </a>
          </hlm-sheet-footer>
        } @else if (loading()) {
          <p class="sheet-loading flex items-center gap-2 p-4 text-sm text-muted-foreground" role="status">
            <hlm-spinner aria-hidden="true" />
            <span>Loading…</span>
          </p>
        }
      </hlm-sheet-content>
    </hlm-sheet>
  `,
})
export class FileSheet {
  protected readonly session = inject(SessionService);
  private readonly edits = inject(EditService);
  private readonly confirmations = inject(Confirmations);
  private readonly injector = inject(Injector);

  /** The file shown, or null while the page is still loading it. */
  readonly file = input.required<MediaView | null>();
  /** The holdings of the file's source, in the order the source page shows them. */
  readonly holdings = input.required<HoldingView[]>();
  /** The title of the file's source, which Remove names; null on the source's own page, where it says "this source". */
  readonly sourceTitle = input<string | null>(null);
  /** Whether the page is still loading the file it asked the sheet to show. */
  readonly loading = input(false);
  readonly closed = output<void>();
  /** Fires when a file has been changed or removed, so the page can load again. */
  readonly changed = output<void>();
  /** Says that a file no longer shown could not be saved, and why, for the page to show in a toast. */
  readonly failed = output<{ title: string; description: string }>();

  protected readonly formatBytes = formatBytes;
  protected readonly typeLabel = fileTypeLabel;
  private readonly sheet = viewChild.required(HlmSheet);
  private readonly shownId = computed(() => this.file()?.mediaId ?? null);
  protected readonly nameId = `file-name-${Math.random().toString(36).slice(2)}`;
  protected readonly notesId = `file-notes-${Math.random().toString(36).slice(2)}`;
  private readonly holdingIdPrefix = `file-holding-${Math.random().toString(36).slice(2)}`;

  protected holdingCheckboxId(holdingId: string): string {
    return `${this.holdingIdPrefix}-${holdingId}`;
  }
  /**
   * The name and notes being typed for the shown file. Whenever another file is shown they start from the newest the
   * file has or is about to have: one waiting or being sent, else one saved before the page has loaded again.
   */
  protected readonly nameDraft = linkedSignal({
    source: this.shownId,
    computation: () => untracked(() => {
      const file = this.file();
      return file ? this.intendedState(file).name : '';
    }),
  });
  protected readonly notesDraft = linkedSignal({
    source: this.shownId,
    computation: () => untracked(() => {
      const file = this.file();
      return file ? this.intendedState(file).notes : '';
    }),
  });
  /** The change being sent: one at a time, so the server keeps them in the order they were made. */
  private readonly sendingState = signal<{ mediaId: string; state: FileState } | null>(null);
  private sending: Subscription | null = null;
  /** The newest change of each file asked to be saved while another was being sent, sent one after another. */
  private readonly waitingStates = signal<ReadonlyMap<string, { file: MediaView; state: FileState }>>(new Map());
  /**
   * The changes saved here that the page may not have loaded again yet, so a file shown meanwhile does not offer its old
   * state: each with the states the page could still be showing from before it. A file loaded in any other state has
   * been loaded again since, whether or not the sheet was open then.
   */
  private readonly sentStates = new Map<string, { state: FileState; olderStates: FileState[] }>();
  /** The file saved last, until something in it is changed again. */
  private readonly savedId = signal<string | null>(null);
  protected readonly message = signal<string | null>(null);

  constructor() {
    inject(DestroyRef).onDestroy(() => this.sending?.unsubscribe());
    // Once the page has loaded a saved change again, the file itself says it.
    effect(() => {
      const file = this.file();
      if (file && this.sentStates.has(file.mediaId) && this.sentState(file) === null) {
        this.sentStates.delete(file.mediaId);
      }
    });
    effect(() => {
      this.shownId();
      untracked(() => this.message.set(null));
    });
  }

  /** Opens the sheet, with the name box focused when `toName` asks for it. */
  open(toName = false): void {
    this.sheet().open();
    if (toName) {
      afterNextRender(() => setTimeout(() => document.getElementById(this.nameId)?.focus()), { injector: this.injector });
    }
  }

  close(): void {
    this.sheet().close();
  }

  protected closedSheet(): void {
    this.closed.emit();
  }

  protected url(file: MediaView): string {
    return mediaUrl(file.mediaId);
  }

  protected titleOf(file: MediaView): string {
    return shownFileName(file.untrusted.name);
  }

  /** The name the file was uploaded under, when its name is now another. */
  protected uploadedAs(file: MediaView): string | null {
    const original = file.untrusted.originalFileName;
    return original && original !== file.untrusted.name ? original : null;
  }

  protected typedName(text: string): void {
    this.nameDraft.set(text);
    this.unmarkSaved();
  }

  protected typedNotes(text: string): void {
    this.notesDraft.set(text);
    this.unmarkSaved();
  }

  private unmarkSaved(): void {
    if (this.savedId() === this.shownId()) {
      this.savedId.set(null);
    }
  }

  /** "Saving…" while a change to the file is on its way, "Saved" once the last one is kept and nothing has been typed since, or nothing. */
  protected stateText(file: MediaView): string {
    if (this.pendingStates(file).length > 0) {
      return 'Saving…';
    }
    return this.savedId() === file.mediaId ? 'Saved' : '';
  }

  /** Saves the shown file's name when it differs from the stored one; a blank name takes back the name it was uploaded under. */
  protected saveName(): void {
    const file = this.file();
    if (file) {
      const name = this.nameDraft().trim() || (file.untrusted.originalFileName ?? '');
      this.nameDraft.set(name);
      this.sendChange(file, { name });
    }
  }

  /** Saves the shown file's notes when they differ from the stored ones; blank notes clear them. */
  protected saveNotes(): void {
    const file = this.file();
    if (file) {
      this.sendChange(file, { notes: this.notesDraft().trim() });
    }
  }

  /** Adds the holding to the shown file's holdings, or takes it off, and saves them at once. */
  protected toggleHolding(file: MediaView, holdingId: string): void {
    const held = new Set(this.intendedState(file).holdingIds);
    if (!held.delete(holdingId)) {
      held.add(holdingId);
    }
    this.unmarkSaved();
    this.sendChange(file, { holdingIds: this.holdings().filter((holding) => held.has(holding.id)).map((holding) => holding.id) });
  }

  /** What the server holds for a file, as far as the sheet knows: a change saved here, else what was loaded. */
  private savedState(file: MediaView): FileState {
    return this.sentState(file) ?? stateOf(file);
  }

  /** A change saved here that the page has not loaded again yet, or null once the file as loaded holds it or something newer. */
  private sentState(file: MediaView): FileState | null {
    const sent = this.sentStates.get(file.mediaId);
    const loaded = stateOf(file);
    return sent && !sameState(sent.state, loaded) && sent.olderStates.some((older) => sameState(older, loaded)) ? sent.state : null;
  }

  /** What the server is being sent or is to be sent for a file, which the file will hold once every save asked for is done. */
  private pendingStates(file: MediaView): FileState[] {
    const sending = this.sendingState();
    const waiting = this.waitingStates().get(file.mediaId);
    return [...(sending?.mediaId === file.mediaId ? [sending.state] : []), ...(waiting ? [waiting.state] : [])];
  }

  /** The name, notes and holdings a file is to have once every save asked for is done. */
  protected intendedState(file: MediaView): FileState {
    return this.pendingStates(file).at(-1) ?? this.savedState(file);
  }

  /**
   * Saves a change to a file unless it leaves what the file is to have already. Changes are sent one at a time: one
   * asked for while another is being sent waits, the newest for each file, so nothing typed is lost when the sheet
   * closes or opens another file during a save.
   */
  private sendChange(file: MediaView, change: Partial<FileState>): void {
    const current = this.intendedState(file);
    const state = { ...current, ...change };
    if (sameState(state, current)) {
      return;
    }
    if (this.sendingState() !== null) {
      this.waitingStates.update((waiting) => new Map(waiting).set(file.mediaId, { file, state }));
      return;
    }
    this.put(file, state);
  }

  private put(file: MediaView, state: FileState): void {
    this.message.set(null);
    this.sendingState.set({ mediaId: file.mediaId, state });
    this.sending = this.edits.updateFile(file.mediaId, state.name, state.notes, state.holdingIds).subscribe({
      next: () => {
        this.sending = null;
        const shown = this.file();
        const loaded = shown?.mediaId === file.mediaId ? shown : file;
        const prior = this.sentStates.get(file.mediaId);
        const olderStates = [...(prior && this.sentState(loaded) !== null ? [...prior.olderStates, prior.state] : []), stateOf(loaded)];
        this.sentStates.set(file.mediaId, { state, olderStates });
        this.sendingState.set(null);
        this.savedId.set(file.mediaId);
        this.changed.emit();
        this.sendWaiting();
      },
      error: (error: unknown) => {
        this.sending = null;
        this.sendingState.set(null);
        const title = `Could not save ${this.titleOf(file)}`;
        if (this.shownId() === file.mediaId) {
          this.message.set(`${title}. ${writeMessage(error)}`);
        } else {
          this.failed.emit({ title, description: writeMessage(error) });
        }
        this.sendWaiting();
      },
    });
  }

  /** Sends the first change waiting, skipping any that the server already holds. */
  private sendWaiting(): void {
    for (const [mediaId, next] of this.waitingStates()) {
      this.waitingStates.update((waiting) => {
        const rest = new Map(waiting);
        rest.delete(mediaId);
        return rest;
      });
      if (!sameState(next.state, this.savedState(next.file))) {
        this.put(next.file, next.state);
        return;
      }
    }
  }

  protected remove(file: MediaView): void {
    this.message.set(null);
    confirmRemoveFile(
      this.confirmations,
      this.edits,
      file,
      this.sourceTitle() ?? 'this source',
      () => this.changed.emit(),
      (text) => this.message.set(text),
    );
  }
}

/** A file's name, notes and holdings as loaded. */
function stateOf(file: MediaView): FileState {
  return { name: file.untrusted.name ?? '', notes: file.untrusted.notes ?? '', holdingIds: file.holdingIds };
}

function sameState(a: FileState, b: FileState): boolean {
  return a.name === b.name && a.notes === b.notes && sameIds(a.holdingIds, b.holdingIds);
}
