import { HttpEvent, HttpEventType } from '@angular/common/http';
import { Component, DestroyRef, Injector, afterNextRender, computed, effect, inject, input, linkedSignal, output, signal, untracked, viewChild } from '@angular/core';
import { NgIcon, provideIcons } from '@ng-icons/core';
import {
  lucideChevronLeft,
  lucideChevronRight,
  lucideDownload,
  lucideRotateCw,
  lucideTrash,
  lucideUpload,
  lucideX,
} from '@ng-icons/lucide';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmDialogService } from '@spartan-ng/helm/dialog';
import { HlmDropdownMenuImports } from '@spartan-ng/helm/dropdown-menu';
import { HlmLabel } from '@spartan-ng/helm/label';
import { HlmSheet, HlmSheetImports } from '@spartan-ng/helm/sheet';
import { HlmTextarea } from '@spartan-ng/helm/textarea';
import { Subscription } from 'rxjs';
import { mediaUrl } from '../core/api.service';
import { EditService, writeMessage } from '../core/edit.service';
import { fileIconName, fileIcons, fileTypeLabel, formatBytes, imageTypes, shownFileName } from '../core/files';
import { HoldingView, MediaView } from '../core/models';
import { askToConfirm } from '../edit/open-dialog';
import { countText } from '../places/place-lines';
import { RowMenu } from '../edit/row-menu';
import { FilePreview } from './file-preview';

/** A file chosen, dropped or pasted onto the card, from when it is taken until it is saved or set aside. */
interface Upload {
  key: number;
  file: File;
  /** Waiting for the uploads before it, being sent, refused by the server, or found already saved from this copy. */
  state: 'waiting' | 'sending' | 'failed' | 'duplicate';
  /** How much of it has been sent, while that is known. */
  percent: number | null;
  /** Why it failed, or which file already holds its bytes. */
  message: string | null;
}

/**
 * One holding of a source, that is, one repository's copy of it, as a card on the source page: what the page puts
 * inside it heads the card, and under that are the files saved from the copy and kept in Kapwa. Files are added with
 * the Add files button, by dropping them on the card or by pasting them while the card has focus, several at a time;
 * they are sent one after another, each with its own progress, and one can be cancelled. A file opens in a sheet at the
 * side of the page, which shows it, edits its caption and steps through the copy's other files.
 */
