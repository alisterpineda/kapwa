import { Component, DestroyRef, ElementRef, computed, effect, inject, input, output, signal, untracked, viewChild } from '@angular/core';
import { NgIcon, provideIcons } from '@ng-icons/core';
import {
  lucideChevronLeft,
  lucideChevronRight,
  lucideDownload,
  lucideExternalLink,
  lucideMinus,
  lucidePencil,
  lucidePlus,
  lucideRotateCw,
  lucideTrash2,
} from '@ng-icons/lucide';
import { HlmBadge } from '@spartan-ng/helm/badge';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmDropdownMenuImports } from '@spartan-ng/helm/dropdown-menu';
import { HlmKbd } from '@spartan-ng/helm/kbd';
import { HlmSeparator } from '@spartan-ng/helm/separator';
import { DEFAULT_TOOLTIP_CONTENT_CLASSES, HlmTooltip } from '@spartan-ng/helm/tooltip';
import { mediaUrl, thumbnailUrl } from '../core/api.service';
import { downloadFile } from '../core/files';
import { Keyboard } from '../core/keyboard';
import { MediaView } from '../core/models';
import { RowMenu } from '../edit/row-menu';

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

/** An image staged in the browser for a new citation, not yet uploaded to the server. */
export interface PendingImage {
  id: string;
  file: File;
  url: string;
  /** Custom name given before saving, or null to use the file's own name. */
  name: string | null;
}

/** Natural pixel dimensions of the image currently loaded in the viewer. */
export interface ImageDimensions {
  width: number;
  height: number;
}

/**
 * Scale factor that fits an image rotated 90° or 270° inside its frame without clipping, capped so small images are not
 * upscaled beyond their natural pixel size. Returns 1 when unrotated or when layout dimensions are unavailable.
 */
export function rotationFitScale(
  frame: ImageDimensions | null,
  rendered: ImageDimensions | null,
  natural: ImageDimensions | null,
  rotation: number,
): number {
  if (rotation % 180 === 0 || !frame || !rendered || frame.width <= 0 || frame.height <= 0 || rendered.width <= 0 || rendered.height <= 0) {
    return 1;
  }
  const fit = Math.min(frame.width / rendered.height, frame.height / rendered.width);
  const maxUpscale = natural && natural.width > 0 ? Math.max(1, natural.width / rendered.width) : 1;
  return Math.min(fit, maxUpscale);
}

/** The image an editor asked to edit or remove from the viewer. */
export type ImageActionTarget =
  | { kind: 'stored'; media: MediaView; dimensions: ImageDimensions | null }
  | { kind: 'pending'; pending: PendingImage; dimensions: ImageDimensions | null };

type ViewerItem =
  | { kind: 'stored'; id: string; url: string; media: MediaView }
  | { kind: 'pending'; id: string; url: string; pending: PendingImage };

/**
 * One image at a time from a citation's media (or staged pending images on a new citation), with zoom, pan, rotate and
 * stepping. Its top toolbar holds viewer controls on the left and projected collection buttons on the right; below the
 * frame sits a bar scoped to the current image with its caption, repository copy, and actions menu.
 */
