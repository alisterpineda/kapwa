import { HttpErrorResponse, HttpEvent, HttpEventType } from '@angular/common/http';
import { Component, DestroyRef, computed, effect, inject, input, output, signal, untracked, viewChild } from '@angular/core';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideRotateCw, lucideUpload, lucideX } from '@ng-icons/lucide';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmDropdownMenuImports } from '@spartan-ng/helm/dropdown-menu';
import { HlmLabel } from '@spartan-ng/helm/label';
import { HlmNativeSelectImports } from '@spartan-ng/helm/native-select';
import { Subscription } from 'rxjs';
import { mediaUrl, thumbnailUrl } from '../core/api.service';
import { countText } from '../core/counts';
import { EditService, writeMessage } from '../core/edit.service';
import { chosenFiles, downloadFile, droppedFiles, fileIconName, fileIcons, fileTypeLabel, formatBytes, imageTypes, pastedFiles, sameIds, shownFileName } from '../core/files';
import { HoldingView, MediaView } from '../core/models';
import { SessionService } from '../core/session.service';
import { Toasts } from '../core/toasts';
import { confirmRemoveFile } from '../files/remove-file';
import { RowMenu } from '../edit/row-menu';
import { FileSheet } from '../files/file-sheet';
import { Confirmations } from '../edit/confirm-dialog';
import { HlmProgressImports } from '@spartan-ng/helm/progress';
import { HlmEmptyImports } from '@spartan-ng/helm/empty';
import { HlmItemImports } from '@spartan-ng/helm/item';

/** A file chosen, dropped or pasted onto the section, from when it is taken until it is saved or set aside. */
interface Upload {
  key: number;
  /** The upload batch this file belongs to. */
  batchId: number;
  file: File;
  /** Waiting for the uploads before it, being sent, refused by the server, or found already saved on the source. */
  state: 'waiting' | 'sending' | 'failed' | 'duplicate';
  /** How much of it has been sent, while that is known. */
  percent: number | null;
  /** The holding sent (or to be sent) with the upload POST, or none. */
  holdingId: string | null;
  /** The holding chosen for this upload's batch, updated even while the POST is in flight. */
  targetHoldingId: string | null;
  /** Why it failed, or which file already holds its bytes. */
  message: string | null;
}

/** A file from the current batch that finished uploading and can be tagged from the batch bar. */
interface BatchFile {
  mediaId: string;
  /** The file's original name, used if the page has not reloaded the file yet. */
  fallbackName: string;
  /** Holdings the file has outside what this batch added (empty for a new file, existing holdings for a duplicate or FileSheet edits). */
  baseHoldingIds: string[];
  /** The holdings last known on the server for this file. */
  appliedHoldingIds: string[];
  /** The holding added by this batch on top of `baseHoldingIds`, or null when none was added by this batch. */
  batchAppliedHoldingId: string | null;
  /** Whether the file was newly created by this batch. */
  created: boolean;
  /** Whether this file has appeared in `files()` since being added, so later disappearance means it was removed. */
  seenInFiles: boolean;
}

/** A queued holding update for a saved file, independent of whether a newer upload batch has started. */
interface TagJob {
  batchId: number;
  mediaId: string;
  fallbackName: string;
  target: string[];
  requestedHoldingId: string | null;
}

/** The active batch of files being added or just added, shown in the contextual Came from bar when the source has holdings. */
interface UploadBatch {
  id: number;
  holdingId: string | null;
  /** The last holding confirmed on the server for this batch, used to roll back failed saves. */
  confirmedHoldingId: string | null;
  saved: BatchFile[];
  dismissed: boolean;
}

/**
 * The files of a source, each tagged with the holdings it came from. Files are added with the Add files button, by
 * dropping them on the section or by pasting them while it has focus, several at a time; when the source has holdings,
 * an inline bar appears during and after the upload to say which holding the batch came from. They are sent one after
 * another, each with its own progress, and one can be cancelled. A file opens in the file sheet, which shows it, edits
 * its name, its notes and the holdings it came from, and downloads or removes it.
 */
