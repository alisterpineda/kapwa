import { NgTemplateOutlet } from '@angular/common';
import { Component, computed, input, output, signal } from '@angular/core';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideImage } from '@ng-icons/lucide';
import { HlmAlert } from '@spartan-ng/helm/alert';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmEmptyImports } from '@spartan-ng/helm/empty';
import { ImageCopy, ImageCopyChoice, ImageViewer } from '../citations/image-viewer';
import { chosenFile, droppedFile, imageTypes, notAnImageMessage, pastedFile } from '../core/files';
import { MediaView } from '../core/models';

/**
 * The image side of the citation screen: a drop area with a file picker while no image is held, or in its compact form
 * only the Add image button, and a preview of the held image after, whose toolbar holds the picker's button. An image can
 * be chosen, dropped on the panel or pasted from the clipboard. It sends nothing; the
 * page around it uploads what `chosen` reports. An image belongs to the citation, whether or not it has repositories;
 * the viewer's From choice names the copy a stored image was taken from.
 */
@Component({
  selector: 'app-image-panel',
  imports: [NgTemplateOutlet, HlmAlert, HlmButton, HlmEmptyImports, ImageViewer, NgIcon],
  providers: [provideIcons({ lucideImage })],
  host: { '(document:paste)': 'onPaste($event)' },
  template: `
    <!-- The lone button keeps its own width, so only the full panel stretches. -->
    <div data-drop-area [class]="compact() && !holdsImage() ? '' : 'lg:flex lg:min-h-0 lg:flex-1 lg:flex-col'" (dragover)="$event.preventDefault()" (drop)="onDrop($event)">
      <input
        #picker
        class="hidden"
        type="file"
        [accept]="accept"
        aria-label="Image file"
        (change)="onPick($event)"
      />
      <ng-template #tools>
        @if (canEdit()) {
          <button hlmBtn variant="outline" size="sm" type="button" [disabled]="busy()" (click)="picker.click()">
            {{ localUrl() ? 'Choose a different image' : media().length > 0 ? 'Add an image' : 'Choose an image' }}
          </button>
        }
        @if (holdsImage()) {
          <button hlmBtn variant="outline" size="sm" type="button" class="lg:hidden" (click)="hidden.set(!hidden())">
            @if (media().length > 1) {
              {{ hidden() ? 'Show images' : 'Hide images' }}
            } @else {
              {{ hidden() ? 'Show image' : 'Hide image' }}
            }
          </button>
        }
      </ng-template>
      @if (holdsImage()) {
        <!-- The viewer's toolbar takes the panel's buttons, so the image has one row of controls above it. -->
        <app-image-viewer [localUrl]="localUrl()" [media]="media()" [copies]="copies()" [canEdit]="canEdit()" [collapsed]="hidden()" (copyChosen)="copyChosen.emit($event)">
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
              <p hlmEmptyDescription>Drop an image here, or paste one from the clipboard.</p>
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
  /** The citation's copies, which a stored image can be said to be taken from. */
  readonly copies = input<ImageCopy[]>([]);
  /** Whether to render as the Add image button alone when no image is attached. */
  readonly compact = input(false);
  /** An externally managed local preview URL (e.g. preserved across layout switches on a new citation). */
  readonly localUrl = input<string | null>(null);
  /** Whether the page is sending an image, so no other is taken meanwhile. */
  readonly busy = input(false);
  /** Whether the user may add an image and choose its copy: without it the panel only shows what is held. */
  readonly canEdit = input(true);
  /** The image the user chose, dropped or pasted. */
  readonly chosen = output<File>();
  /** The copy the user chose for a stored image, or null for none. */
  readonly copyChosen = output<ImageCopyChoice>();

  protected readonly message = signal<string | null>(null);
  /** Whether the image and its controls are hidden on a narrow screen, to leave the form the room; from the wide layout they always show. */
  protected readonly hidden = signal(false);
  protected readonly holdsImage = computed(() => this.localUrl() !== null || this.media().length > 0);

  protected onPick(event: Event): void {
    this.take(chosenFile(event));
  }

  protected onDrop(event: Event): void {
    this.take(droppedFile(event));
  }

  protected onPaste(event: ClipboardEvent): void {
    this.take(pastedFile(event));
  }

  private take(file: File | null): void {
    if (!file || this.busy() || !this.canEdit()) {
      return;
    }
    if (!imageTypes.includes(file.type)) {
      this.message.set(notAnImageMessage);
      return;
    }
    this.message.set(null);
    this.chosen.emit(file);
  }
}