@Component({
  selector: 'app-holding-card',
  imports: [HlmButton, HlmDropdownMenuImports, HlmLabel, HlmSheetImports, HlmTextarea, NgIcon, RowMenu, FilePreview],
  providers: [
    provideIcons({
      lucideChevronLeft,
      lucideChevronRight,
      lucideDownload,
      ...fileIcons,
      lucideRotateCw,
      lucideTrash,
      lucideUpload,
      lucideX,
    }),
  ],
  host: {
    class: 'block rounded-lg border p-4 outline-none transition-colors',
    tabindex: '-1',
    '[class.border-dashed]': 'dragging()',
    '[class.border-ring]': 'dragging()',
    '[class.bg-muted]': 'dragging()',
    '(dragenter)': 'onDragEnter($event)',
    '(dragover)': 'onDragOver($event)',
    '(dragleave)': 'onDragLeave()',
    '(drop)': 'onDrop($event)',
    '(paste)': 'onPaste($event)',
  },
  template: `
    <div class="flex items-start gap-3">
      <div class="min-w-0 flex-1"><ng-content /></div>
      <button hlmBtn type="button" variant="outline" size="sm" class="add-files" (click)="picker.click()">
        <ng-icon name="lucideUpload" />
        Add files
      </button>
      <input
        #picker
        type="file"
        multiple
        class="hidden"
        [attr.aria-label]="'Files for ' + holding().untrusted.repositoryName"
        (change)="chosen(picker)"
      />
    </div>
    <p class="saved-from mt-3 text-sm text-muted-foreground">{{ countLabel() }}</p>
    @if (holding().files.length > 0 || uploads().length > 0) {
      <ul class="files mt-1 divide-y divide-border">
        @for (file of holding().files; track file.mediaId) {
          <li class="file flex items-center gap-3 py-2">
            <button type="button" class="open-file flex min-w-0 flex-1 items-center gap-3 rounded-md text-left outline-none focus-visible:ring-3 focus-visible:ring-ring/50" (click)="open(file)">
              @if (isImage(file)) {
                <img class="size-11 shrink-0 rounded-md bg-muted object-cover" loading="lazy" alt="" [src]="url(file)" />
              } @else {
                <span class="flex size-11 shrink-0 items-center justify-center rounded-md bg-muted text-muted-foreground">
                  <ng-icon [name]="iconName(file)" size="20" />
                </span>
              }
              <span class="min-w-0">
                <span class="file-title block break-words font-medium hover:underline">{{ titleOf(file) }}</span>
                <span class="file-meta block break-all text-sm text-muted-foreground">{{ metaOf(file) }}</span>
              </span>
            </button>
            <app-row-menu [label]="'Actions for ' + nameOf(file)" [menu]="fileMenu" [data]="{ $implicit: file }" />
          </li>
        }
        @for (upload of uploads(); track upload.key) {
          <li class="upload flex items-center gap-3 py-2" [attr.data-state]="upload.state">
            <span class="flex size-11 shrink-0 items-center justify-center rounded-md bg-muted text-muted-foreground">
              <ng-icon [name]="upload.state === 'failed' ? 'lucideX' : 'lucideUpload'" size="20" />
            </span>
            <div class="min-w-0 flex-1">
              <div class="flex items-baseline justify-between gap-3">
                <span class="upload-name min-w-0 break-all">{{ upload.file.name || 'Unnamed file' }}</span>
                @if (upload.state === 'sending' || upload.state === 'waiting') {
                  <span class="upload-status shrink-0 text-sm text-muted-foreground tabular-nums" role="status">{{ statusOf(upload) }}</span>
                }
              </div>
              @if (upload.state === 'sending') {
                <div class="mt-1.5 h-1 overflow-hidden rounded-full bg-muted" aria-hidden="true">
                  <div class="h-full bg-primary transition-[width]" [style.width.%]="upload.percent ?? 0"></div>
                </div>
              } @else if (upload.message; as text) {
                <div class="upload-message text-sm" [class.text-destructive]="upload.state === 'failed'" [class.text-muted-foreground]="upload.state === 'duplicate'" [attr.role]="upload.state === 'failed' ? 'alert' : null">{{ text }}</div>
              }
            </div>
            @if (upload.state === 'failed') {
              <button hlmBtn type="button" variant="ghost" size="icon-sm" class="retry" [attr.aria-label]="'Try ' + (upload.file.name || 'the file') + ' again'" (click)="retry(upload)">
                <ng-icon name="lucideRotateCw" />
              </button>
            }
            <button
              hlmBtn
              type="button"
              variant="ghost"
              size="icon-sm"
              class="dismiss"
              [attr.aria-label]="(upload.state === 'sending' || upload.state === 'waiting' ? 'Cancel ' : 'Dismiss ') + (upload.file.name || 'the file')"
              (click)="dismiss(upload)"
            >
              <ng-icon name="lucideX" />
            </button>
          </li>
        }
      </ul>
    } @else {
      <p class="drop-hint mt-1 rounded-md border border-dashed p-3 text-center text-sm text-muted-foreground">Drop files here to save them from this copy.</p>
    }
    @if (message(); as text) {
      <p class="text-destructive mt-2 text-sm" role="alert">{{ text }}</p>
    }

    <ng-template #fileMenu let-file>
      <hlm-dropdown-menu class="min-w-44">
        <button hlmDropdownMenuItem type="button" (triggered)="open(file)">Open</button>
        <button hlmDropdownMenuItem type="button" (triggered)="download(file)">Download</button>
        <button hlmDropdownMenuItem type="button" (triggered)="open(file, true)">{{ file.untrusted.caption ? 'Edit caption' : 'Add caption' }}</button>
        <div hlmDropdownMenuSeparator></div>
        <button hlmDropdownMenuItem type="button" variant="destructive" (triggered)="remove(file)">Remove</button>
      </hlm-dropdown-menu>
    </ng-template>

    <hlm-sheet side="right" (closed)="sheetClosed()">
      <hlm-sheet-content *hlmSheetPortal="let ctx" class="file-sheet w-full gap-0 overflow-y-auto sm:max-w-md">
        @if (shown(); as file) {
          <div hlmSheetHeader class="pr-12">
            <h2 hlmSheetTitle class="break-words">{{ titleOf(file) }}</h2>
            <div class="flex items-center gap-1">
              <p hlmSheetDescription class="sheet-position flex-1">{{ shownIndex() + 1 }} of {{ holding().files.length }}, saved from {{ holding().untrusted.repositoryName }}</p>
              @if (holding().files.length > 1) {
                <button hlmBtn type="button" variant="ghost" size="icon-sm" aria-label="Previous file" [disabled]="shownIndex() === 0" (click)="step(-1)">
                  <ng-icon name="lucideChevronLeft" />
                </button>
                <button hlmBtn type="button" variant="ghost" size="icon-sm" aria-label="Next file" [disabled]="shownIndex() === holding().files.length - 1" (click)="step(1)">
                  <ng-icon name="lucideChevronRight" />
                </button>
              }
            </div>
          </div>
          <div class="flex flex-col gap-5 px-4 pb-4">
            <app-file-preview #preview [file]="file" />
            <div class="space-y-1.5">
              <label hlmLabel [for]="captionId">Caption</label>
              <textarea
                hlmTextarea
                class="caption-box w-full"
                rows="2"
                maxlength="4000"
                [id]="captionId"
                [value]="draft()"
                (input)="typed($any($event.target).value)"
                (blur)="saveCaption()"
                (keydown.enter)="$event.preventDefault(); saveCaption()"
                (keydown.escape)="saveCaption()"
              ></textarea>
              <p class="caption-state min-h-5 text-sm text-muted-foreground" role="status">{{ captionStateText() }}</p>
              @if (sheetMessage(); as text) {
                <p class="text-destructive text-sm" role="alert">{{ text }}</p>
              }
            </div>
            <dl class="details grid grid-cols-[6rem_1fr] gap-x-3 gap-y-1 border-t pt-4 text-sm">
              <dt class="text-muted-foreground">File name</dt>
              <dd class="break-all">{{ nameOf(file) }}</dd>
              <dt class="text-muted-foreground">Type</dt>
              <dd>{{ typeLabel(file.contentType) }}@if (preview.size(); as size) {<span>, {{ size.width }} × {{ size.height }} pixels</span>}</dd>
              <dt class="text-muted-foreground">Size</dt>
              <dd>{{ formatBytes(file.byteSize) }}</dd>
            </dl>
            <div class="flex flex-wrap gap-2 border-t pt-4">
              <a hlmBtn variant="outline" size="sm" class="sheet-download" [href]="url(file)" [attr.download]="file.untrusted.fileName ?? ''">
                <ng-icon name="lucideDownload" />
                Download
              </a>
              <button hlmBtn type="button" variant="outline" size="sm" class="sheet-remove text-destructive" (click)="remove(file)">
                <ng-icon name="lucideTrash" />
                Remove
              </button>
            </div>
          </div>
        }
      </hlm-sheet-content>
    </hlm-sheet>
  `,
})
export class HoldingCard {
  private readonly edits = inject(EditService);
  private readonly dialogs = inject(HlmDialogService);
  private readonly injector = inject(Injector);