@Component({
  selector: 'app-source-files',
  imports: [HlmItemImports, HlmEmptyImports, HlmProgressImports, HlmButton, HlmDropdownMenuImports, HlmLabel, HlmNativeSelectImports, NgIcon, RowMenu, FileSheet],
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
          <button hlmBtn type="button" variant="outline" size="sm" class="add-files" (click)="picker.click()">
            <ng-icon name="lucideUpload" data-icon="inline-start" aria-hidden="true" />
            <span>Add files</span>
          </button>
          <input #picker type="file" multiple class="hidden" aria-label="Files for this source" (change)="chosen($event)" />
        </div>
      }
    </header>
    @if (showBatchBar()) {
      <div hlmItem variant="muted" size="xs" class="upload-batch">
        <div hlmItemContent>
          <div class="flex flex-wrap items-center gap-x-2 gap-y-1.5">
            <span hlmItemTitle class="batch-summary">{{ batchSummary() }}</span>
            <span class="text-muted-foreground" aria-hidden="true">·</span>
            <label hlmLabel class="font-normal text-muted-foreground">
              <span>Came from</span>
              <hlm-native-select size="sm" selectClass="from" [value]="batchHoldingId() ?? ''" (valueChange)="chooseBatchHolding($event ?? '')">
                <option hlmNativeSelectOption value="" [selected]="batchHoldingId() === null">Unspecified</option>
                @for (holding of holdings(); track holding.id) {
                  <option hlmNativeSelectOption [value]="holding.id" [selected]="holding.id === batchHoldingId()">{{ holding.untrusted.repositoryName }}</option>
                }
              </hlm-native-select>
            </label>
            @if (batchSaveState(); as state) {
              <span class="batch-save-state text-muted-foreground" role="status">{{ state }}</span>
            }
          </div>
        </div>
        <div hlmItemActions>
          <button hlmBtn type="button" variant="ghost" size="sm" class="batch-done" (click)="dismissBatch()">Done</button>
        </div>
      </div>
    }
    @if (files().length > 0 || uploads().length > 0) {
      <ul hlmItemGroup class="divide-y divide-border/70 border-t border-border/70">
        @for (file of files(); track file.mediaId) {
          <li hlmItem size="sm" class="file gap-3 rounded-none px-0 py-2.5">
            <button type="button" class="open-file group flex min-w-0 flex-1 items-center gap-3 rounded-md text-left outline-none focus-visible:ring-3 focus-visible:ring-ring/50" (click)="open(file)">
              @if (isImage(file) && !failedThumbnails().includes(file.mediaId)) {
                <span hlmItemMedia variant="image" class="border border-border bg-muted">
                  <img loading="lazy" alt="" [src]="thumbnail(file)" (error)="thumbnailFailed(file)" />
                </span>
              } @else {
                <span hlmItemMedia variant="icon" class="size-8 rounded-md border-0 bg-muted text-muted-foreground">
                  <ng-icon [name]="iconName(file)" />
                </span>
              }
              <span hlmItemContent class="gap-0.5">
                <span hlmItemTitle class="file-title block break-words leading-snug group-hover:underline">{{ titleOf(file) }}</span>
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
              <div hlmItemActions>
                <app-row-menu [label]="'Actions for ' + titleOf(file)" [menu]="fileMenu" [data]="{ $implicit: file }" />
              </div>
            }
          </li>
        }
        @for (upload of uploads(); track upload.key) {
          <li hlmItem size="sm" class="upload gap-3 rounded-none px-0 py-2.5" [attr.data-state]="upload.state">
            <span hlmItemMedia variant="icon" class="size-8 rounded-md border-0 bg-muted text-muted-foreground">
              <ng-icon [name]="upload.state === 'failed' ? 'lucideX' : 'lucideUpload'" />
            </span>
            <div hlmItemContent>
              <div class="flex items-baseline justify-between gap-3">
                <span hlmItemTitle class="upload-name min-w-0 break-all">{{ upload.file.name || 'Unnamed file' }}</span>
                @if (upload.state === 'sending' || upload.state === 'waiting') {
                  <span class="upload-status shrink-0 text-xs text-muted-foreground tabular-nums" role="status">{{ statusOf(upload) }}</span>
                }
              </div>
              @if (upload.state === 'sending') {
                <hlm-progress class="mt-1.5" aria-hidden="true" [value]="upload.percent ?? 0">
                  <hlm-progress-indicator />
                </hlm-progress>
              } @else if (upload.message; as text) {
                <div class="upload-message text-xs" [class.text-destructive]="upload.state === 'failed'" [class.text-muted-foreground]="upload.state === 'duplicate'" [attr.role]="upload.state === 'failed' ? 'alert' : null">{{ text }}</div>
              }
            </div>
            <div hlmItemActions class="gap-1">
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
            </div>
          </li>
        }
      </ul>
    } @else if (session.canEdit()) {
      <hlm-empty class="drop-hint border p-4">
        <p hlmEmptyDescription>No files yet. Drop files here to save them on this source.</p>
      </hlm-empty>
    } @else {
      <p class="border-t border-border/70 pt-3 text-sm text-muted-foreground">No files yet.</p>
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
      (failed)="toasts.error($event.title, $event.description)"
    />
  `,
})
export class SourceFiles {
  protected readonly session = inject(SessionService);
  private readonly edits = inject(EditService);
  private readonly confirmations = inject(Confirmations);
  protected readonly toasts = inject(Toasts);

  readonly sourceId = input.required<string>();
  readonly files = input.required<MediaView[]>();
  /** The holdings of the source, in the order the page shows them. */
  readonly holdings = input.required<HoldingView[]>();
  /** Fires when a file has been added, removed or changed, so the page can load again. */
  readonly changed = output<void>();

  protected readonly formatBytes = formatBytes;
  protected readonly typeLabel = fileTypeLabel;
  protected readonly uploads = signal<Upload[]>([]);
  protected readonly dragging = signal(false);
  /** The files whose thumbnail did not load, shown by their type icon instead. */
  protected readonly failedThumbnails = signal<string[]>([]);
  private dragDepth = 0;
  private nextKey = 0;
  private nextBatchId = 0;
  private sending: Subscription | null = null;
  private taggingSub: Subscription | null = null;
  private activeTagJob: TagJob | null = null;
  private readonly tagQueue = new Map<string, TagJob>();
  private readonly activeTagBatchId = signal<number | null>(null);

  /** The active upload batch shown in the contextual Came from bar. */
  protected readonly batch = signal<UploadBatch | null>(null);
  private readonly batchSaved = signal(false);

  protected readonly batchHoldingId = computed(() => {
    const id = this.batch()?.holdingId ?? null;
    return id && this.holdings().some((holding) => holding.id === id) ? id : null;
  });

  private readonly batchPendingCount = computed(() => {
    const current = this.batch();
    if (!current) {
      return 0;
    }
    return this.uploads().filter((item) => item.batchId === current.id && (item.state === 'waiting' || item.state === 'sending')).length;
  });

  protected readonly showBatchBar = computed(() => {
    const current = this.batch();
    return this.session.canEdit() && this.holdings().length > 0 && current !== null && !current.dismissed && (this.batchPendingCount() > 0 || current.saved.length > 0);
  });

  protected readonly batchSummary = computed(() => {
    const current = this.batch();
    if (!current) {
      return '';
    }
    const pending = this.batchPendingCount();
    const total = pending + current.saved.length;
    if (pending > 0) {
      return `Uploading ${countText(total, 'file')}`;
    }
    const created = current.saved.filter((item) => item.created).length;
    if (created > 0) {
      return `Added ${countText(created, 'file')}`;
    }
    return countText(current.saved.length, 'existing file');
  });

  protected readonly batchSaveState = computed(() => {
    const current = this.batch();
    if (current && this.activeTagBatchId() === current.id) {
      return 'Saving…';
    }
    return this.batchSaved() ? 'Saved' : null;
  });

  private readonly sheet = viewChild.required(FileSheet);
  /** The file the sheet shows, while it is open. */
  protected readonly shownId = signal<string | null>(null);
  protected readonly shown = computed(() => this.files().find((file) => file.mediaId === this.shownId()) ?? null);

  constructor() {
    inject(DestroyRef).onDestroy(() => {
      this.sending?.unsubscribe();
      this.taggingSub?.unsubscribe();
    });
    // A file removed while the sheet shows it, here or elsewhere, closes the sheet once the page has loaded again.
    effect(() => {
      if (this.shownId() !== null && this.shown() === null) {
        untracked(() => this.sheet().close());
      }
    });
    // Track when batch files appear in `files()`, prune removed ones, and reconcile holdings edited in FileSheet.
    effect(() => {
      const byId = new Map(this.files().map((file) => [file.mediaId, file]));
      untracked(() => {
        const current = this.batch();
        if (!current || current.saved.length === 0) {
          return;
        }
        let changed = false;
        const nextSaved: BatchFile[] = [];
        for (const item of current.saved) {
          const loaded = byId.get(item.mediaId);
          if (loaded) {
            const busy = this.activeTagJob?.mediaId === item.mediaId || this.tagQueue.has(item.mediaId);
            if (!busy && !sameIds(loaded.holdingIds, item.appliedHoldingIds)) {
              changed = true;
              const keepsBatchHolding = item.batchAppliedHoldingId !== null && loaded.holdingIds.includes(item.batchAppliedHoldingId);
              nextSaved.push({
                ...item,
                seenInFiles: true,
                appliedHoldingIds: loaded.holdingIds,
                batchAppliedHoldingId: keepsBatchHolding ? item.batchAppliedHoldingId : null,
                baseHoldingIds: keepsBatchHolding
                  ? loaded.holdingIds.filter((id) => id !== item.batchAppliedHoldingId)
                  : loaded.holdingIds,
              });
            } else if (!item.seenInFiles) {
              changed = true;
              nextSaved.push({ ...item, seenInFiles: true });
            } else {
              nextSaved.push(item);
            }
          } else if (item.seenInFiles) {
            changed = true;
            this.tagQueue.delete(item.mediaId);
          } else {
            nextSaved.push(item);
          }
        }
        if (changed) {
          this.batch.set({ ...current, saved: nextSaved });
        }
      });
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

  protected chosen(event: Event): void {
    this.take(chosenFiles(event));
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
    const files = droppedFiles(event);
    if (files.length > 0) {
      this.take(files);
    }
  }

  protected onPaste(event: ClipboardEvent): void {
    const files = pastedFiles(event);
    if (files.length > 0) {
      this.take(files);
    }
  }

  private take(files: File[]): void {
    if (files.length === 0 || !this.session.canEdit()) {
      return;
    }
    const current = this.batch();
    const keepCurrent = current !== null && !current.dismissed && this.batchPendingCount() > 0;
    const activeBatch: UploadBatch = keepCurrent
      ? current
      : { id: ++this.nextBatchId, holdingId: null, confirmedHoldingId: null, saved: [], dismissed: false };
    if (!keepCurrent) {
      this.batchSaved.set(false);
      this.batch.set(activeBatch);
    }
    const holdingId = keepCurrent ? this.batchHoldingId() : null;
    this.uploads.update((list) => [
      ...list,
      ...files.map((file): Upload => ({ key: this.nextKey++, batchId: activeBatch.id, file, state: 'waiting', percent: null, holdingId, targetHoldingId: holdingId, message: null })),
    ]);
    this.sendNext();
  }

  protected chooseBatchHolding(raw: string): void {
    const current = this.batch();
    if (!current) {
      return;
    }
    const previousHoldingId = this.batchHoldingId();
    const nextId = raw && this.holdings().some((holding) => holding.id === raw) ? raw : null;
    if (previousHoldingId === nextId) {
      return;
    }
    this.batchSaved.set(false);
    this.batch.set({ ...current, holdingId: nextId });
    this.uploads.update((list) =>
      list.map((item) => {
        if (item.batchId !== current.id) {
          return item;
        }
        if (item.state === 'waiting' || item.state === 'failed') {
          return { ...item, holdingId: nextId, targetHoldingId: nextId };
        }
        if (item.state === 'sending') {
          return { ...item, targetHoldingId: nextId };
        }
        return item;
      }),
    );
    for (const saved of current.saved) {
      this.enqueueBatchTag(current.id, saved, nextId);
    }
    this.flushBatchTags();
    this.syncConfirmedHolding();
  }

  private syncConfirmedHolding(): void {
    const current = this.batch();
    if (!current) {
      return;
    }
    const desired = this.batchHoldingId();
    const hasActiveTags = this.activeTagJob?.batchId === current.id || Array.from(this.tagQueue.values()).some((job) => job.batchId === current.id);
    const hasMismatchedSending = this.uploads().some((item) => item.batchId === current.id && item.state === 'sending' && item.holdingId !== desired);
    if (!hasActiveTags && !hasMismatchedSending && current.confirmedHoldingId !== desired) {
      this.batch.set({ ...current, confirmedHoldingId: desired });
    }
  }

  protected dismissBatch(): void {
    const current = this.batch();
    if (!current) {
      return;
    }
    this.batch.set({ ...current, dismissed: true });
    this.batchSaved.set(false);
  }

  private enqueueBatchTag(batchId: number, saved: BatchFile, holdingId: string | null): void {
    const target = this.targetHoldingIds(saved.baseHoldingIds, holdingId);
    const effectiveApplied = this.activeTagJob?.mediaId === saved.mediaId ? this.activeTagJob.target : saved.appliedHoldingIds;
    if (sameIds(effectiveApplied, target)) {
      const queued = this.tagQueue.get(saved.mediaId);
      if (queued && queued.batchId === batchId) {
        this.tagQueue.delete(saved.mediaId);
      }
      return;
    }
    this.tagQueue.set(saved.mediaId, {
      batchId,
      mediaId: saved.mediaId,
      fallbackName: saved.fallbackName,
      target,
      requestedHoldingId: holdingId,
    });
  }

  private flushBatchTags(): void {
    if (this.taggingSub !== null) {
      return;
    }
    while (this.tagQueue.size > 0) {
      const next = this.tagQueue.values().next().value!;
      this.tagQueue.delete(next.mediaId);
      const current = this.batch();
      if (current && current.id === next.batchId) {
        const saved = current.saved.find((item) => item.mediaId === next.mediaId);
        if (!saved || sameIds(saved.appliedHoldingIds, next.target)) {
          continue;
        }
      }
      const existing = this.files().find((file) => file.mediaId === next.mediaId);
      const name = existing ? (existing.untrusted.name ?? '') : next.fallbackName;
      const notes = existing?.untrusted.notes ?? '';
      this.activeTagJob = next;
      this.activeTagBatchId.set(next.batchId);
      if (current?.id === next.batchId) {
        this.batchSaved.set(false);
      }
      this.taggingSub = this.edits.updateFile(next.mediaId, name, notes, next.target).subscribe({
        next: () => {
          this.taggingSub = null;
          this.activeTagJob = null;
          const hasMoreForBatch = Array.from(this.tagQueue.values()).some((job) => job.batchId === next.batchId);
          const hasMismatchedSending = this.uploads().some(
            (item) => item.batchId === next.batchId && item.state === 'sending' && item.holdingId !== next.requestedHoldingId,
          );
          const batchSynced = !hasMoreForBatch && !hasMismatchedSending;
          this.batch.update((latest) =>
            latest && latest.id === next.batchId
              ? {
                  ...latest,
                  confirmedHoldingId: batchSynced && latest.holdingId === next.requestedHoldingId ? next.requestedHoldingId : latest.confirmedHoldingId,
                  saved: latest.saved.map((item) =>
                    item.mediaId === next.mediaId
                      ? {
                          ...item,
                          appliedHoldingIds: next.target,
                          batchAppliedHoldingId: next.requestedHoldingId && !item.baseHoldingIds.includes(next.requestedHoldingId) ? next.requestedHoldingId : null,
                        }
                      : item,
                  ),
                }
              : latest,
          );
          this.changed.emit();
          if (batchSynced && this.batch()?.id === next.batchId) {
            this.batchSaved.set(true);
          }
          if (this.tagQueue.size > 0) {
            this.flushBatchTags();
          } else {
            this.activeTagBatchId.set(null);
          }
        },
        error: (error: unknown) => {
          this.taggingSub = null;
          this.activeTagJob = null;
          if (error instanceof HttpErrorResponse && error.status === 404) {
            this.pruneBatchFile(next.mediaId);
          } else {
            for (const [mediaId, job] of this.tagQueue) {
              if (job.batchId === next.batchId && job.requestedHoldingId === next.requestedHoldingId) {
                this.tagQueue.delete(mediaId);
              }
            }
            const latestBatch = this.batch();
            const rollbackId =
              latestBatch && latestBatch.id === next.batchId && latestBatch.confirmedHoldingId && this.holdings().some((h) => h.id === latestBatch.confirmedHoldingId)
                ? latestBatch.confirmedHoldingId
                : null;
            this.uploads.update((list) =>
              list.map((item) => {
                if (item.batchId !== next.batchId) {
                  return item;
                }
                if ((item.state === 'waiting' || item.state === 'failed') && item.holdingId === next.requestedHoldingId) {
                  return { ...item, holdingId: rollbackId, targetHoldingId: rollbackId };
                }
                if (item.state === 'sending' && item.targetHoldingId === next.requestedHoldingId) {
                  return { ...item, targetHoldingId: rollbackId };
                }
                return item;
              }),
            );
            this.batch.update((latest) =>
              latest && latest.id === next.batchId && latest.holdingId === next.requestedHoldingId
                ? { ...latest, holdingId: rollbackId }
                : latest,
            );
          }
          this.toasts.error('Could not set where these files came from', writeMessage(error));
          if (this.tagQueue.size > 0) {
            this.flushBatchTags();
          } else {
            this.activeTagBatchId.set(null);
          }
        },
      });
      return;
    }
    this.activeTagBatchId.set(null);
  }

  private pruneBatchFile(mediaId: string): void {
    this.tagQueue.delete(mediaId);
    this.batch.update((latest) =>
      latest && latest.saved.some((item) => item.mediaId === mediaId)
        ? { ...latest, saved: latest.saved.filter((item) => item.mediaId !== mediaId) }
        : latest,
    );
  }

  private targetHoldingIds(baseHoldingIds: string[], holdingId: string | null): string[] {
    const ids = new Set(baseHoldingIds);
    if (holdingId) {
      ids.add(holdingId);
    }
    return this.holdings()
      .filter((holding) => ids.has(holding.id))
      .map((holding) => holding.id);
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
    const holdingId = upload.holdingId && this.holdings().some((holding) => holding.id === upload.holdingId) ? upload.holdingId : null;
    this.patch(upload.key, { state: 'sending', percent: null, holdingId, message: null });
    this.sending = this.edits.uploadSourceFile(this.sourceId(), upload.file, holdingId).subscribe({
      next: (event) => this.sent(upload.key, event),
      error: (error: unknown) => {
        this.sending = null;
        this.patch(upload.key, { state: 'failed', message: writeMessage(error) });
        this.syncConfirmedHolding();
        this.sendNext();
      },
    });
  }

  private sent(key: number, event: HttpEvent<{ id: string; created: boolean }>): void {
    if (event.type === HttpEventType.UploadProgress) {
      this.patch(key, { percent: event.total ? Math.floor((event.loaded / event.total) * 100) : null });
    } else if (event.type === HttpEventType.Response) {
      this.sending = null;
      const upload = this.uploads().find((item) => item.key === key);
      const body = event.body;
      const existing = body ? this.files().find((file) => file.mediaId === body.id) : undefined;
      const sentHolding = upload?.holdingId ?? null;
      if (body && upload) {
        const currentBatch = this.batch();
        if (currentBatch && currentBatch.id === upload.batchId) {
          const alreadyInBatch = currentBatch.saved.find((item) => item.mediaId === body.id);
          if (alreadyInBatch) {
            const updatedItem = sentHolding
              ? {
                  ...alreadyInBatch,
                  appliedHoldingIds: this.targetHoldingIds(alreadyInBatch.appliedHoldingIds, sentHolding),
                  batchAppliedHoldingId: alreadyInBatch.baseHoldingIds.includes(sentHolding) ? alreadyInBatch.batchAppliedHoldingId : sentHolding,
                }
              : alreadyInBatch;
            if (updatedItem !== alreadyInBatch) {
              this.batch.set({
                ...currentBatch,
                saved: currentBatch.saved.map((item) => (item.mediaId === body.id ? updatedItem : item)),
              });
            }
            if (this.batchHoldingId() !== sentHolding) {
              this.enqueueBatchTag(currentBatch.id, updatedItem, this.batchHoldingId());
              this.flushBatchTags();
            }
          } else if (body.created || existing) {
            const baseHoldingIds = body.created ? [] : existing!.holdingIds;
            const newItem: BatchFile = {
              mediaId: body.id,
              fallbackName: upload.file.name,
              baseHoldingIds,
              appliedHoldingIds: this.targetHoldingIds(baseHoldingIds, sentHolding),
              batchAppliedHoldingId: sentHolding && !baseHoldingIds.includes(sentHolding) ? sentHolding : null,
              created: body.created,
              seenInFiles: existing !== undefined,
            };
            this.batch.set({
              ...currentBatch,
              saved: [...currentBatch.saved, newItem],
            });
            if (this.batchHoldingId() !== sentHolding) {
              this.enqueueBatchTag(currentBatch.id, newItem, this.batchHoldingId());
              this.flushBatchTags();
            }
          }
        } else if (body.created || existing) {
          const desired = upload.targetHoldingId && this.holdings().some((holding) => holding.id === upload.targetHoldingId) ? upload.targetHoldingId : null;
          if (desired !== sentHolding) {
            const baseHoldingIds = body.created ? [] : existing!.holdingIds;
            const snapshot: BatchFile = {
              mediaId: body.id,
              fallbackName: upload.file.name,
              baseHoldingIds,
              appliedHoldingIds: this.targetHoldingIds(baseHoldingIds, sentHolding),
              batchAppliedHoldingId: sentHolding && !baseHoldingIds.includes(sentHolding) ? sentHolding : null,
              created: body.created,
              seenInFiles: existing !== undefined,
            };
            this.enqueueBatchTag(upload.batchId, snapshot, desired);
            this.flushBatchTags();
          }
        }
      }
      if (body && !body.created) {
        this.patch(key, {
          state: 'duplicate',
          message: existing ? `Already saved on this source as ${this.titleOf(existing)}.` : 'Already saved on this source.',
        });
        // Reload when the duplicate received a new holding or was absent from the currently loaded file list.
        if (sentHolding !== null || !existing) {
          this.changed.emit();
        }
      } else {
        this.uploads.update((list) => list.filter((item) => item.key !== key));
        this.changed.emit();
      }
      this.syncConfirmedHolding();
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
    this.syncConfirmedHolding();
    this.sendNext();
  }

  private patch(key: number, change: Partial<Upload>): void {
    this.uploads.update((list) => list.map((item) => (item.key === key ? { ...item, ...change } : item)));
  }

  // The sheet

  /** Opens the sheet on a file, with the name box focused when `toName` asks for it. */
  protected open(file: MediaView, toName = false): void {
    this.shownId.set(file.mediaId);
    this.sheet().open(toName);
  }

  protected sheetClosed(): void {
    this.shownId.set(null);
  }

  // Other actions

  protected download(file: MediaView): void {
    downloadFile(this.url(file), file.untrusted.name ?? '');
  }

  protected remove(file: MediaView): void {
    confirmRemoveFile(
      this.confirmations,
      this.edits,
      file,
      'this source',
      () => {
        this.pruneBatchFile(file.mediaId);
        this.changed.emit();
      },
      (text) => this.toasts.error(`Could not remove ${shownFileName(file.untrusted.name)}`, text),
    );
  }
}

/** Whether a drag holds files, rather than text or a link dragged from the page. */
function carriesFiles(event: DragEvent): boolean {
  return Array.from(event.dataTransfer?.types ?? []).includes('Files');
}

