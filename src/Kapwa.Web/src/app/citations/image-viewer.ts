import { HlmButton } from '@spartan-ng/helm/button';
import { HlmNativeSelectImports } from '@spartan-ng/helm/native-select';
import { HlmTooltip } from '@spartan-ng/helm/tooltip';
import { Component, computed, inject, input, linkedSignal, output, signal } from '@angular/core';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideChevronLeft, lucideChevronRight, lucideMinus, lucidePlus } from '@ng-icons/lucide';
import { mediaUrl } from '../core/api.service';
import { Keyboard } from '../core/keyboard';
import { MediaView } from '../core/models';

const zoomStep = 1.25;
const minScale = 0.25;
const maxScale = 8;
/** The most one wheel event zooms by, so a mouse wheel's notch is a toolbar step while a trackpad pinch's small events stay smooth. */
const maxWheelExponent = Math.log(zoomStep);

function clampScale(scale: number): number {
  return Math.min(maxScale, Math.max(minScale, scale));
}

/** Safari's pinch, which it sends as these events rather than as a wheel event with Ctrl held. */
interface GestureEvent extends UIEvent {
  /** The distance between the fingers now, as a multiple of their distance when the gesture began. */
  readonly scale: number;
}

function distance(a: { x: number; y: number }, b: { x: number; y: number }): number {
  return Math.hypot(a.x - b.x, a.y - b.y);
}

/** A copy of the citation, which an image can be of. */
export interface ImageCopy {
  /** The copy's ID, which an image names as its `citationHoldingId`. */
  id: string;
  /** The name of the copy's repository. */
  name: string;
}

/** A stored image's new copy: its ID and the copy's ID, or null for no copy named. */
export interface ImageCopyChoice {
  mediaId: string;
  citationHoldingId: string | null;
}

/**
 * One image at a time from a citation's media, with zoom, pan and stepping. Its toolbar is one row, and what is put
 * inside the element goes at the row's end, so the page's own buttons for the image share it.
 */