  readonly holding = input.required<HoldingView>();
  /** Fires when a file has been added, removed or captioned, so the page can load again. */
  readonly changed = output<void>();

  protected readonly formatBytes = formatBytes;
  protected readonly typeLabel = fileTypeLabel;
  protected readonly message = signal<string | null>(null);
  protected readonly uploads = signal<Upload[]>([]);
  protected readonly dragging = signal(false);
  private dragDepth = 0;
  private nextKey = 0;
  private sending: Subscription | null = null;

  private readonly sheet = viewChild.required(HlmSheet);
  /** The file the sheet shows, while it is open. */
  protected readonly shownId = signal<string | null>(null);
  protected readonly shown = computed(() => this.holding().files.find((file) => file.mediaId === this.shownId()) ?? null);
  protected readonly shownIndex = computed(() => this.holding().files.findIndex((file) => file.mediaId === this.shownId()));
  protected readonly captionId = `caption-${Math.random().toString(36).slice(2)}`;
  /**
   * The caption being typed for the shown file. Whenever another file is shown it starts from the newest caption that
   * file has or is about to have: one waiting or being sent, else one saved before the page has loaded again.
   */
  protected readonly draft = linkedSignal({
    source: this.shownId,
    computation: () => untracked(() => {
      const file = this.shown();
      return file ? this.intendedCaption(file) : '';
    }),
  });
  /** The caption being sent: one at a time, so the server keeps them in the order they were typed. */
  private readonly sendingCaption = signal<{ mediaId: string; caption: string } | null>(null);
  /** The newest caption of each file asked to be saved while another was being sent, sent one after another. */
  private readonly waitingCaptions = signal<ReadonlyMap<string, { file: MediaView; caption: string }>>(new Map());
  /** The captions saved here that the page has not loaded again yet, so a file shown meanwhile does not offer its old one. */
  private readonly sentCaptions = new Map<string, string>();
  /** The file whose caption was saved last, until something is typed in it again. */
  private readonly captionSavedId = signal<string | null>(null);
  protected readonly sheetMessage = signal<string | null>(null);

