import { HttpEvent, HttpEventType } from '@angular/common/http';
import { Component, ElementRef, Injector, afterNextRender, inject, input, output, signal } from '@angular/core';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmDialogService } from '@spartan-ng/helm/dialog';
import { HlmInput } from '@spartan-ng/helm/input';
import { mediaUrl } from '../core/api.service';
import { EditService, writeMessage } from '../core/edit.service';
import { fileTypeLabel, formatBytes, imageTypes, shownFileName } from '../core/files';
import { HoldingView, MediaView } from '../core/models';
import { askToConfirm } from '../edit/open-dialog';

/** The files saved from one holding, that is, from one repository's copy of the source, kept in Kapwa, in the order the server gives them, with what it takes to add and remove them. */
@Component({
  selector: 'app-holding-files',
  imports: [HlmButton, HlmInput],
  host: { class: 'mt-1 block' },
  template: `
    <p class="saved-from text-sm text-muted-foreground">Files saved from this copy</p>
    @if (holding().files.length > 0) {
      <ul class="files divide-y divide-border">
        @for (file of holding().files; track file.mediaId) {
          <li class="file flex items-center gap-3 py-1.5">
            @if (hasThumbnail(file)) {
              <img class="size-12 shrink-0 rounded object-cover" loading="lazy" alt="" [src]="url(file)" />
            }
            <div class="min-w-0 flex-1">
              <a class="download file-name break-all font-medium no-underline hover:underline" [href]="url(file)" [attr.download]="file.untrusted.fileName ?? ''">{{
                nameOf(file)
              }}</a>
              <div class="text-sm text-muted-foreground">{{ typeLabel(file.contentType) }}, {{ formatBytes(file.byteSize) }}</div>
              @if (editing() === file.mediaId) {
                <div class="caption-edit mt-1 flex flex-wrap items-center gap-2">
                  <input
                    hlmInput
                    type="text"
                    class="max-w-xs"
                    maxlength="4000"
                    [attr.aria-label]="'Caption of ' + nameOf(file)"
                    [value]="draft()"
                    (input)="draft.set($any($event.target).value)"
                    (keydown.enter)="saveCaption(file)"
                    (keydown.escape)="stopEditing()"
                  />
                  <button hlmBtn type="button" size="sm" [disabled]="saving()" (click)="saveCaption(file)">Save</button>
                  <button hlmBtn type="button" variant="ghost" size="sm" [disabled]="saving()" (click)="stopEditing()">Cancel</button>
                </div>
              } @else if (file.untrusted.caption; as caption) {
                <div class="caption text-sm">{{ caption }}</div>
              }
            </div>
            @if (editing() !== file.mediaId) {
              <button hlmBtn type="button" variant="outline" size="sm" (click)="startEditing(file)">
                {{ file.untrusted.caption ? 'Edit caption' : 'Add caption' }}
              </button>
            }
            <button hlmBtn type="button" variant="outline" size="sm" (click)="remove(file)">Remove</button>
          </li>
        }
      </ul>
    }
    <div class="mt-1 flex flex-wrap items-center gap-2">
      <input
        hlmInput
        type="text"
        class="max-w-xs"
        maxlength="4000"
        placeholder="Caption"
        [attr.aria-label]="'Caption for ' + holding().untrusted.repositoryName"
        [value]="caption()"
        (input)="caption.set($any($event.target).value)"
      />
      <button hlmBtn type="button" variant="outline" size="sm" [disabled]="uploading()" (click)="picker.click()">Upload</button>
      <input #picker type="file" class="hidden" [attr.aria-label]="'File for ' + holding().untrusted.repositoryName" (change)="chosen(picker)" />
      @if (progress(); as text) {
        <span class="text-sm text-muted-foreground" role="status">{{ text }}</span>
      }
    </div>
    @if (message(); as text) {
      <p class="text-destructive text-sm" role="alert">{{ text }}</p>
    }
  `,
})
export class HoldingFiles {
  private readonly edits = inject(EditService);
  private readonly dialogs = inject(HlmDialogService);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly injector = inject(Injector);

  readonly holding = input.required<HoldingView>();
  /** Fires when a file has been added or removed, so the page can load again. */
  readonly changed = output<void>();

  protected readonly caption = signal('');
  protected readonly uploading = signal(false);
  protected readonly progress = signal<string | null>(null);
  protected readonly message = signal<string | null>(null);
  /** The file whose caption is open for editing, with the text typed so far. */
  protected readonly editing = signal<string | null>(null);
  protected readonly draft = signal('');
  protected readonly saving = signal(false);
  protected readonly formatBytes = formatBytes;
  protected readonly typeLabel = fileTypeLabel;

  protected url(file: MediaView): string {
    return mediaUrl(file.mediaId);
  }

  protected hasThumbnail(file: MediaView): boolean {
    return imageTypes.includes(file.contentType);
  }

  protected nameOf(file: MediaView): string {
    return shownFileName(file.untrusted.fileName);
  }

  protected chosen(picker: HTMLInputElement): void {
    const file = picker.files?.[0];
    picker.value = '';
    if (!file || this.uploading()) {
      return;
    }
    const caption = this.caption().trim();
    this.caption.set('');
    this.message.set(null);
    this.uploading.set(true);
    this.progress.set('Uploading…');
    this.edits.uploadHoldingFile(this.holding().id, file, caption || undefined).subscribe({
      next: (event) => this.sent(event),
      error: (error: unknown) => {
        this.uploading.set(false);
        this.progress.set(null);
        this.message.set(writeMessage(error));
        // Nothing was saved, so the caption goes back for the retry, unless another was typed meanwhile.
        if (!this.caption()) {
          this.caption.set(caption);
        }
      },
    });
  }

  private sent(event: HttpEvent<unknown>): void {
    if (event.type === HttpEventType.UploadProgress) {
      this.progress.set(event.total ? `Uploading… ${Math.floor((event.loaded / event.total) * 100)}%` : 'Uploading…');
    } else if (event.type === HttpEventType.Response) {
      this.uploading.set(false);
      this.progress.set(null);
      this.changed.emit();
    }
  }

  protected startEditing(file: MediaView): void {
    this.message.set(null);
    this.draft.set(file.untrusted.caption ?? '');
    this.editing.set(file.mediaId);
    afterNextRender(() => this.host.nativeElement.querySelector<HTMLInputElement>('.caption-edit input')?.focus(), { injector: this.injector });
  }

  protected stopEditing(): void {
    if (!this.saving()) {
      this.editing.set(null);
    }
  }

  protected saveCaption(file: MediaView): void {
    if (this.saving()) {
      return;
    }
    const caption = this.draft().trim();
    if (caption === (file.untrusted.caption ?? '')) {
      this.editing.set(null);
      return;
    }
    this.message.set(null);
    this.saving.set(true);
    this.edits.updateMediaCaption(file.mediaId, caption).subscribe({
      next: () => {
        this.saving.set(false);
        this.editing.set(null);
        this.changed.emit();
      },
      error: (error: unknown) => {
        this.saving.set(false);
        this.message.set(writeMessage(error));
      },
    });
  }

  protected remove(file: MediaView): void {
    this.message.set(null);
    askToConfirm(
      this.dialogs,
      { title: 'Remove file', text: `Remove ${this.nameOf(file)}, saved from ${this.holding().untrusted.repositoryName}?`, confirmLabel: 'Remove' },
      () =>
        this.edits.deleteMedia(file.mediaId).subscribe({
          next: () => this.changed.emit(),
          error: (error: unknown) => this.message.set(writeMessage(error)),
        }),
    );
  }
}
