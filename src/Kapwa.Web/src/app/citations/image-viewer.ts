import { HlmButton } from '@spartan-ng/helm/button';
import { Component, computed, input, signal } from '@angular/core';
import { mediaUrl } from '../core/api.service';
import { MediaView } from '../core/models';

const zoomStep = 1.25;
const minScale = 0.25;
const maxScale = 8;

/** One image at a time from a citation's media, with zoom, pan and stepping. */
@Component({
  selector: 'app-image-viewer',
  imports: [HlmButton],
  template: `
    @if (!hasImage()) {
      <p class="text-muted-foreground">No images attached.</p>
    } @else {
      <div>
        <div class="mb-2 flex flex-wrap items-center gap-2">
          @if (media().length > 1 && !localUrl()) {
            <button hlmBtn variant="outline" size="sm" type="button" (click)="step(-1)" [disabled]="index() === 0">Previous</button>
            <span class="text-sm text-muted-foreground">{{ index() + 1 }} of {{ media().length }}</span>
            <button hlmBtn variant="outline" size="sm" type="button" (click)="step(1)" [disabled]="index() === media().length - 1">Next</button>
          }
          <button hlmBtn variant="outline" size="sm" type="button" (click)="zoom(zoomStep)">Zoom in</button>
          <button hlmBtn variant="outline" size="sm" type="button" (click)="zoom(1 / zoomStep)">Zoom out</button>
          <button hlmBtn variant="outline" size="sm" type="button" (click)="reset()">Reset</button>
        </div>
        @if (hasImage()) {
          <figure class="m-0">
            <div
              class="flex h-[70vh] cursor-grab touch-none items-center justify-center overflow-hidden border border-border bg-muted"
              (wheel)="onWheel($event)"
              (pointerdown)="dragStart($event)"
              (pointermove)="dragMove($event)"
              (pointerup)="dragEnd()"
              (pointercancel)="dragEnd()"
            >
              <img
                class="max-h-full max-w-full origin-center select-none"
                [src]="src()"
                [alt]="current()?.untrusted?.caption ?? 'Citation image'"
                [style.transform]="transform()"
                draggable="false"
              />
            </div>
            @if (current()?.untrusted?.caption; as caption) {
              <figcaption class="mt-1 text-sm text-muted-foreground">{{ caption }}</figcaption>
            }
          </figure>
        }
      </div>
    }
  `,
})
export class ImageViewer {
  readonly media = input<MediaView[]>([]);
  /** An image held in the browser and not yet saved, shown in place of the stored ones. */
  readonly localUrl = input<string | null>(null);

  protected readonly zoomStep = zoomStep;
  protected readonly index = signal(0);
  protected readonly scale = signal(1);
  protected readonly x = signal(0);
  protected readonly y = signal(0);
  protected readonly current = computed(() => this.media()[this.index()] ?? null);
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

  private dragFrom: { x: number; y: number; originX: number; originY: number } | null = null;

  protected step(by: number): void {
    const next = this.index() + by;
    if (next >= 0 && next < this.media().length) {
      this.index.set(next);
      this.reset();
    }
  }

  protected zoom(factor: number): void {
    this.scale.update((s) => Math.min(maxScale, Math.max(minScale, s * factor)));
  }

  protected reset(): void {
    this.scale.set(1);
    this.x.set(0);
    this.y.set(0);
  }

  protected onWheel(event: WheelEvent): void {
    event.preventDefault();
    this.zoom(event.deltaY < 0 ? zoomStep : 1 / zoomStep);
  }

  protected dragStart(event: PointerEvent): void {
    this.dragFrom = { x: event.clientX, y: event.clientY, originX: this.x(), originY: this.y() };
    try {
      (event.currentTarget as HTMLElement).setPointerCapture(event.pointerId);
    } catch {
      // Capture is only a convenience; dragging still works without it.
    }
  }

  protected dragMove(event: PointerEvent): void {
    if (this.dragFrom) {
      this.x.set(this.dragFrom.originX + event.clientX - this.dragFrom.x);
      this.y.set(this.dragFrom.originY + event.clientY - this.dragFrom.y);
    }
  }

  protected dragEnd(): void {
    this.dragFrom = null;
  }
}