@Component({
  selector: 'app-image-viewer',
  imports: [HlmBadge, HlmButton, HlmDropdownMenuImports, HlmKbd, HlmSeparator, HlmTooltip, NgIcon, RowMenu],
  // From the wide layout the viewer fills the height its column leaves it, so a toolbar that wraps shrinks the frame
  // rather than pushing it below the window.
  host: { class: 'lg:flex lg:min-h-0 lg:flex-1 lg:flex-col' },
  providers: [
    provideIcons({
      lucideChevronLeft,
      lucideChevronRight,
      lucideDownload,
      lucideExternalLink,
      lucideMinus,
      lucidePencil,
      lucidePlus,
      lucideRotateCw,
      lucideTrash2,
    }),
  ],
  template: `
    @if (!hasImage()) {
      <p class="text-muted-foreground">No images attached.</p>
    } @else {
      <div class="lg:flex lg:min-h-0 lg:flex-1 lg:flex-col">
        <div class="mb-2 flex flex-wrap items-center gap-x-3 gap-y-2">
          <div class="flex flex-wrap items-center gap-0.5" [class]="collapsed() ? 'max-lg:hidden' : ''">
            @if (items().length > 1) {
              <button hlmBtn variant="ghost" size="icon-sm" type="button" aria-label="Previous" hlmTooltip="Previous image" (click)="step(-1)" [disabled]="activeIndex() === 0">
                <ng-icon name="lucideChevronLeft" />
              </button>
              <span class="text-muted-foreground px-1 text-xs tabular-nums">{{ activeIndex() + 1 }} of {{ items().length }}</span>
              <button hlmBtn variant="ghost" size="icon-sm" type="button" aria-label="Next" hlmTooltip="Next image" (click)="step(1)" [disabled]="activeIndex() === items().length - 1">
                <ng-icon name="lucideChevronRight" />
              </button>
              <hlm-separator orientation="vertical" decorative class="mx-1.5 h-4 data-vertical:self-center" />
            }
            <button hlmBtn variant="ghost" size="icon-sm" type="button" aria-label="Zoom out" [hlmTooltip]="'Zoom out, or ' + modifier + ' + scroll'" (click)="zoom(1 / zoomStep)">
              <ng-icon name="lucideMinus" />
            </button>
            <span class="min-w-11 text-center text-xs tabular-nums text-muted-foreground">{{ percent() }}</span>
            <button hlmBtn variant="ghost" size="icon-sm" type="button" aria-label="Zoom in" [hlmTooltip]="'Zoom in, or ' + modifier + ' + scroll'" (click)="zoom(zoomStep)">
              <ng-icon name="lucidePlus" />
            </button>
            <button hlmBtn variant="ghost" size="sm" type="button" (click)="reset()">Fit</button>
            <hlm-separator orientation="vertical" decorative class="mx-1 h-4 data-vertical:self-center" />
            <button hlmBtn variant="ghost" size="icon-sm" type="button" aria-label="Rotate" hlmTooltip="Rotate 90°" (click)="rotate()">
              <ng-icon name="lucideRotateCw" />
            </button>
          </div>
          <div class="ml-auto flex flex-wrap items-center gap-2">
            <ng-content />
          </div>
        </div>
        <figure class="relative m-0 lg:flex lg:min-h-0 lg:flex-1 lg:flex-col" [class]="collapsed() ? 'max-lg:hidden' : ''">
          <div
            #frame
            aria-label="Citation image"
            tabindex="0"
            [class]="scale() > 1 ? 'touch-none' : 'touch-pan-y'"
            class="relative flex h-[40vh] lg:h-auto lg:min-h-0 lg:flex-1 cursor-grab items-center justify-center overflow-hidden rounded-lg border border-border bg-muted/40"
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
              #imageEl
              class="max-h-full max-w-full origin-center select-none"
              [src]="src()"
              [alt]="altText()"
              [style.transform]="transform()"
              draggable="false"
              (load)="onImageLoad($event)"
            />
            @if (isPending()) {
              <span
                hlmBadge
                variant="outline"
                data-pending-badge
                class="pointer-events-none absolute top-2 left-2 bg-background/90 text-muted-foreground backdrop-blur-xs"
              >
                Saves with citation
              </span>
            }
          </div>
          @if (hint()) {
            <p
              role="status"
              class="pointer-events-none absolute inset-x-0 top-2 mx-auto w-fit"
              [class]="tooltipClasses"
            >
              Hold <kbd hlmKbd class="bg-background/20 text-background">{{ modifier }}</kbd> and scroll to zoom
            </p>
          }
          <figcaption class="mt-1.5 flex min-h-7 items-center justify-between gap-2 text-xs" data-image-bar>
            <div class="flex min-w-0 flex-1 flex-wrap items-center gap-x-2 gap-y-0.5">
              @if (canEdit()) {
                <button
                  hlmBtn
                  variant="ghost"
                  size="xs"
                  type="button"
                  data-image-caption
                  class="group -mx-1 max-w-full px-1 text-left font-normal"
                  (click)="requestEdit()"
                >
                  <span class="truncate" [class]="hasCustomName() ? 'font-medium text-foreground' : 'text-muted-foreground'">
                    {{ displayName() ?? 'Add name' }}
                  </span>
                  <ng-icon
                    name="lucidePencil"
                    class="text-muted-foreground opacity-0 transition-opacity group-hover:opacity-100 group-focus-visible:opacity-100"
                    aria-hidden="true"
                  />
                </button>
              } @else if (displayName(); as name) {
                <span data-image-caption class="truncate" [class]="hasCustomName() ? 'font-medium text-foreground' : 'text-muted-foreground'">{{ name }}</span>
              }
              @if (copyName(); as repo) {
                @if (canEdit() || displayName()) {
                  <span class="text-muted-foreground" aria-hidden="true">·</span>
                }
                <span data-image-copy-label class="text-muted-foreground truncate">From {{ repo }}</span>
              }
            </div>
            <div class="flex shrink-0 items-center gap-1">
              @if (canEdit()) {
                <app-row-menu label="Actions for this image" [menu]="imageMenu" [data]="{}" />
              } @else if (currentStored(); as stored) {
                <a
                  hlmBtn
                  variant="ghost"
                  size="sm"
                  data-image-download
                  [href]="mediaUrl(stored.mediaId)"
                  [attr.download]="downloadName(stored)"
                >
                  <ng-icon name="lucideDownload" data-icon="inline-start" aria-hidden="true" />
                  <span>Download</span>
                </a>
              }
            </div>
          </figcaption>
        </figure>
        @if (items().length > 1) {
          <ul
            class="mt-1 -mx-1 flex items-center gap-1.5 overflow-x-auto p-1"
            [class]="collapsed() ? 'max-lg:hidden' : ''"
            data-image-strip
            aria-label="Citation images"
          >
            @for (item of items(); track item.id; let i = $index) {
              <li class="shrink-0">
                <button
                  type="button"
                  class="bg-muted relative block size-11 cursor-pointer overflow-hidden rounded-md border transition-opacity outline-none focus-visible:ring-3 focus-visible:ring-ring/50"
                  [class]="i === activeIndex() ? 'border-foreground ring-1 ring-foreground opacity-100' : 'border-border opacity-65 hover:opacity-100'"
                  [attr.aria-label]="'Image ' + (i + 1) + ' of ' + items().length"
                  [attr.aria-current]="i === activeIndex() ? 'true' : null"
                  (click)="select(i)"
                >
                  <img
                    class="size-full object-cover"
                    [src]="thumbSrc(item)"
                    alt=""
                    loading="lazy"
                    draggable="false"
                    (error)="onThumbError(item)"
                  />
                </button>
              </li>
            }
          </ul>
        }
      </div>
    }

    <ng-template #imageMenu>
      <hlm-dropdown-menu class="min-w-44">
        <button hlmDropdownMenuItem type="button" (triggered)="requestEdit()">
          <ng-icon name="lucidePencil" aria-hidden="true" />
          <span>Edit details</span>
        </button>
        @if (currentStored(); as stored) {
          <button hlmDropdownMenuItem type="button" (triggered)="download(stored)">
            <ng-icon name="lucideDownload" aria-hidden="true" />
            <span>Download</span>
          </button>
          <button hlmDropdownMenuItem type="button" (triggered)="openInNewTab(stored)">
            <ng-icon name="lucideExternalLink" aria-hidden="true" />
            <span>Open in new tab</span>
          </button>
        }
        <div hlmDropdownMenuSeparator></div>
        <button hlmDropdownMenuItem type="button" variant="destructive" (triggered)="requestRemove()">
          <ng-icon name="lucideTrash2" aria-hidden="true" />
          <span>Remove image</span>
        </button>
      </hlm-dropdown-menu>
    </ng-template>
  `,
})
export class ImageViewer {
  protected readonly tooltipClasses = DEFAULT_TOOLTIP_CONTENT_CLASSES;
  readonly media = input<MediaView[]>([]);
  /** Images staged in the browser on a new citation, shown in place of stored media. */
  readonly pending = input<PendingImage[]>([]);
  /** The citation's copies, which a stored image can be said to be taken from. */
  readonly copies = input<ImageCopy[]>([]);
  /** Whether the user may edit or remove the image: without it the bar only shows details and Download. */
  readonly canEdit = input(true);
  /** Whether, below the wide layout, the image and its controls are folded away, leaving only what was put inside. */
  readonly collapsed = input(false);