@Component({
  selector: 'app-image-viewer',
  imports: [HlmButton, HlmNativeSelectImports, HlmTooltip, NgIcon],
  // From the wide layout the viewer fills the height its column leaves it, so a toolbar that wraps shrinks the frame
  // rather than pushing it below the window.
  host: { class: 'lg:flex lg:min-h-0 lg:flex-1 lg:flex-col' },
  providers: [provideIcons({ lucideChevronLeft, lucideChevronRight, lucideMinus, lucidePlus })],
  template: `
    @if (!hasImage()) {
      <p class="text-muted-foreground">No images attached.</p>
    } @else {
      <div class="lg:flex lg:min-h-0 lg:flex-1 lg:flex-col">
        <div class="mb-2 flex flex-wrap items-center gap-x-3 gap-y-2">
          <div class="flex flex-wrap items-center gap-0.5" [class]="collapsed() ? 'max-lg:hidden' : ''">
            @if (media().length > 1 && !localUrl()) {
              <button hlmBtn variant="ghost" size="icon-sm" type="button" aria-label="Previous" hlmTooltip="Previous image" (click)="step(-1)" [disabled]="index() === 0">
                <ng-icon name="lucideChevronLeft" />
              </button>
              <span class="text-muted-foreground px-1 text-xs tabular-nums">{{ index() + 1 }} of {{ media().length }}</span>
              <button hlmBtn variant="ghost" size="icon-sm" type="button" aria-label="Next" hlmTooltip="Next image" (click)="step(1)" [disabled]="index() === media().length - 1">
                <ng-icon name="lucideChevronRight" />
              </button>
              <div class="bg-border mx-1.5 h-4 w-px" aria-hidden="true"></div>
            }
            <button hlmBtn variant="ghost" size="icon-sm" type="button" aria-label="Zoom out" [hlmTooltip]="'Zoom out, or ' + modifier + ' + scroll'" (click)="zoom(1 / zoomStep)">
              <ng-icon name="lucideMinus" />
            </button>
            <span class="min-w-11 text-center text-xs tabular-nums text-muted-foreground">{{ percent() }}</span>
            <button hlmBtn variant="ghost" size="icon-sm" type="button" aria-label="Zoom in" [hlmTooltip]="'Zoom in, or ' + modifier + ' + scroll'" (click)="zoom(zoomStep)">
              <ng-icon name="lucidePlus" />
            </button>
            <button hlmBtn variant="ghost" size="sm" type="button" class="text-muted-foreground hover:text-foreground" (click)="reset()">Fit</button>
          </div>
          <div class="ml-auto flex flex-wrap items-center gap-2">
            @if (copies().length > 0 && !localUrl() && current(); as image) {
              <label class="text-muted-foreground flex items-center gap-1.5 text-xs">
                From
                <hlm-native-select size="sm" data-image-copy [disabled]="!canEdit()" [value]="copyShown()" (valueChange)="onCopy($event ?? '', image.mediaId)">
                  @for (copy of copies(); track copy.id) {
                    <option hlmNativeSelectOption [value]="copy.id" [selected]="copy.id === copyShown()">{{ copy.name }}</option>
                  }
                  <option hlmNativeSelectOption value="" [selected]="copyShown() === ''">Not said</option>
                </hlm-native-select>
              </label>
            }
            <ng-content />
          </div>
        </div>
        @if (hasImage()) {
          <figure class="relative m-0 lg:flex lg:min-h-0 lg:flex-1 lg:flex-col" [class]="collapsed() ? 'max-lg:hidden' : ''">
            <div
              aria-label="Citation image"
              tabindex="0"
              [class]="scale() > 1 ? 'touch-none' : 'touch-pan-y'"
              class="flex h-[40vh] lg:h-auto lg:min-h-0 lg:flex-1 cursor-grab items-center justify-center overflow-hidden rounded-lg border border-border bg-muted/40"
              (wheel)="onWheel($event)"
              (pointerdown)="dragStart($event)"
              (pointermove)="dragMove($event)"
              (pointerup)="dragEnd($event)"
              (pointercancel)="dragEnd($event)"
              (keydown)="onKey($event)"
              (gesturestart)="gestureStart($event)"
              (gesturechange)="gestureChange($event)"
              (gestureend)="gestureEnd($event)"
            >
              <img
                class="max-h-full max-w-full origin-center select-none"
                [src]="src()"
                [alt]="givenName() ?? 'Citation image'"
                [style.transform]="transform()"
                draggable="false"
              />
            </div>
            @if (hint()) {
              <p
                role="status"
                class="pointer-events-none absolute inset-x-0 top-2 mx-auto w-fit rounded-md bg-foreground px-3 py-1 text-xs text-background"
              >
                Hold {{ modifier }} and scroll to zoom
              </p>
            }
            @if (givenName(); as name) {
              <figcaption class="mt-1.5 text-xs text-muted-foreground">{{ name }}</figcaption>
            }
          </figure>
          @if (media().length > 1 && !localUrl()) {
            <ul
              class="mt-2 flex items-center gap-1.5 overflow-x-auto pb-0.5"
              [class]="collapsed() ? 'max-lg:hidden' : ''"
              data-image-strip
              aria-label="Citation images"
            >
              @for (item of media(); track item.mediaId; let i = $index) {
                <li class="shrink-0">
                  <button
                    type="button"
                    class="bg-muted relative block size-11 cursor-pointer overflow-hidden rounded-md border transition-opacity focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring"
                    [class]="i === index() ? 'border-foreground ring-1 ring-foreground opacity-100' : 'border-border opacity-65 hover:opacity-100'"
                    [attr.aria-label]="'Image ' + (i + 1) + ' of ' + media().length"
                    [attr.aria-current]="i === index() ? 'true' : null"
                    (click)="select(i)"
                  >
                    <img class="size-full object-cover" [src]="thumbUrl(item.mediaId)" alt="" draggable="false" />
                  </button>
                </li>
              }
            </ul>
          }
        }
      </div>
    }
  `,
})
export class ImageViewer {
  readonly media = input<MediaView[]>([]);
  /** The citation's copies, which a stored image can be said to be taken from. */
  readonly copies = input<ImageCopy[]>([]);
  /** Whether the user may change the copy an image was taken from: without it the From choice only shows it. */
  readonly canEdit = input(true);
  /** An image held in the browser and not yet saved, shown in place of the stored ones. */
  readonly localUrl = input<string | null>(null);
  /** Whether, below the wide layout, the image and its controls are folded away, leaving only what was put inside. */
  readonly collapsed = input(false);

  /** The copy the user chose for a stored image, or null for none. */
  readonly copyChosen = output<ImageCopyChoice>();

  protected readonly zoomStep = zoomStep;
  protected readonly index = signal(0);
  protected readonly scale = signal(1);
  protected readonly x = signal(0);
  protected readonly y = signal(0);
  protected readonly current = computed(() => this.media()[this.index()] ?? null);
  /** The image's name when someone gave it one, rather than the file name it came with; a bare file name says nothing under the image. */
  protected readonly givenName = computed(() => {
    const text = this.current()?.untrusted;
    return text?.name && text.name !== text.originalFileName ? text.name : null;
  });
  /**
   * The copy the From choice shows: the one picked, until the media are read again, when it is the stored one, so a
   * refused change goes back to what is stored.
   */
  protected readonly copyShown = linkedSignal(() => this.current()?.citationHoldingId ?? '');
  protected readonly hasImage = computed(() => this.localUrl() !== null || this.media().length > 0);
  protected readonly src = computed(() => {
    const local = this.localUrl();
    if (local !== null) {
      return local;
    }
    const item = this.current();
    return item ? mediaUrl(item.mediaId) : null;
  });
  protected readonly transform = computed(
    () => `translate(${this.x()}px, ${this.y()}px) scale(${this.scale()})`,
  );

