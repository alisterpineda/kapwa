import { HttpEvent, HttpEventType } from '@angular/common/http';
import { Component, DestroyRef, computed, effect, inject, input, output, signal, untracked, viewChild } from '@angular/core';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideRotateCw, lucideUpload, lucideX } from '@ng-icons/lucide';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmDialogService } from '@spartan-ng/helm/dialog';
import { HlmDropdownMenuImports } from '@spartan-ng/helm/dropdown-menu';
import { HlmNativeSelectImports } from '@spartan-ng/helm/native-select';
import { Subscription } from 'rxjs';
import { mediaUrl, thumbnailUrl } from '../core/api.service';
import { EditService, writeMessage } from '../core/edit.service';
import { fileIconName, fileIcons, fileTypeLabel, formatBytes, imageTypes, shownFileName } from '../core/files';
import { HoldingView, MediaView } from '../core/models';
import { SessionService } from '../core/session.service';
import { confirmRemoveFile } from '../files/remove-file';
import { RowMenu } from '../edit/row-menu';
import { FileSheet } from '../files/file-sheet';

/** A file chosen, dropped or pasted onto the section, from when it is taken until it is saved or set aside. */
interface Upload {
  key: number;
  file: File;
  /** Waiting for the uploads before it, being sent, refused by the server, or found already saved on the source. */
  state: 'waiting' | 'sending' | 'failed' | 'duplicate';
  /** How much of it has been sent, while that is known. */
  percent: number | null;
  /** The holding of the source it is said to come from, as chosen when it was taken, or none. */
  holdingId: string | null;
  /** Why it failed, or which file already holds its bytes. */
  message: string | null;
}

/**
 * The files of a source, each tagged with the holdings it came from. Files are added with the Add files button, by
 * dropping them on the section or by pasting them while it has focus, several at a time; a From choice names the
 * holding the whole batch came from. They are sent one after another, each with its own progress, and one can be
 * cancelled. A file opens in the file sheet, which shows it, edits its name, its notes and the holdings it came from,
 * and downloads or removes it.
 */
