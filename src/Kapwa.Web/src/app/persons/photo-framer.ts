import { Component, DestroyRef, computed, effect, inject, input, signal, untracked } from '@angular/core';
import { HlmAlertImports } from '@spartan-ng/helm/alert';
import { HlmFieldImports } from '@spartan-ng/helm/field';
import { HlmSkeletonImports } from '@spartan-ng/helm/skeleton';
import { HlmSliderImports } from '@spartan-ng/helm/slider';
import { PhotoFrameView } from '../core/models';
import { PixelFrame, fromFractions, initialFrame, minFrameSize, moveFrame, toFractions, zoomFrame } from './photo-frame';
import { LoadedImage, PhotoImaging } from './photo-imaging';

/** The framed photo: the cropped JPEG, and where the frame lay on the image as fractions of its size. */
export interface FramedPhoto {
  photo: Blob;
  frame: PhotoFrameView;
}

/**
 * Shows an image with a square frame drawn as a circle over it, which is moved by dragging and sized by a zoom
 * control. What is put inside the element goes under the framer.
 */
@Component({
  selector: 'app-photo-framer',
  imports: [HlmAlertImports, HlmFieldImports, HlmSkeletonImports, HlmSliderImports],
  host: { class: 'grid gap-3' },
  template: `
    @if (failed()) {
      <div hlmAlert variant="destructive"><p hlmAlertDescription>Could not load this image.</p></div>
    } @else if (loaded(); as image) {
      <div
        class="bg-muted relative mx-auto max-h-[50vh] w-full max-w-lg touch-none overflow-hidden select-none"
        [style.aspect-ratio]="image.width + ' / ' + image.height"
        [style.max-width.px]="maxStageWidth(image)"
        data-photo-stage
      >
        <img class="size-full" alt="" draggable="false" [src]="shownUrl()" />
        <div
          data-photo-frame
          class="absolute cursor-grab rounded-full border-2 border-white active:cursor-grabbing"
          style="box-shadow: 0 0 0 9999px rgb(0 0 0 / 0.55)"
          [style.left.%]="(frame().left / image.width) * 100"
          [style.top.%]="(frame().top / image.height) * 100"
          [style.width.%]="(frame().size / image.width) * 100"
          [style.height.%]="(frame().size / image.height) * 100"
          (pointerdown)="dragStart($event)"
          (pointermove)="dragMove($event, image)"
          (pointerup)="dragEnd($event)"
          (pointercancel)="dragEnd($event)"
        ></div>
      </div>
      <hlm-field orientation="horizontal">
        <span hlmFieldTitle aria-hidden="true">Zoom</span>
        <hlm-slider
          class="min-w-0 flex-1"
          aria-label="Zoom"
          [min]="0"
          [max]="1"
          [step]="0.001"
          [value]="[zoomLevel()]"
          [disabled]="!canZoom()"
          (valueChange)="zoomTo($event, image)"
        />
      </hlm-field>
    } @else {
      <div role="status" aria-label="Loading the image">
        <hlm-skeleton class="mx-auto h-48 w-full max-w-lg rounded-md" />
        <span class="sr-only">Loading the image…</span>
      </div>
    }
    <ng-content />
  `,
})
export class PhotoFramer {
  private readonly imaging = inject(PhotoImaging);

  /** What to frame: an address or an image held in the browser. */
  readonly source = input.required<Blob | string>();
  /** Where the frame starts, as fractions of the image; the largest centred square when null. */
  readonly start = input<PhotoFrameView | null>(null);

  protected readonly loaded = signal<LoadedImage | null>(null);
  protected readonly failed = signal(false);
  protected readonly frame = signal<PixelFrame>({ left: 0, top: 0, size: 0 });
  protected readonly shownUrl = signal<string | null>(null);
  /** The frame set when the image loaded, or null while none is loaded. */
  private readonly first = signal<PixelFrame | null>(null);

  /** Whether the frame is elsewhere than where it was when the image loaded, by more than a rounding error. */
  readonly moved = computed(() => {
    const first = this.first();
    const frame = this.frame();
    return (
      first !== null &&
      (['left', 'top', 'size'] as const).some((side) => Math.abs(frame[side] - first[side]) > 0.5)
    );
  });