  /** Emits when the user asks to edit the current image's details. */
  readonly editRequested = output<ImageActionTarget>();
  /** Emits when the user asks to remove the current image. */
  readonly removeRequested = output<ImageActionTarget>();

  protected readonly zoomStep = zoomStep;
  protected readonly mediaUrl = mediaUrl;
  protected readonly index = signal(0);
  protected readonly scale = signal(1);
  protected readonly rotation = signal(0);
  protected readonly x = signal(0);
  protected readonly y = signal(0);
  private readonly dimensions = signal<ImageDimensions | null>(null);
  private readonly frameSize = signal<ImageDimensions | null>(null);
  private readonly renderedSize = signal<ImageDimensions | null>(null);
  private readonly failedThumbnails = signal<readonly string[]>([]);
  private readonly frameEl = viewChild<ElementRef<HTMLElement>>('frame');
  private readonly imageEl = viewChild<ElementRef<HTMLImageElement>>('imageEl');
  private readonly destroyed = inject(DestroyRef);
  /** The image URL last seen after a reset, so external item changes reset without undoing a zoom right after select(). */
  private shownSrc: string | null | undefined;

  protected readonly items = computed<ViewerItem[]>(() => {
    const staged = this.pending();
    if (staged.length > 0) {
      return staged.map((pending) => ({ kind: 'pending', id: pending.id, url: pending.url, pending }));
    }
    return this.media().map((item) => ({ kind: 'stored', id: item.mediaId, url: mediaUrl(item.mediaId), media: item }));
  });