@Component({
  selector: 'app-source-files',
  imports: [HlmButton, HlmDropdownMenuImports, HlmNativeSelectImports, NgIcon, RowMenu, FileSheet],
  providers: [
    provideIcons({
      ...fileIcons,
      lucideRotateCw,
      lucideUpload,
      lucideX,
    }),
  ],
  host: {
    class: 'block space-y-3 rounded-lg outline-none transition-colors',
    tabindex: '-1',
    '[class.border]': 'dragging()',
    '[class.border-dashed]': 'dragging()',
    '[class.border-ring]': 'dragging()',
    '[class.bg-muted/40]': 'dragging()',
    '[class.p-3]': 'dragging()',
    '[class.-mx-3]': 'dragging()',
    '(dragenter)': 'onDragEnter($event)',
    '(dragover)': 'onDragOver($event)',
    '(dragleave)': 'onDragLeave()',
    '(drop)': 'onDrop($event)',
    '(paste)': 'onPaste($event)',
  },
  template: `
    <header class="flex flex-wrap items-center justify-between gap-2">
      <div class="flex items-baseline gap-2">
        <h2 class="text-sm font-semibold">Files</h2>
        @if (files().length > 0) {
          <span class="text-xs tabular-nums text-muted-foreground">{{ files().length }}</span>
        }
      </div>
      @if (session.canEdit()) {
        <div class="flex flex-wrap items-center gap-2">
          @if (holdings().length > 0) {
            <label class="flex items-center gap-1.5 text-xs text-muted-foreground">
              <span>From</span>
              <hlm-native-select size="sm" selectClass="from" [value]="fromId() ?? ''" (valueChange)="from.set($event ?? '')">
                <option hlmNativeSelectOption value="" [selected]="fromId() === null">Not said</option>
                @for (holding of holdings(); track holding.id) {
                  <option hlmNativeSelectOption [value]="holding.id" [selected]="holding.id === fromId()">{{ holding.untrusted.repositoryName }}</option>
                }
              </hlm-native-select>
            </label>
          }
          <button hlmBtn type="button" variant="outline" size="sm" class="add-files gap-1.5" (click)="picker.click()">
            <ng-icon name="lucideUpload" class="text-xs" aria-hidden="true" />
            <span>Add files</span>
          </button>
          <input #picker type="file" multiple class="hidden" aria-label="Files for this source" (change)="chosen(picker)" />
        </div>
      }
    </header>
    @if (files().length > 0 || uploads().length > 0) {
      <ul class="divide-y divide-border/70 border-t border-border/70">
        @for (file of files(); track file.mediaId) {
          <li class="file flex items-center gap-3 py-2.5">
            <button type="button" class="open-file group flex min-w-0 flex-1 items-center gap-3 rounded-md text-left outline-none focus-visible:ring-3 focus-visible:ring-ring/50" (click)="open(file)">
              @if (isImage(file) && !failedThumbnails().includes(file.mediaId)) {
                <img class="size-9 shrink-0 rounded-md border border-border bg-muted object-cover" loading="lazy" alt="" [src]="thumbnail(file)" (error)="thumbnailFailed(file)" />
              } @else {
                <span class="flex size-9 shrink-0 items-center justify-center rounded-md bg-muted text-muted-foreground">
                  <ng-icon [name]="iconName(file)" size="16" />
                </span>
              }
              <span class="min-w-0 flex-1 space-y-0.5">
                <span class="file-title block break-words text-sm font-medium leading-snug group-hover:underline">{{ titleOf(file) }}</span>
                <span class="flex flex-wrap items-center gap-x-1.5 text-xs text-muted-foreground">
                  <span class="file-meta">{{ typeLabel(file.contentType) }}, {{ formatBytes(file.byteSize) }}</span>
                  @if (fromOf(file); as from) {
                    <span aria-hidden="true">·</span>
                    <span class="file-from break-words">{{ from }}</span>
                  }
                </span>
              </span>
            </button>
            @if (session.canEdit()) {
              <app-row-menu [label]="'Actions for ' + titleOf(file)" [menu]="fileMenu" [data]="{ $implicit: file }" />
            }
          </li>
        }
        @for (upload of uploads(); track upload.key) {
          <li class="upload flex items-center gap-3 py-2.5" [attr.data-state]="upload.state">
            <span class="flex size-9 shrink-0 items-center justify-center rounded-md bg-muted text-muted-foreground">
              <ng-icon [name]="upload.state === 'failed' ? 'lucideX' : 'lucideUpload'" size="16" />
            </span>
            <div class="min-w-0 flex-1">
              <div class="flex items-baseline justify-between gap-3">
                <span class="upload-name min-w-0 break-all text-sm font-medium">{{ upload.file.name || 'Unnamed file' }}</span>
                @if (upload.state === 'sending' || upload.state === 'waiting') {
                  <span class="upload-status shrink-0 text-xs text-muted-foreground tabular-nums" role="status">{{ statusOf(upload) }}</span>
                }
              </div>
              @if (upload.state === 'sending') {
                <div class="mt-1.5 h-1 overflow-hidden rounded-full bg-muted" aria-hidden="true">
                  <div class="h-full bg-primary transition-[width]" [style.width.%]="upload.percent ?? 0"></div>
                </div>
              } @else if (upload.message; as text) {
                <div class="upload-message text-xs" [class.text-destructive]="upload.state === 'failed'" [class.text-muted-foreground]="upload.state === 'duplicate'" [attr.role]="upload.state === 'failed' ? 'alert' : null">{{ text }}</div>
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
    } @else if (session.canEdit()) {
      <p class="drop-hint rounded-lg border border-dashed border-border px-4 py-5 text-center text-xs text-muted-foreground">No files yet. Drop files here to save them on this source.</p>
    } @else {
      <p class="border-t border-border/70 pt-3 text-sm text-muted-foreground">No files yet.</p>
    }
    @if (message(); as text) {
      <p class="text-destructive text-sm" role="alert">{{ text }}</p>
    }

    <ng-template #fileMenu let-file>
      <hlm-dropdown-menu class="min-w-44">
        <button hlmDropdownMenuItem type="button" (triggered)="open(file)">Open</button>
        <button hlmDropdownMenuItem type="button" (triggered)="download(file)">Download</button>
        <button hlmDropdownMenuItem type="button" (triggered)="open(file, true)">Rename</button>
        <div hlmDropdownMenuSeparator></div>
        <button hlmDropdownMenuItem type="button" variant="destructive" (triggered)="remove(file)">Remove</button>
      </hlm-dropdown-menu>
    </ng-template>

    <app-file-sheet
      [file]="shown()"
      [holdings]="holdings()"
      (closed)="sheetClosed()"
      (changed)="changed.emit()"
      (failed)="message.set($event)"
    />
  `,
})
export class SourceFiles {
  protected readonly session = inject(SessionService);
  private readonly edits = inject(EditService);
  private readonly dialogs = inject(HlmDialogService);

  readonly sourceId = input.required<string>();
  readonly files = input.required<MediaView[]>();
  /** The holdings of the source, in the order the page shows them. */
  readonly holdings = input.required<HoldingView[]>();
  /** Fires when a file has been added, removed or changed, so the page can load again. */
  readonly changed = output<void>();