  /** Whether an image is loaded and can be cropped. */
  readonly ready = computed(() => this.loaded() !== null);

  private objectUrl: string | null = null;
  private generation = 0;
  private dragOrigin: { x: number; y: number; frame: PixelFrame } | null = null;

  constructor() {
    effect(() => {
      const source = this.source();
      const start = this.start();
      untracked(() => void this.open(source, start));
    });
    inject(DestroyRef).onDestroy(() => {
      this.generation++;
      this.release();
    });
  }

  /** The cropped JPEG and the frame's fractions. */
  async result(): Promise<FramedPhoto> {
    const image = this.loaded();
    if (!image) {
      throw new Error('There is no image to frame.');
    }
    const frame = this.frame();
    const photo = await this.imaging.crop(image.bitmap, frame);
    return { photo, frame: toFractions(frame, image.width, image.height) };
  }

  private async open(source: Blob | string, start: PhotoFrameView | null): Promise<void> {
    const generation = ++this.generation;
    this.release();
    this.failed.set(false);
    if (typeof source === 'string') {
      this.shownUrl.set(source);
    } else {
      this.objectUrl = URL.createObjectURL(source);
      this.shownUrl.set(this.objectUrl);
    }
    try {
      const image = await this.imaging.load(source);
      if (generation !== this.generation) {
        image.bitmap.close();
        return;
      }
      const first = start ? fromFractions(start, image.width, image.height) : initialFrame(image.width, image.height);
      this.frame.set(first);
      this.first.set(first);
      this.loaded.set(image);
    } catch {
      if (generation === this.generation) {
        this.failed.set(true);
      }
    }
  }

  /** Closes the loaded image and the address made for a blob. */
  private release(): void {
    this.loaded()?.bitmap.close();
    this.loaded.set(null);
    this.first.set(null);
    if (this.objectUrl) {
      URL.revokeObjectURL(this.objectUrl);
      this.objectUrl = null;
    }
  }

  /** The widest the stage can be so its height stays within half the window: the image's width at 50vh. */
  protected maxStageWidth(image: LoadedImage): number {
    return Math.max(160, Math.floor((window.innerHeight * 0.5 * image.width) / image.height));
  }

  /** The zoom control's position, 0 for the whole shorter side and 1 for the smallest frame. */
  protected readonly zoomLevel = computed(() => {
    const image = this.loaded();
    if (!image || !this.canZoom()) {
      return 0;
    }
    const shorter = Math.min(image.width, image.height);
    return Math.min(1, Math.max(0, Math.log(this.frame().size / shorter) / Math.log(minFrameSize / shorter)));
  });

  protected readonly canZoom = computed(() => {
    const image = this.loaded();
    return image !== null && Math.min(image.width, image.height) > minFrameSize;
  });

  protected zoomTo(value: number[], image: LoadedImage): void {
    const level = value[0];
    const shorter = Math.min(image.width, image.height);
    const size = shorter * Math.pow(minFrameSize / shorter, level);
    const current = this.frame();
    this.frame.set(zoomFrame(current, image.width, image.height, size / current.size));
  }

  protected dragStart(event: PointerEvent): void {
    this.dragOrigin = { x: event.clientX, y: event.clientY, frame: this.frame() };
    try {
      (event.currentTarget as HTMLElement).setPointerCapture(event.pointerId);
    } catch {
      // Capture is only a convenience; dragging still works without it.
    }
  }

  protected dragMove(event: PointerEvent, image: LoadedImage): void {
    const origin = this.dragOrigin;
    const stage = (event.currentTarget as HTMLElement).parentElement;
    if (!origin || !stage || stage.clientWidth === 0) {
      return;
    }
    const pixelsPerPoint = image.width / stage.clientWidth;
    this.frame.set(
      moveFrame(origin.frame, image.width, image.height, (event.clientX - origin.x) * pixelsPerPoint, (event.clientY - origin.y) * pixelsPerPoint),
    );
  }

  protected dragEnd(event: PointerEvent): void {
    this.dragOrigin = null;
    try {
      (event.currentTarget as HTMLElement).releasePointerCapture(event.pointerId);
    } catch {
      // The capture may already be gone.
    }
  }
}