  protected readonly activeIndex = computed(() => Math.min(this.index(), Math.max(0, this.items().length - 1)));
  protected readonly current = computed(() => this.items()[this.activeIndex()] ?? null);
  protected readonly currentStored = computed(() => {
    const item = this.current();
    return item?.kind === 'stored' ? item.media : null;
  });
  protected readonly isPending = computed(() => this.current()?.kind === 'pending');
  protected readonly hasImage = computed(() => this.items().length > 0);
  protected readonly src = computed(() => this.current()?.url ?? null);

  /** Whether the current image has a custom name distinct from its original file name. */
  protected readonly hasCustomName = computed(() => {
    const item = this.current();
    if (!item) {
      return false;
    }
    if (item.kind === 'pending') {
      return Boolean(item.pending.name && item.pending.name !== item.pending.file.name);
    }
    const { name, originalFileName } = item.media.untrusted;
    return Boolean(name && name !== originalFileName);
  });

  /** The name shown in the current-image bar: the custom name if given, else the original file name. */
  protected readonly displayName = computed(() => {
    const item = this.current();
    if (!item) {
      return null;
    }
    if (item.kind === 'pending') {
      return item.pending.name ?? (item.pending.file.name || null);
    }
    const { name, originalFileName } = item.media.untrusted;
    return name || originalFileName || null;
  });

  protected readonly altText = computed(() => (this.hasCustomName() ? (this.displayName() ?? 'Citation image') : 'Citation image'));

  /** The name of the repository copy the current stored image came from, or null when unset. */
  protected readonly copyName = computed(() => {
    const stored = this.currentStored();
    if (!stored?.citationHoldingId) {
      return null;
    }
    return this.copies().find((copy) => copy.id === stored.citationHoldingId)?.name ?? null;
  });

  protected readonly fitScale = computed(() =>
    rotationFitScale(this.frameSize(), this.renderedSize(), this.dimensions(), this.rotation()),
  );

  protected readonly transform = computed(() => {
    const effective = this.scale() * this.fitScale();
    const base = `translate(${this.x()}px, ${this.y()}px) scale(${effective})`;
    const deg = this.rotation();
    return deg === 0 ? base : `${base} rotate(${deg}deg)`;
  });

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