  protected readonly formatBytes = formatBytes;
  protected readonly typeLabel = fileTypeLabel;
  protected readonly message = signal<string | null>(null);
  protected readonly uploads = signal<Upload[]>([]);
  protected readonly dragging = signal(false);
  /** The files whose thumbnail did not load, shown by their type icon instead. */
  protected readonly failedThumbnails = signal<string[]>([]);
  private dragDepth = 0;
  private nextKey = 0;
  private sending: Subscription | null = null;

  /** The holding chosen in From, which goes with every file taken while it is chosen. */
  protected readonly from = signal('');
  protected readonly fromId = computed(() => (this.holdings().some((holding) => holding.id === this.from()) ? this.from() : null));

  private readonly sheet = viewChild.required(FileSheet);
  /** The file the sheet shows, while it is open. */
  protected readonly shownId = signal<string | null>(null);
  protected readonly shown = computed(() => this.files().find((file) => file.mediaId === this.shownId()) ?? null);

  constructor() {
    inject(DestroyRef).onDestroy(() => this.sending?.unsubscribe());
    // A file removed while the sheet shows it, here or elsewhere, closes the sheet once the page has loaded again.
    effect(() => {
      if (this.shownId() !== null && this.shown() === null) {
        untracked(() => this.sheet().close());
      }
    });
  }

  protected url(file: MediaView): string {
    return mediaUrl(file.mediaId);
  }

  protected thumbnail(file: MediaView): string {
    return thumbnailUrl(file.mediaId);
  }

  protected thumbnailFailed(file: MediaView): void {
    this.failedThumbnails.update((ids) => [...ids, file.mediaId]);
  }

  protected isImage(file: MediaView): boolean {
    return imageTypes.includes(file.contentType);
  }

  protected iconName(file: MediaView): string {
    return fileIconName(file.contentType);
  }

  /** What a file is called in its row: its name, or "Unnamed file" when it has none. */
  protected titleOf(file: MediaView): string {
    return shownFileName(file.untrusted.name);
  }

  /** The line under a file's title naming the repositories of the holdings it came from, in the source's order, or nothing. */
  protected fromOf(file: MediaView): string {
    const names = this.holdings()
      .filter((holding) => file.holdingIds.includes(holding.id))
      .map((holding) => holding.untrusted.repositoryName);
    return names.length === 0 ? '' : `From ${names.join(', ')}`;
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
    if (this.session.canEdit() && carriesFiles(event)) {
      event.preventDefault();
      this.dragDepth++;
      this.dragging.set(true);
    }
  }

  protected onDragOver(event: DragEvent): void {
    if (this.session.canEdit() && carriesFiles(event)) {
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
    if (files.length === 0 || !this.session.canEdit()) {
      return;
    }
    this.message.set(null);
    const holdingId = this.fromId();
    this.uploads.update((list) => [...list, ...files.map((file): Upload => ({ key: this.nextKey++, file, state: 'waiting', percent: null, holdingId, message: null }))]);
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
    this.sending = this.edits.uploadSourceFile(this.sourceId(), upload.file, upload.holdingId).subscribe({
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
        const existing = this.files().find((file) => file.mediaId === body.id);
        const fromHolding = this.uploads().find((item) => item.key === key)?.holdingId ?? null;
        this.patch(key, {
          state: 'duplicate',
          message: existing ? `Already saved on this source as ${this.titleOf(existing)}.` : 'Already saved on this source.',
        });
        // Bytes already saved that arrive from a holding add that holding to the file's list, so the page loads again to show it.
        if (fromHolding !== null) {
          this.changed.emit();
        }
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

  /** Opens the sheet on a file, with the name box focused when `toName` asks for it. */
  protected open(file: MediaView, toName = false): void {
    this.message.set(null);
    this.shownId.set(file.mediaId);
    this.sheet().open(toName);
  }

  protected sheetClosed(): void {
    this.shownId.set(null);
  }

  // Other actions

  protected download(file: MediaView): void {
    const link = document.createElement('a');
    link.href = this.url(file);
    link.download = file.untrusted.name ?? '';
    link.click();
  }

  protected remove(file: MediaView): void {
    this.message.set(null);
    confirmRemoveFile(
      this.dialogs,
      this.edits,
      file,
      'this source',
      () => this.changed.emit(),
      (text) => this.message.set(text),
    );
  }
}

/** Whether a drag holds files, rather than text or a link dragged from the page. */
function carriesFiles(event: DragEvent): boolean {
  return Array.from(event.dataTransfer?.types ?? []).includes('Files');
}