  constructor() {
    inject(DestroyRef).onDestroy(() => this.sending?.unsubscribe());
    // Once the page has loaded a saved caption again, the file's own caption says it.
    effect(() => {
      for (const file of this.holding().files) {
        if (this.sentCaptions.get(file.mediaId) === (file.untrusted.caption ?? '')) {
          this.sentCaptions.delete(file.mediaId);
        }
      }
    });
    // A file removed while the sheet shows it, here or elsewhere, closes the sheet once the page has loaded again.
    effect(() => {
      if (this.shownId() !== null && this.shown() === null) {
        untracked(() => this.sheet().close());
      }
    });
  }

  protected countLabel(): string {
    const count = this.holding().files.length;
    return count === 0 ? 'No files saved from this copy' : `${countText(count, 'file')} saved from this copy`;
  }

  protected url(file: MediaView): string {
    return mediaUrl(file.mediaId);
  }

  protected isImage(file: MediaView): boolean {
    return imageTypes.includes(file.contentType);
  }

  protected iconName(file: MediaView): string {
    return fileIconName(file.contentType);
  }

  protected nameOf(file: MediaView): string {
    return shownFileName(file.untrusted.fileName);
  }

  /** What a file is called in its row and in the sheet: its caption when it has one, or else its file name. */
  protected titleOf(file: MediaView): string {
    return file.untrusted.caption || this.nameOf(file);
  }

  /** The line under a file's title: its file name when the caption took the title's place, then its type and size. */
  protected metaOf(file: MediaView): string {
    const kind = `${fileTypeLabel(file.contentType)}, ${formatBytes(file.byteSize)}`;
    return file.untrusted.caption ? `${this.nameOf(file)} · ${kind}` : kind;
  }

  protected statusOf(upload: Upload): string {
    if (upload.state === 'waiting') {
      return 'Waiting';
    }
    return upload.percent === null ? 'Uploading…' : `${upload.percent}%`;
  }

  // Adding files

  protected chosen(picker: HTMLInputElement): void {
    const files = Array.from(picker.files ?? []);
    picker.value = '';
    this.take(files);
  }

  protected onDragEnter(event: DragEvent): void {
    if (carriesFiles(event)) {
      event.preventDefault();
      this.dragDepth++;
      this.dragging.set(true);
    }
  }

  protected onDragOver(event: DragEvent): void {
    if (carriesFiles(event)) {
      event.preventDefault();
    }
  }

