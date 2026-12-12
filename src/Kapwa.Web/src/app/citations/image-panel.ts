import { NgTemplateOutlet } from '@angular/common';
import { Component, OnDestroy, computed, input, model, output, signal } from '@angular/core';
import { HlmButton } from '@spartan-ng/helm/button';
import { ImageCopy, ImageCopyChoice, ImageViewer } from '../citations/image-viewer';
import { imageTypes } from '../core/files';
import { MediaView } from '../core/models';

/**
 * The image side of the citation screen: a drop area with a file picker while no image is held, and a preview of the
 * held image after, whose toolbar holds the picker's button. An image can be chosen, dropped on the panel or pasted from the clipboard. It sends nothing; the
 * page around it uploads what `chosen` reports. An image belongs to the citation, whether or not it has repositories;
 * the viewer's From choice names the copy a stored image was taken from.
 */
@Component({
  selector: 'app-image-panel',
  imports: [NgTemplateOutlet, HlmButton, ImageViewer],
  host: { '(document:paste)': 'onPaste($event)' },
  template: `
    <div data-drop-area class="lg:flex lg:min-h-0 lg:flex-1 lg:flex-col" (dragover)="$event.preventDefault()" (drop)="onDrop($event)">
      <input
        #picker
        class="hidden"
        type="file"
        [accept]="accept"
        aria-label="Image file"
        (change)="onPick($event)"
      />
      <ng-template #tools>
        <button hlmBtn variant="outline" size="sm" type="button" [disabled]="busy()" (click)="picker.click()">
          {{ previewUrl() ? 'Choose a different image' : media().length > 0 ? 'Add an image' : 'Choose an image' }}
        </button>
        @if (holdsImage()) {
          <button hlmBtn variant="outline" size="sm" type="button" class="lg:hidden" (click)="hidden.set(!hidden())">
            {{ hidden() ? 'Show scan' : 'Hide scan' }}
          </button>
        }
      </ng-template>
      @if (holdsImage()) {
        <!-- The viewer's toolbar takes the panel's buttons, so the image has one row of controls above it. -->
        <app-image-viewer [localUrl]="previewUrl()" [media]="media()" [copies]="copies()" [collapsed]="hidden()" (copyChosen)="copyChosen.emit($event)">
          <ng-container [ngTemplateOutlet]="tools" />
        </app-image-viewer>
      } @else {
        <div class="mb-2 flex items-center gap-2">
          <ng-container [ngTemplateOutlet]="tools" />
        </div>
        <div class="bg-muted flex h-[40vh] flex-col items-center justify-center gap-3 border border-dashed border-border p-6 text-center lg:h-auto lg:min-h-0 lg:flex-1">
          <p class="text-muted-foreground text-sm">Drop an image here, or paste one from the clipboard.</p>
        </div>
      }
      @if (message(); as text) {
        <p class="text-destructive mt-2 text-sm" role="alert">{{ text }}</p>
      }
    </div>
  `,
})
export class ImagePanel implements OnDestroy {
  protected readonly accept = imageTypes.join(',');
  /** The images a stored citation already has. */
  readonly media = input<MediaView[]>([]);
  /** The citation's copies, which a stored image can be said to be taken from. */
  readonly copies = input<ImageCopy[]>([]);
  /** Whether a chosen image is held and previewed, as on a new citation; else it is only reported, as the page sends it at once. */
  readonly holds = input(true);
  /** Whether the page is sending an image, so no other is taken meanwhile. */
  readonly busy = input(false);
  /** The image the user chose, dropped or pasted. */
  readonly chosen = output<File>();
  /** The copy the user chose for a stored image, or null for none. */
  readonly copyChosen = output<ImageCopyChoice>();

  protected readonly previewUrl = signal<string | null>(null);
  protected readonly message = signal<string | null>(null);
  /** Whether the scan and its controls are hidden on a narrow screen, to leave the form the room; from the wide layout they always show. */
  protected readonly hidden = signal(false);
  protected readonly holdsImage = computed(() => this.previewUrl() !== null || this.media().length > 0);

  ngOnDestroy(): void {
    this.forget();
  }

  /** Drops the held image and its preview. */
  clear(): void {
    this.forget();
    this.message.set(null);
  }

  protected onPick(event: Event): void {
    const input = event.target as HTMLInputElement;
    this.take(input.files?.item(0) ?? null);
    input.value = '';
  }

  protected onDrop(event: Event): void {
    event.preventDefault();
    this.take((event as DragEvent).dataTransfer?.files?.[0] ?? null);
  }

  protected onPaste(event: ClipboardEvent): void {
    const file = event.clipboardData?.files?.[0] ?? null;
    if (file) {
      event.preventDefault();
      this.take(file);
    }
  }

  private take(file: File | null): void {
    if (!file || this.busy()) {
      return;
    }
    if (!imageTypes.includes(file.type)) {
      this.message.set('Use a JPEG, PNG or WebP image.');
      return;
    }
    this.forget();
    this.message.set(null);
    if (this.holds()) {
      this.previewUrl.set(URL.createObjectURL(file));
    }
    this.chosen.emit(file);
  }

  private forget(): void {
    const url = this.previewUrl();
    if (url !== null) {
      URL.revokeObjectURL(url);
      this.previewUrl.set(null);
    }
  }
}
