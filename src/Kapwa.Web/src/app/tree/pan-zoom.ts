import { Directive, ElementRef, contentChild, effect, inject, input, numberAttribute, signal } from '@angular/core';

export const minZoom = 0.3;
export const maxZoom = 1.5;
const zoomStep = 1.2;
/** How far the mouse moves before a press on empty space becomes a drag, so a plain click stays a click. */
const dragThreshold = 4;
/** What a drag never starts on, so its own clicks and text selection keep working. */
const interactive = 'a, button, input, select, textarea, label, [role="button"], [contenteditable]';

const clamp = (zoom: number) => Math.min(maxZoom, Math.max(minZoom, zoom));

/** The content a pan-zoom viewport scales: its natural size, in CSS pixels before zoom. */
@Directive({
  selector: '[appPanZoomContent]',
  host: { '[style.width.px]': 'width()', '[style.height.px]': 'height()', '[style.position]': '"relative"' },
})
export class PanZoomContent {
  readonly width = input.required<number>();
  readonly height = input.required<number>();
  readonly element: HTMLElement = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;
}

/**
 * A scrolling viewport that zooms its content with the CSS `zoom` property, so scrollbars, wheel and trackpad
 * scrolling, keyboard scrolling and bringing a focused element into view all stay the browser's own. A mouse drag on
 * empty space pans; Ctrl or ⌘ with the wheel, which is also a trackpad pinch, zooms about the pointer; and with the
 * viewport focused, + and − zoom and 0 fits. Touch scrolls natively.
 *
 * `insetTop` is the height of anything laid over the top of the viewport: the content can scroll out from under it,
 * and fitting, centring and zooming without a pointer go by the part below it. When it changes, the view keeps the
 * centre of that part where it was.
 */
@Directive({
  selector: '[appPanZoom]',
  exportAs: 'panZoom',
  host: {
    '[style.overflow]': '"auto"',
    '[class.cursor-grabbing]': 'dragging()',
    '(pointerdown)': 'press($event)',
    '(pointermove)': 'move($event)',
    '(pointerup)': 'release($event)',
    '(pointercancel)': 'release($event)',
    '(wheel)': 'wheel($event)',
    '(keydown)': 'key($event)',
  },
})
export class PanZoom {
  private readonly host: HTMLElement = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;
  private readonly content = contentChild.required(PanZoomContent);
  private readonly current = signal(1);
  /** The height, in CSS pixels, of what covers the top of the viewport. */
  readonly insetTop = input(0, { transform: numberAttribute });
  /** The inset the viewport's padding holds now, so a change can move the view by the difference. */
  private appliedInset = 0;
  private drag: { pointerId: number; x: number; y: number; left: number; top: number; moved: boolean } | null = null;

  /** The zoom now applied to the content. */
  readonly zoom = this.current.asReadonly();
  /** Whether a drag is panning the view. */
  readonly dragging = signal(false);

  constructor() {
    effect(() => {
      this.content().element.style.zoom = String(this.current());
    });
    effect(() => {
      const inset = this.insetTop();
      if (inset === this.appliedInset) {
        return;
      }
      // The uncovered part's centre moves down by half the change, and the content by all of it.
      const shift = (inset - this.appliedInset) / 2;
      this.appliedInset = inset;
      this.host.style.paddingTop = `${inset}px`;
      this.host.scrollTop += shift;
    });
  }

  zoomIn(): void {
    this.zoomTo(this.current() * zoomStep);
  }

  zoomOut(): void {
    this.zoomTo(this.current() / zoomStep);
  }