  protected onDragLeave(): void {
    this.dragDepth = Math.max(0, this.dragDepth - 1);
    if (this.dragDepth === 0) {
      this.dragging.set(false);
    }
  }

  protected onDrop(event: DragEvent): void {
    this.dragDepth = 0;
    this.dragging.set(false);
    const files = Array.from(event.dataTransfer?.files ?? []);
    if (files.length > 0) {
      event.preventDefault();
      this.take(files);
    }
  }

  protected onPaste(event: ClipboardEvent): void {
    const files = Array.from(event.clipboardData?.files ?? []);
    if (files.length > 0) {
      event.preventDefault();
      this.take(files);
    }
  }

  private take(files: File[]): void {
    if (files.length === 0) {
      return;
    }
    this.message.set(null);
    this.uploads.update((list) => [...list, ...files.map((file): Upload => ({ key: this.nextKey++, file, state: 'waiting', percent: null, message: null }))]);
    this.sendNext();
  }

  /** Starts the first waiting upload, unless one is being sent. */
  private sendNext(): void {
    if (this.sending) {
      return;
    }
    const upload = this.uploads().find((item) => item.state === 'waiting');
    if (!upload) {
      return;
    }
    this.patch(upload.key, { state: 'sending', percent: null, message: null });
    this.sending = this.edits.uploadHoldingFile(this.holding().id, upload.file).subscribe({
      next: (event) => this.sent(upload.key, event),
      error: (error: unknown) => {
        this.sending = null;
        this.patch(upload.key, { state: 'failed', message: writeMessage(error) });
        this.sendNext();
      },
    });
  }

  private sent(key: number, event: HttpEvent<{ id: string; created: boolean }>): void {
    if (event.type === HttpEventType.UploadProgress) {
      this.patch(key, { percent: event.total ? Math.floor((event.loaded / event.total) * 100) : null });
    } else if (event.type === HttpEventType.Response) {
      this.sending = null;
      const body = event.body;
      if (body && !body.created) {
        const existing = this.holding().files.find((file) => file.mediaId === body.id);
        this.patch(key, {
          state: 'duplicate',
          message: existing ? `Already saved from this copy as ${this.titleOf(existing)}.` : 'Already saved from this copy.',
        });
      } else {
        this.uploads.update((list) => list.filter((item) => item.key !== key));
        this.changed.emit();
      }
      this.sendNext();
    }
  }

  protected retry(upload: Upload): void {
    this.patch(upload.key, { state: 'waiting', message: null, percent: null });
    this.sendNext();
  }

  /**
   * Cancels an upload that is waiting or being sent, or sets aside one that has ended. One cancelled while being sent
   * may have reached the server already, so the page loads again to show it if it did.
   */
  protected dismiss(upload: Upload): void {
    const current = this.uploads().find((item) => item.key === upload.key);
    if (current?.state === 'sending') {
      this.sending?.unsubscribe();
      this.sending = null;
      this.changed.emit();
    }
    this.uploads.update((list) => list.filter((item) => item.key !== upload.key));
    this.sendNext();
  }

  private patch(key: number, change: Partial<Upload>): void {
    this.uploads.update((list) => list.map((item) => (item.key === key ? { ...item, ...change } : item)));
  }

  // The sheet

  /** Opens the sheet on a file, with the caption box focused when `toCaption` asks for it. */
  protected open(file: MediaView, toCaption = false): void {
    this.message.set(null);
    this.show(file.mediaId);
    this.sheet().open();
    if (toCaption) {
      afterNextRender(() => setTimeout(() => document.getElementById(this.captionId)?.focus()), { injector: this.injector });
    }
  }

  protected step(by: number): void {
    const next = this.holding().files[this.shownIndex() + by];
    if (next) {
      this.saveCaption();
      this.show(next.mediaId);
    }
  }

  private show(mediaId: string): void {
    this.shownId.set(mediaId);
    this.sheetMessage.set(null);
  }

  protected sheetClosed(): void {
    this.shownId.set(null);
  }

