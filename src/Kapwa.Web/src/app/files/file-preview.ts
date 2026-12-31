import { Component, computed, effect, inject, input, signal, untracked } from '@angular/core';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { HlmEmptyImports } from '@spartan-ng/helm/empty';
import { HlmSkeletonImports } from '@spartan-ng/helm/skeleton';
import { Subscription } from 'rxjs';
import { ApiService, mediaUrl } from '../core/api.service';
import { asText, fileIconName, fileIcons, fileTypeLabel, imageTypes, textPreviewBytes } from '../core/files';
import { MediaView } from '../core/models';

/** What the preview shows of a file. */
type Shown = { kind: 'image' } | { kind: 'loading' } | { kind: 'text'; text: string } | { kind: 'none' };

/**
 * A look at one holding file inside the page: an image as itself, a small file of no known type as text when its bytes
 * read as UTF-8, and anything else as its icon with a word on why there is no preview. Text is shown as text, never as
 * markup, and an image opens full size in a new tab, which the server allows only for the image types it shows inline.
 */
@Component({
  selector: 'app-file-preview',
  imports: [HlmEmptyImports, HlmSkeletonImports, NgIcon],
  providers: [provideIcons(fileIcons)],
  host: { class: 'block' },
  template: `
    @switch (shown().kind) {
      @case ('image') {
        <a class="block" [href]="url()" target="_blank" rel="noopener" title="Open full size in a new tab">
          <img
            class="preview-image max-h-72 w-full rounded-md border border-border bg-muted object-contain"
            alt=""
            [src]="url()"
            (load)="measured($event)"
          />
        </a>
      }
      @case ('text') {
        <pre class="preview-text max-h-72 overflow-auto whitespace-pre-wrap break-words rounded-md border border-border bg-muted p-3 font-mono text-xs">{{ text() }}</pre>
      }
      @case ('loading') {
        <div role="status" aria-label="Loading the preview">
          <hlm-skeleton class="h-32 w-full rounded-md" />
          <span class="sr-only">Loading the preview…</span>
        </div>
      }
      @default {
        <hlm-empty class="no-preview min-h-32 border bg-muted p-4">
          <hlm-empty-header>
            <hlm-empty-media variant="icon">
              <ng-icon [name]="iconName()" />
            </hlm-empty-media>
            <p hlmEmptyDescription>{{ noPreview() }} Download it to open it.</p>
          </hlm-empty-header>
        </hlm-empty>
      }
    }
  `,
})
export class FilePreview {
  private readonly api = inject(ApiService);

  readonly file = input.required<MediaView>();
  /** The pixel size of a shown image, once it has loaded, for the details beside it. */
  readonly size = signal<{ width: number; height: number } | null>(null);

  protected readonly shown = signal<Shown>({ kind: 'none' });
  private loading: Subscription | null = null;
  /** The shown file's ID: the page loads its files again after each change, and the same file is not previewed again. */
  private readonly mediaId = computed(() => this.file().mediaId);

  constructor() {
    effect((onCleanup) => {
      this.mediaId();
      const file = untracked(this.file);
      this.size.set(null);
      if (imageTypes.includes(file.contentType)) {
        this.shown.set({ kind: 'image' });
        return;
      }
      // A type the server names is one it found in the bytes, and none of those is text.
      if (file.contentType !== 'application/octet-stream' || file.byteSize > textPreviewBytes) {
        this.shown.set({ kind: 'none' });
        return;
      }
      this.shown.set({ kind: 'loading' });
      this.loading = this.api.mediaBytes(file.mediaId).subscribe({
        next: (bytes) => {
          const text = asText(bytes);
          this.shown.set(text === null ? { kind: 'none' } : { kind: 'text', text });
        },
        error: () => this.shown.set({ kind: 'none' }),
      });
      onCleanup(() => this.loading?.unsubscribe());
    });
  }

  protected url(): string {
    return mediaUrl(this.file().mediaId);
  }

  protected text(): string {
    const shown = this.shown();
    return shown.kind === 'text' ? shown.text : '';
  }

  protected iconName(): string {
    return fileIconName(this.file().contentType);
  }

  protected noPreview(): string {
    const label = fileTypeLabel(this.file().contentType);
    return label === 'File' ? 'No preview for this file.' : `No preview for ${label} files.`;
  }

  protected measured(event: Event): void {
    const image = event.target as HTMLImageElement;
    this.size.set({ width: image.naturalWidth, height: image.naturalHeight });
  }
}