  protected readonly hint = signal(false);
  /** The key the zoom labels say to hold with the wheel. Either Cmd or Ctrl zooms; this names the user's. */
  protected readonly modifier = inject(Keyboard).modifier;
  protected readonly percent = computed(() => Math.round(this.scale() * 100) + '%');

  private hintTimer: ReturnType<typeof setTimeout> | undefined;
  /** The pointers now down on the frame, by pointer ID; a mouse event without one is keyed `undefined`. */
  private readonly pointers = new Map<number | undefined, { x: number; y: number; type: string | undefined }>();
  private panOrigin: { x: number; y: number; originX: number; originY: number } | null = null;
  private pinchFrom: { distance: number; scale: number } | null = null;
  /** The scale when Safari's pinch gesture began, while one is under way. */
  private gestureFrom: number | null = null;

  protected onCopy(value: string, mediaId: string): void {
    this.copyShown.set(value);
    this.copyChosen.emit({ mediaId, citationHoldingId: value || null });
  }

  protected readonly thumbUrl = mediaUrl;

  protected select(next: number): void {
    if (next >= 0 && next < this.media().length && next !== this.index()) {
      this.index.set(next);
      this.reset();
    }
  }

  protected step(by: number): void {
    this.select(this.index() + by);
  }

  protected zoom(factor: number): void {
    this.scale.update((s) => clampScale(s * factor));
  }

  protected reset(): void {
    this.scale.set(1);
    this.x.set(0);
    this.y.set(0);
  }

  protected onKey(event: KeyboardEvent): void {
    if (event.ctrlKey || event.metaKey || event.altKey) {
      // Those are the browser's own zoom keys.
      return;
    }
    if (event.key === '+' || event.key === '=') {
      this.zoom(zoomStep);
    } else if (event.key === '-') {
      this.zoom(1 / zoomStep);
    } else if (event.key === '0') {
      this.reset();
    } else {
      return;
    }
    event.preventDefault();
  }

  protected onWheel(event: WheelEvent): void {
    if (event.ctrlKey || event.metaKey) {
      event.preventDefault();
      if (this.gestureFrom !== null) {
        // Safari's pinch is zooming from its gesture events already.
        return;
      }
      this.zoom(Math.exp(Math.max(-maxWheelExponent, Math.min(maxWheelExponent, -event.deltaY * 0.01))));
      return;
    }
    this.hint.set(true);
    clearTimeout(this.hintTimer);
    this.hintTimer = setTimeout(() => this.hint.set(false), 1500);
  }

  protected gestureStart(event: Event): void {
    // Without this Safari zooms the page.
    event.preventDefault();
    this.gestureFrom = this.scale();
  }

  protected gestureChange(event: Event): void {
    event.preventDefault();
    if (this.gestureFrom === null || this.pinchFrom) {
      // On a touch screen the two pointers pinch already.
      return;
    }
    this.scale.set(clampScale(this.gestureFrom * (event as GestureEvent).scale));
  }

  protected gestureEnd(event: Event): void {
    event.preventDefault();
    this.gestureFrom = null;
  }

  protected dragStart(event: PointerEvent): void {
    this.pointers.set(event.pointerId, { x: event.clientX, y: event.clientY, type: event.pointerType });
    try {
      (event.currentTarget as HTMLElement).setPointerCapture(event.pointerId);
    } catch {
      // Capture is only a convenience; dragging still works without it.
    }
    this.restart();
  }

  protected dragMove(event: PointerEvent): void {
    const pointer = this.pointers.get(event.pointerId);
    if (!pointer) {
      return;
    }
    pointer.x = event.clientX;
    pointer.y = event.clientY;
    if (this.pinchFrom && this.pointers.size === 2) {
      const [a, b] = [...this.pointers.values()];
      this.scale.set(clampScale((this.pinchFrom.scale * distance(a, b)) / this.pinchFrom.distance));
    } else if (this.panOrigin) {
      this.x.set(this.panOrigin.originX + event.clientX - this.panOrigin.x);
      this.y.set(this.panOrigin.originY + event.clientY - this.panOrigin.y);
    }
  }

  protected dragEnd(event: PointerEvent): void {
    this.pointers.delete(event.pointerId);
    this.restart();
  }

  /** Works out from the pointers now down whether the next moves pinch, pan or do nothing. */
  private restart(): void {
    this.pinchFrom = null;
    this.panOrigin = null;
    const down = [...this.pointers.values()];
    if (down.length === 2 && down.every((p) => p.type === 'touch')) {
      const apart = distance(down[0], down[1]);
      if (apart > 0) {
        this.pinchFrom = { distance: apart, scale: this.scale() };
      }
    } else if (down.length === 1 && (down[0].type !== 'touch' || this.scale() > 1)) {
      this.panOrigin = { x: down[0].x, y: down[0].y, originX: this.x(), originY: this.y() };
    }
  }
}
