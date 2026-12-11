import { NgTemplateOutlet } from '@angular/common';
import { Component, OnDestroy, computed, input, model, output, signal } from '@angular/core';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmInput } from '@spartan-ng/helm/input';
import { ImageCopy, ImageViewer } from '../citations/image-viewer';
import { imageTypes } from '../core/files';
import { MediaView } from '../core/models';
import { noImageRepositoryMessage, pickImageRepositoryMessage } from './citation-form';

/**
 * The image side of the citation screen: a drop area with a file picker while no image is held, and a preview of the
 * held image after, whose toolbar holds the picker's button. An image can be chosen, dropped on the panel or pasted from the clipboard. It sends nothing; the
 * page around it uploads what `chosen` reports. An image belongs to one of the citation's repositories: with several
 * the panel asks which and holds a stored citation's image until one is picked, with one it needs no answer, and with
 * none it takes no image and says to add a repository first.
 */
@Component({
  selector: 'app-image-panel',
  imports: [NgTemplateOutlet, HlmButton, HlmInput, ImageViewer],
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
      @if (targets().length === 0) {
        <p class="text-muted-foreground mb-2 text-sm" data-no-repository>{{ noRepositoryMessage }}</p>
      } @else if (targets().length > 1) {
        <div class="mb-2 flex items-center gap-2">
          <label class="text-sm" for="image-repository">Repository of the image</label>
          <select hlmInput id="image-repository" class="w-auto" [value]="target() ?? ''" (change)="onTarget($event)">
            <option value="">Choose a repository</option>
            @for (option of targets(); track option.id) {
              <option [value]="option.id" [selected]="option.id === target()">{{ option.name }}</option>
            }
          </select>
        </div>
      }
      <ng-template #tools>
        <button hlmBtn variant="outline" size="sm" type="button" [disabled]="busy() || targets().length === 0" (click)="picker.click()">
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
        <app-image-viewer [localUrl]="previewUrl()" [media]="media()" [copies]="labels() ?? targets()" [collapsed]="hidden()">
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
  protected readonly noRepositoryMessage = noImageRepositoryMessage;
  protected readonly accept = imageTypes.join(',');
  /** The images a stored citation already has. */
  readonly media = input<MediaView[]>([]);
  /** The repositories an image can belong to: a stored citation's copies, or a new citation's chosen rows. */
  readonly targets = input<ImageCopy[]>([]);
  /** The repositories the shown images are labelled from, when they are more than the targets; the targets otherwise. */
  readonly labels = input<ImageCopy[] | undefined>(undefined);
  /** The ID of the target picked while there are several, or null while none is. */
  readonly target = model<string | null>(null);
  /** Whether a chosen image is held and previewed, as on a new citation; else it is only reported, as the page sends it at once. */
  readonly holds = input(true);
  /** Whether the page is sending an image, so no other is taken meanwhile. */
  readonly busy = input(false);
  /** The image the user chose, dropped or pasted. */
  readonly chosen = output<File>();

  protected readonly previewUrl = signal<string | null>(null);
  protected readonly message = signal<string | null>(null);
  /** Whether the scan and its controls are hidden on a narrow screen, to leave the form the room; from the wide layout they always show. */
  protected readonly hidden = signal(false);
  /** A stored citation's image dropped before a repository was picked, sent when one is. */
  private waiting: File | null = null;
  protected readonly holdsImage = computed(() => this.previewUrl() !== null || this.media().length > 0);

  ngOnDestroy(): void {
    this.forget();
  }

  /** Drops the held image and its preview. */
  clear(): void {
    this.waiting = null;
    this.forget();
    this.message.set(null);
  }

  protected onPick(event: Event): void {
    const input = event.target as HTMLInputElement;
    this.take(input.files?.item(0) ?? null);
    input.value = '';
  }

  protected onTarget(event: Event): void {
    this.target.set((event.target as HTMLSelectElement).value || null);
    const file = this.waiting;
    if (file && this.target() !== null) {
      this.waiting = null;
      this.message.set(null);
      this.chosen.emit(file);
    }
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
    if (!file || this.busy() || this.targets().length === 0) {
      return;
    }
    if (!imageTypes.includes(file.type)) {
      this.message.set('Use a JPEG, PNG or WebP image.');
      return;
    }
    this.forget();
    this.message.set(null);
    this.waiting = null;
    if (this.holds()) {
      this.previewUrl.set(URL.createObjectURL(file));
    } else if (this.targets().length > 1 && !this.targets().some((option) => option.id === this.target())) {
      this.waiting = file;
      this.message.set(pickImageRepositoryMessage);
      return;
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