  constructor() {
    let observer: ResizeObserver | null = null;
    this.destroyed.onDestroy(() => observer?.disconnect());

    // Keep index inside bounds when images are removed.
    effect(() => {
      const count = this.items().length;
      untracked(() => {
        if (count > 0 && this.index() >= count) {
          this.index.set(count - 1);
        } else if (count === 0 && this.index() !== 0) {
          this.index.set(0);
        }
      });
    });

    // Every external switch to a different image (removal or route reuse) resets view transform and stale dimensions.
    effect(() => {
      const currentSrc = this.src();
      untracked(() => {
        if (this.shownSrc !== undefined && currentSrc !== this.shownSrc) {
          this.reset();
          this.dimensions.set(null);
          this.renderedSize.set(null);
        }
        this.shownSrc = currentSrc;
      });
    });

    // Keep frame and image layout dimensions up to date when the split pane resizes so 90°/270° rotation stays fitted.
    effect(() => {
      const frame = this.frameEl()?.nativeElement;
      observer?.disconnect();
      observer = null;
      if (!frame) {
        return;
      }
      this.measure();
      if (typeof ResizeObserver !== 'undefined') {
        observer = new ResizeObserver(() => this.measure());
        observer.observe(frame);
      }
    });
  }

  private measure(): void {
    const frame = this.frameEl()?.nativeElement;
    if (frame && frame.clientWidth > 0 && frame.clientHeight > 0) {
      this.frameSize.set({ width: frame.clientWidth, height: frame.clientHeight });
    }
    const img = this.imageEl()?.nativeElement;
    if (img && img.clientWidth > 0 && img.clientHeight > 0) {
      this.renderedSize.set({ width: img.clientWidth, height: img.clientHeight });
    }
  }

  /** Moves to the last image in the list, e.g. right after uploading or staging a new image. */
  selectLast(): void {
    const last = this.items().length - 1;
    if (last >= 0 && last !== this.activeIndex()) {
      this.select(last);
    }
  }

  protected thumbSrc(item: ViewerItem): string {
    if (item.kind === 'pending') {
      return item.url;
    }
    return this.failedThumbnails().includes(item.id) ? mediaUrl(item.id) : thumbnailUrl(item.id);
  }

  protected onThumbError(item: ViewerItem): void {
    if (item.kind === 'stored' && !this.failedThumbnails().includes(item.id)) {
      this.failedThumbnails.update((ids) => [...ids, item.id]);
    }
  }

  protected onImageLoad(event: Event): void {
    const img = event.target as HTMLImageElement | null;
    if (img && img.naturalWidth > 0 && img.naturalHeight > 0) {
      this.dimensions.set({ width: img.naturalWidth, height: img.naturalHeight });
    }
    this.measure();
  }

  protected downloadName(stored: MediaView): string {
    return stored.untrusted.name ?? stored.untrusted.originalFileName ?? '';
  }

  protected download(stored: MediaView): void {
    downloadFile(mediaUrl(stored.mediaId), this.downloadName(stored));
  }

  protected openInNewTab(stored: MediaView): void {
    window.open(mediaUrl(stored.mediaId), '_blank', 'noopener');
  }

  protected requestEdit(): void {
    const target = this.actionTarget();
    if (target) {
      this.editRequested.emit(target);
    }
  }

  protected requestRemove(): void {
    const target = this.actionTarget();
    if (target) {
      this.removeRequested.emit(target);
    }
  }

  private actionTarget(): ImageActionTarget | null {
    const item = this.current();
    if (!item) {
      return null;
    }
    return item.kind === 'stored'
      ? { kind: 'stored', media: item.media, dimensions: this.dimensions() }
      : { kind: 'pending', pending: item.pending, dimensions: this.dimensions() };
  }

  protected select(next: number): void {
    if (next >= 0 && next < this.items().length && next !== this.activeIndex()) {
      this.index.set(next);
      this.shownSrc = this.src();
      this.reset();
      this.dimensions.set(null);
      this.renderedSize.set(null);
    }
  }

  protected step(by: number): void {
    this.select(this.activeIndex() + by);
  }

  protected zoom(factor: number): void {
    this.scale.update((s) => clampScale(s * factor));
  }

  protected rotate(): void {
    this.measure();
    this.rotation.update((deg) => (deg + 90) % 360);
  }

  protected reset(): void {
    this.scale.set(1);
    this.rotation.set(0);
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