  protected typed(text: string): void {
    this.draft.set(text);
    if (this.captionSavedId() === this.shownId()) {
      this.captionSavedId.set(null);
    }
  }

  protected captionStateText(): string {
    const shown = this.shownId();
    if (shown === null) {
      return '';
    }
    if (this.sendingCaption()?.mediaId === shown || this.waitingCaptions().has(shown)) {
      return 'Saving…';
    }
    return this.captionSavedId() === shown ? 'Saved' : '';
  }

  /** Saves the shown file's caption when it differs from the stored one; a blank caption clears it. */
  protected saveCaption(): void {
    const file = this.shown();
    if (file) {
      this.sendCaption(file, this.draft().trim());
    }
  }

  /** The caption the server holds for a file, as far as this card knows: one saved here, else the one loaded. */
  private savedCaption(file: MediaView): string {
    return this.sentCaptions.get(file.mediaId) ?? file.untrusted.caption ?? '';
  }

  /** The caption a file is to have once every save asked for is done. */
  private intendedCaption(file: MediaView): string {
    const waiting = this.waitingCaptions().get(file.mediaId);
    if (waiting) {
      return waiting.caption;
    }
    const sending = this.sendingCaption();
    return sending?.mediaId === file.mediaId ? sending.caption : this.savedCaption(file);
  }

  /**
   * Saves a file's caption unless it is the one the file is to have already. Captions are sent one at a time: one
   * asked for while another is being sent waits, the newest for each file, so nothing typed is lost when the sheet
   * steps or closes during a save.
   */
  private sendCaption(file: MediaView, caption: string): void {
    if (caption === this.intendedCaption(file)) {
      return;
    }
    if (this.sendingCaption() !== null) {
      this.waitingCaptions.update((waiting) => new Map(waiting).set(file.mediaId, { file, caption }));
      return;
    }
    this.put(file, caption);
  }

  private put(file: MediaView, caption: string): void {
    this.sheetMessage.set(null);
    this.sendingCaption.set({ mediaId: file.mediaId, caption });
    this.edits.updateMediaCaption(file.mediaId, caption).subscribe({
      next: () => {
        this.sentCaptions.set(file.mediaId, caption);
        this.sendingCaption.set(null);
        this.captionSavedId.set(file.mediaId);
        this.changed.emit();
        this.sendWaiting();
      },
      error: (error: unknown) => {
        this.sendingCaption.set(null);
        const text = `Could not save the caption of ${this.nameOf(file)}. ${writeMessage(error)}`;
        (this.shownId() === file.mediaId ? this.sheetMessage : this.message).set(text);
        this.sendWaiting();
      },
    });
  }

  /** Sends the first caption waiting, skipping any that the server already holds. */
  private sendWaiting(): void {
    for (const [mediaId, next] of this.waitingCaptions()) {
      this.waitingCaptions.update((waiting) => {
        const rest = new Map(waiting);
        rest.delete(mediaId);
        return rest;
      });
      if (next.caption !== this.savedCaption(next.file)) {
        this.put(next.file, next.caption);
        return;
      }
    }
  }

  // Other actions

  protected download(file: MediaView): void {
    const link = document.createElement('a');
    link.href = this.url(file);
    link.download = file.untrusted.fileName ?? '';
    link.click();
  }

  protected remove(file: MediaView): void {
    this.message.set(null);
    this.sheetMessage.set(null);
    askToConfirm(
      this.dialogs,
      { title: 'Remove file', text: `Remove ${this.nameOf(file)}, saved from ${this.holding().untrusted.repositoryName}?`, confirmLabel: 'Remove' },
      () =>
        this.edits.deleteMedia(file.mediaId).subscribe({
          next: () => this.changed.emit(),
          error: (error: unknown) => (this.shownId() === file.mediaId ? this.sheetMessage : this.message).set(writeMessage(error)),
        }),
    );
  }
}

/** Whether a drag holds files, rather than text or a link dragged from the page. */
function carriesFiles(event: DragEvent): boolean {
  return Array.from(event.dataTransfer?.types ?? []).includes('Files');
}
