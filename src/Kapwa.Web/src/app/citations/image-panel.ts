import { NgTemplateOutlet } from '@angular/common';
import { Component, computed, input, output, signal, viewChild } from '@angular/core';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideImage, lucidePlus } from '@ng-icons/lucide';
import { HlmAlert } from '@spartan-ng/helm/alert';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmEmptyImports } from '@spartan-ng/helm/empty';
import { ImageActionTarget, ImageCopy, ImageViewer, PendingImage } from '../citations/image-viewer';
import { chosenFiles, droppedFiles, filterImageFiles, imageTypes, pastedFiles } from '../core/files';
import { MediaView } from '../core/models';

/**
 * The image side of the citation screen: a drop area with a file picker while no image is held, or in its compact form
 * only the Add image button, and a preview of the held images after, whose toolbar holds the Add image button. One or
 * more images can be chosen, dropped on the panel or pasted from the clipboard. It sends nothing; the page around it
 * uploads or stages what `chosen` reports.
 */
@Component({
  selector: 'app-image-panel',
  imports: [NgTemplateOutlet, HlmAlert, HlmButton, HlmEmptyImports, ImageViewer, NgIcon],
  providers: [provideIcons({ lucideImage, lucidePlus })],
  host: { '(document:paste)': 'onPaste($event)' },
  template: `
    <!-- The lone button keeps its own width, so only the full panel stretches. -->
    <div data-drop-area [class]="compact() && !holdsImage() ? '' : 'lg:flex lg:min-h-0 lg:flex-1 lg:flex-col'" (dragover)="$event.preventDefault()" (drop)="onDrop($event)">
      <input
        #picker
        class="hidden"
        type="file"
        multiple
        [accept]="accept"
        aria-label="Image file"
        (change)="onPick($event)"
      />
      <ng-template #tools>
        @if (canEdit()) {
          <button hlmBtn variant="outline" size="sm" type="button" class="gap-1.5" [disabled]="busy()" (click)="picker.click()">
            @if (holdsImage()) {
              <ng-icon name="lucidePlus" class="text-xs" aria-hidden="true" />
              <span>Add image</span>
            } @else {
              <span>Choose images</span>
            }
          </button>
        }
        @if (holdsImage()) {
          <button hlmBtn variant="outline" size="sm" type="button" class="lg:hidden" (click)="hidden.set(!hidden())">
            @if (imageCount() > 1) {
              {{ hidden() ? 'Show images' : 'Hide images' }}
            } @else {
              {{ hidden() ? 'Show image' : 'Hide image' }}
            }
          </button>
        }
      </ng-template>
      @if (holdsImage()) {
        <!-- The viewer's toolbar takes the panel's buttons, so the image has one row of controls above it. -->
        <app-image-viewer
          [pending]="pending()"
          [media]="media()"
          [copies]="copies()"
          [canEdit]="canEdit()"
          [collapsed]="hidden()"
          (editRequested)="editRequested.emit($event)"
          (removeRequested)="removeRequested.emit($event)"
        >
          <ng-container [ngTemplateOutlet]="tools" />
        </app-image-viewer>
      } @else if (compact()) {
        @if (canEdit()) {
          <button hlmBtn variant="ghost" size="sm" type="button" class="text-muted-foreground hover:text-foreground gap-1.5" [disabled]="busy()" (click)="picker.click()">
            <ng-icon name="lucideImage" aria-hidden="true" />
            <span>Add image</span>
          </button>
        }
      } @else {
        <hlm-empty class="h-[40vh] border lg:h-auto lg:min-h-0">
          <hlm-empty-header>
            <hlm-empty-media variant="icon"><ng-icon name="lucideImage" /></hlm-empty-media>
            <p hlmEmptyTitle>{{ canEdit() ? 'No image attached' : 'This citation has no image.' }}</p>
            @if (canEdit()) {
              <p hlmEmptyDescription>Drop images here, or paste one from the clipboard.</p>
            }
          </hlm-empty-header>
          @if (canEdit()) {
            <hlm-empty-content>
              <ng-container [ngTemplateOutlet]="tools" />
            </hlm-empty-content>
          }
        </hlm-empty>
      }
      @if (message(); as text) {
        <div hlmAlert variant="destructive" class="mt-2">{{ text }}</div>
      }
    </div>
  `,
})
export class ImagePanel {
  protected readonly accept = imageTypes.join(',');
  /** The images a stored citation already has. */
  readonly media = input<MediaView[]>([]);
  /** The images staged locally on a new citation. */
  readonly pending = input<PendingImage[]>([]);
  /** The citation's copies, which a stored image can be said to be taken from. */
  readonly copies = input<ImageCopy[]>([]);
  /** Whether to render as the Add image button alone when no image is attached. */
  readonly compact = input(false);
  /** Whether the page is sending images, so no others are taken meanwhile. */
  readonly busy = input(false);
  /** Whether the user may add, edit, or remove images: without it the panel only shows what is held. */
  readonly canEdit = input(true);
  /** The images the user chose, dropped or pasted. */
  readonly chosen = output<File[]>();
  /** Forwarded when the user asks to edit the current image's details. */
  readonly editRequested = output<ImageActionTarget>();
  /** Forwarded when the user asks to remove the current image. */
  readonly removeRequested = output<ImageActionTarget>();

  private readonly viewer = viewChild(ImageViewer);
  protected readonly message = signal<string | null>(null);
  /** Whether the image and its controls are hidden on a narrow screen, to leave the form the room; from the wide layout they always show. */
  protected readonly hidden = signal(false);
  protected readonly imageCount = computed(() => (this.pending().length > 0 ? this.pending().length : this.media().length));
  protected readonly holdsImage = computed(() => this.imageCount() > 0);

  /** Jumps the viewer to the last image, e.g. right after adding one. */
  showLast(): void {
    this.viewer()?.selectLast();
  }

  protected onPick(event: Event): void {
    this.take(chosenFiles(event));
  }

  protected onDrop(event: Event): void {
    this.take(droppedFiles(event));
  }

  protected onPaste(event: ClipboardEvent): void {
    this.take(pastedFiles(event));
  }

  private take(files: File[]): void {
    if (files.length === 0 || this.busy() || !this.canEdit()) {
      return;
    }
    const { valid, message } = filterImageFiles(files);
    this.message.set(message);
    if (valid.length === 0) {
      return;
    }
    this.chosen.emit(valid);
  }
}
