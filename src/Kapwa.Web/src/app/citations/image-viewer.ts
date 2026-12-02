import { Component, computed, input, signal } from '@angular/core';
import { mediaUrl } from '../core/api.service';
import { MediaView } from '../core/models';

const zoomStep = 1.25;
const minScale = 0.25;
const maxScale = 8;

/** One image at a time from a citation's media, with zoom, pan and stepping. */
@Component({
  selector: 'app-image-viewer',
  template: `
    @if (media().length === 0) {
      <p class="muted">No images attached.</p>
    } @else {
      <div class="image-viewer">
        <div class="image-viewer-controls">
          @if (media().length > 1) {
            <button type="button" (click)="step(-1)" [disabled]="index() === 0">Previous</button>
            <span>{{ index() + 1 }} of {{ media().length }}</span>
            <button type="button" (click)="step(1)" [disabled]="index() === media().length - 1">Next</button>
          }
          <button type="button" (click)="zoom(zoomStep)">Zoom in</button>
          <button type="button" (click)="zoom(1 / zoomStep)">Zoom out</button>
          <button type="button" (click)="reset()">Reset</button>
        </div>
        @if (current(); as item) {
          <figure>
            <div
              class="image-viewer-frame"
              (wheel)="onWheel($event)"
              (pointerdown)="dragStart($event)"
              (pointermove)="dragMove($event)"
              (pointerup)="dragEnd()"
              (pointercancel)="dragEnd()"
            >
              <img
                [src]="src()"
                [alt]="item.untrusted.caption ?? 'Citation image'"
                [style.transform]="transform()"
                draggable="false"
              />
            </div>
            @if (item.untrusted.caption) {
              <figcaption>{{ item.untrusted.caption }}</figcaption>
            }
          </figure>
        }
      </div>
    }
  `,
})
export class ImageViewer {
  readonly treeId = input.required<string>();
  readonly media = input.required<MediaView[]>();

  protected readonly zoomStep = zoomStep;
  protected readonly index = signal(0);
  protected readonly scale = signal(1);
  protected readonly x = signal(0);
  protected readonly y = signal(0);
  protected readonly current = computed(() => this.media()[this.index()] ?? null);
  protected readonly src = computed(() => {
    const item = this.current();
    return item ? mediaUrl(this.treeId(), item.mediaId) : null;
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