  /**
   * Zooms to `zoom`, within the bounds, keeping the content under `anchor` (a point in the viewport, from its top
   * left) where it is: the centre of the uncovered part when none is given.
   */
  zoomTo(zoom: number, anchor?: { x: number; y: number }): void {
    const before = this.current();
    const after = clamp(zoom);
    const inset = this.insetTop();
    const at = anchor ?? { x: this.host.clientWidth / 2, y: inset + this.visibleHeight() / 2 };
    // The content starts below the inset, which the viewport keeps as padding.
    const contentX = (this.host.scrollLeft + at.x) / before;
    const contentY = (this.host.scrollTop + at.y - inset) / before;
    this.current.set(after);
    // Applied now as well as by the effect, so the scroll below lands on the new size.
    this.content().element.style.zoom = String(after);
    this.host.scrollLeft = contentX * after - at.x;
    this.host.scrollTop = contentY * after - at.y + inset;
  }

  /** Zooms so the whole content fits the uncovered part of the viewport, and centres it there. */
  fit(): void {
    const { width, height } = this.size();
    const fitting = Math.min(this.host.clientWidth / width, this.visibleHeight() / height) * 0.95;
    this.zoomTo(Math.min(1, fitting));
    this.centreOn(width / 2, height / 2);
  }

  /** Scrolls so the content point (x, y), in CSS pixels before zoom, sits at the centre of the uncovered part. */
  centreOn(x: number, y: number): void {
    const zoom = this.current();
    this.host.scrollLeft = x * zoom - this.host.clientWidth / 2;
    // The point is at inset + y × zoom in the scrolled area, and the centre half the uncovered height below the inset.
    this.host.scrollTop = y * zoom - this.visibleHeight() / 2;
  }

  /** The height of the viewport below what covers its top. */
  private visibleHeight(): number {
    return Math.max(0, this.host.clientHeight - this.insetTop());
  }

  protected press(event: PointerEvent): void {
    if (event.pointerType === 'touch' || event.button !== 0 || (event.target as Element | null)?.closest?.(interactive)) {
      return;
    }
    this.drag = { pointerId: event.pointerId, x: event.clientX, y: event.clientY, left: this.host.scrollLeft, top: this.host.scrollTop, moved: false };
  }

  protected move(event: PointerEvent): void {
    const drag = this.drag;
    if (!drag || event.pointerId !== drag.pointerId) {
      return;
    }
    const dx = event.clientX - drag.x;
    const dy = event.clientY - drag.y;
    if (!drag.moved) {
      if (Math.hypot(dx, dy) < dragThreshold) {
        return;
      }
      drag.moved = true;
      this.dragging.set(true);
      this.host.setPointerCapture?.(event.pointerId);
    }
    event.preventDefault();
    this.host.scrollLeft = drag.left - dx;
    this.host.scrollTop = drag.top - dy;
  }

  protected release(event: PointerEvent): void {
    if (!this.drag || event.pointerId !== this.drag.pointerId) {
      return;
    }
    if (this.drag.moved && this.host.hasPointerCapture?.(event.pointerId)) {
      this.host.releasePointerCapture(event.pointerId);
    }
    this.drag = null;
    this.dragging.set(false);
  }

  protected wheel(event: WheelEvent): void {
    if (!event.ctrlKey && !event.metaKey) {
      return;
    }
    event.preventDefault();
    const box = this.host.getBoundingClientRect();
    // A mouse wheel's notch is about 100 and a pinch's events a few each, so each event moves at most one step.
    const delta = Math.max(-50, Math.min(50, event.deltaY));
    this.zoomTo(this.current() * Math.exp(-delta * 0.004), { x: event.clientX - box.left, y: event.clientY - box.top });
  }

  protected key(event: KeyboardEvent): void {
    if (event.target !== this.host || event.ctrlKey || event.metaKey || event.altKey) {
      return;
    }
    const actions: Record<string, () => void> = { '+': () => this.zoomIn(), '=': () => this.zoomIn(), '-': () => this.zoomOut(), '0': () => this.fit() };
    const action = actions[event.key];
    if (action) {
      event.preventDefault();
      action();
    }
  }

  private size(): { width: number; height: number } {
    const content = this.content();
    return { width: content.width(), height: content.height() };
  }
}
