import { Component, DestroyRef, Directive, ElementRef, contentChild, effect, inject, input, numberAttribute, signal, viewChild } from '@angular/core';

export const minZoom = 0.3;
export const maxZoom = 1.5;
const zoomStep = 1.2;
/** How far the mouse moves before a press on empty space becomes a drag, so a plain click stays a click. */
const dragThreshold = 4;
/** What a drag never starts on, so its own clicks and text selection keep working. */
const interactive = 'a, button, input, select, textarea, label, [role="button"], [contenteditable]';

/** How much room the view has past each edge of the content, as a share of the uncovered part's width or height. */
const slack = 0.75;

const clamp = (zoom: number) => Math.min(maxZoom, Math.max(minZoom, zoom));

/**
 * The content a pan-zoom viewport scales: its natural size, in CSS pixels before zoom. It is scaled from its top left
 * corner, and margins on its far sides make up the difference, so it takes up its scaled size in the layout.
 */
@Directive({
  selector: '[appPanZoomContent]',
  host: { '[style.width.px]': 'width()', '[style.height.px]': 'height()', '[style.position]': '"relative"' },
})
export class PanZoomContent {
  readonly width = input.required<number>();
  readonly height = input.required<number>();
  readonly element: HTMLElement = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;

  /** Draws the content at `zoom` times its natural size. */
  scale(zoom: number): void {
    const style = this.element.style;
    style.transformOrigin = '0 0';
    style.transform = `scale(${zoom})`;
    style.marginRight = `${this.width() * (zoom - 1)}px`;
    style.marginBottom = `${this.height() * (zoom - 1)}px`;
  }
}

export interface Point {
  x: number;
  y: number;
}

/** A rectangle of the content, in CSS pixels before zoom. */
export interface Area {
  x: number;
  y: number;
  width: number;
  height: number;
}

/** How far in from the uncovered part's edges `reveal` brings an area. */
const revealMargin = 24;

/** Where the content starts in the scrolled area, the room after it, and the uncovered part's centre in the viewport. */
interface Frame {
  start: Point;
  end: Point;
  centre: Point;
}

/**
 * A scrolling viewport that zooms its content by scaling it and giving it its scaled size in the layout, so
 * scrollbars, wheel and trackpad scrolling, keyboard scrolling and bringing a focused element into view all stay the
 * browser's own. The scale is a transform, not the CSS `zoom` property: `zoom` multiplies each font size, and a
 * browser that keeps text from getting smaller than a minimum size (Safari, at 9 pixels) then leaves it bigger than
 * the boxes zoomed around it. A mouse drag on
 * empty space pans; Ctrl or ⌘ with the wheel, which is also a trackpad pinch outside Safari, zooms about the pointer;
 * Safari's trackpad pinch, which comes as its own gesture events, does the same; and with the viewport focused, + and −
 * zoom and 0 fits.
 *
 * Every touch in the viewport is the viewport's own (`touch-action: none`), as on a map: the content stays under the
 * fingers, so one finger pans and two pinch about the point between them.
 * The browser never starts a gesture of its own there, so none of its gestures (scrolling, zooming the page, Safari's
 * pinch to its tab overview) can be under way when a second finger lands. A touch that doesn't move is still a tap.
 * Fingers that went down outside the viewport don't count.
 *
 * `insetTop` and `insetBottom` are the heights of anything laid over the top and the bottom of the viewport: the
 * content can scroll out from under them, and fitting, centring and zooming without a pointer go by the part between
 * them.
 *
 * The content sits in a spacer padded by three quarters of the uncovered part on every side, so the view can pan past
 * the content's edges until they are a quarter of the way in from the far side, and any point of it can sit at the
 * centre. The spacer isn't zoomed, so its padding is in plain pixels. A resize or a new inset keeps the view where it
 * was.
 */
@Component({
  selector: '[appPanZoom]',
  exportAs: 'panZoom',
  template: `<div #spacer style="display: inline-block; vertical-align: top"><ng-content /></div>`,
  host: {
    '[style.overflow]': '"auto"',
    '[style.touch-action]': '"none"',
    '[class.cursor-grabbing]': 'dragging()',
    '(pointerdown)': 'press($event)',
    '(pointermove)': 'move($event)',
    '(pointerup)': 'release($event)',
    '(pointercancel)': 'release($event)',
    '(touchstart)': 'touchChange($event)',
    '(touchmove)': 'touchMove($event)',
    '(touchend)': 'touchChange($event)',
    '(touchcancel)': 'touchChange($event)',
    '(gesturestart)': 'gesture($event)',
    '(gesturechange)': 'gesture($event)',
    '(wheel)': 'wheel($event)',
    '(keydown)': 'key($event)',
  },
})
export class PanZoom {
  private readonly host: HTMLElement = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;
  private readonly spacer = viewChild.required<ElementRef<HTMLElement>>('spacer');
  private readonly content = contentChild.required(PanZoomContent);
  private readonly current = signal(1);
  /** The height, in CSS pixels, of what covers the top of the viewport. */
  readonly insetTop = input(0, { transform: numberAttribute });
  /** The height, in CSS pixels, of what covers the bottom of the viewport. */
  readonly insetBottom = input(0, { transform: numberAttribute });
  /** How far the scroll position is past the centred content point times the zoom, as the spacer was last padded. */
  private appliedOffset: Point = { x: 0, y: 0 };
  /** The scroll position last set, before the browser rounded it. */
  private scrollSet: Point = { x: 0, y: 0 };
  private drag: { pointerId: number; x: number; y: number; left: number; top: number; moved: boolean } | null = null;
  /**
   * The touch under way, as it was when a finger last landed or lifted: the content point under the fingers' centre,
   * how far apart they were and the zoom then. `moved` is whether it has become a pan or a pinch, not a tap.
   */
  private touch: { content: Point; spread: number; zoom: number; at: Point; moved: boolean } | null = null;
  /** The zoom when Safari's trackpad pinch began. */
  private gestureZoom = 1;

  /** The zoom now applied to the content. */
  readonly zoom = this.current.asReadonly();
  /** Whether a drag is panning the view. */
  readonly dragging = signal(false);

  constructor() {
    effect(() => {
      this.content().scale(this.current());
    });
    effect(() => {
      this.insetTop();
      this.insetBottom();
      this.applyFrame();
    });
    if (typeof ResizeObserver !== 'undefined') {
      const observer = new ResizeObserver(() => this.applyFrame());
      observer.observe(this.host);
      inject(DestroyRef).onDestroy(() => observer.disconnect());
    }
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
  zoomTo(zoom: number, anchor?: Point): void {
    this.applyFrame();
    const at = anchor ?? this.frame().centre;
    this.zoomWith(zoom, this.contentPoint(at), at);
  }

  /** Zooms to `zoom`, within the bounds, and puts the content point `content` at `at` in the viewport. */
  private zoomWith(zoom: number, content: Point, at: Point): void {
    const after = clamp(zoom);
    this.current.set(after);
    // Applied now as well as by the effect, so the scroll below lands on the new size.
    this.content().scale(after);
    this.placeAt(content, at);
  }

  /** Zooms so the whole content fits the uncovered part of the viewport, and centres it there. */
  fit(): void {
    const { width, height } = this.size();
    const fitting = Math.min(this.host.clientWidth / width, this.visibleHeight() / height) * 0.95;
    this.zoomTo(Math.min(1, fitting));
    this.centreOn({ x: width / 2, y: height / 2 });
  }

  /** Scrolls so the content point `point`, in CSS pixels before zoom, sits at the centre of the uncovered part. */
  centreOn(point: Point): void {
    this.placeAt(point, this.frame().centre);
  }

  /** The content point, in CSS pixels before zoom, at `at` in the viewport now: the inverse of `viewportPoint`. */
  private contentPoint(at: Point): Point {
    const { start } = this.frame();
    const scroll = this.scroll();
    const zoom = this.current();
    return { x: (scroll.x + at.x - start.x) / zoom, y: (scroll.y + at.y - start.y) / zoom };
  }

  /** Where the content point `point`, in CSS pixels before zoom, is in the viewport now, from its top left. */
  viewportPoint(point: Point): Point {
    const { start } = this.frame();
    const scroll = this.scroll();
    const zoom = this.current();
    return { x: start.x + point.x * zoom - scroll.x, y: start.y + point.y * zoom - scroll.y };
  }

  /** Scrolls so the content point `point`, in CSS pixels before zoom, sits at `at` in the viewport. */
  placeAt(point: Point, at: Point): void {
    this.applyFrame();
    const { start } = this.frame();
    const zoom = this.current();
    this.scrollTo({ x: start.x + point.x * zoom - at.x, y: start.y + point.y * zoom - at.y });
  }

  /**
   * Scrolls the least distance that brings `area` into the uncovered part of the viewport, with a margin, without
   * taking `keep` further out of it than it is; where the area is too big to fit, its top left edges come into view. The scroll is eased,
   * so a pan or a scroll of the user's own stops it, unless they ask for reduced motion. Nothing moves when the area is
   * already in view.
   */
  reveal(area: Area, keep: Area): void {
    this.applyFrame();
    const viewport = { left: revealMargin, top: this.insetTop() + revealMargin, right: this.host.clientWidth - revealMargin, bottom: this.host.clientHeight - this.insetBottom() - revealMargin };
    const a = this.viewportArea(area);
    const k = this.viewportArea(keep);
    // How far to scroll along one axis: just enough to bring the area's far end in, never past its near end, and
    // never so far that `keep` goes further out of view than it already is.
    const along = (low: number, high: number, start: number, end: number, keepLow: number, keepHigh: number) => {
      const delta = low < start ? low - start : high > end ? Math.min(high - end, low - start) : 0;
      return delta > 0 ? Math.min(delta, Math.max(0, keepLow - start)) : Math.max(delta, Math.min(0, keepHigh - end));
    };
    const dx = along(a.left, a.right, viewport.left, viewport.right, k.left, k.right);
    const dy = along(a.top, a.bottom, viewport.top, viewport.bottom, k.top, k.bottom);
    if (Math.abs(dx) < 1 && Math.abs(dy) < 1) {
      return;
    }
    const scroll = this.scroll();
    const target = { x: scroll.x + dx, y: scroll.y + dy };
    const reduced = typeof matchMedia === 'function' && matchMedia('(prefers-reduced-motion: reduce)').matches;
    if (reduced || typeof this.host.scrollTo !== 'function') {
      this.scrollTo(target);
      return;
    }
    this.host.scrollTo({ left: target.x, top: target.y, behavior: 'smooth' });
    this.scrollSet = target;
  }

  /** Where `area` is in the viewport now, by its edges. */
  private viewportArea(area: Area): { left: number; top: number; right: number; bottom: number } {
    const from = this.viewportPoint({ x: area.x, y: area.y });
    const to = this.viewportPoint({ x: area.x + area.width, y: area.y + area.height });
    return { left: from.x, top: from.y, right: to.x, bottom: to.y };
  }

  /** The frame for the viewport's size and insets now: the slack of the uncovered part on each side, past each inset. */
  private frame(): Frame {
    const width = this.host.clientWidth;
    const height = this.visibleHeight();
    const inset = this.insetTop();
    const room = { x: width * slack, y: height * slack };
    return { start: { x: room.x, y: inset + room.y }, end: { x: room.x, y: this.insetBottom() + room.y }, centre: { x: width / 2, y: inset + height / 2 } };
  }

  /**
   * Pads the spacer to the frame now, and moves the scroll by however much that changes how far the content starts
   * past the centre, so the same content stays at the centre.
   */
  private applyFrame(): void {
    const { start, end, centre } = this.frame();
    this.spacer().nativeElement.style.padding = `${start.y}px ${end.x}px ${end.y}px ${start.x}px`;
    const offset = { x: start.x - centre.x, y: start.y - centre.y };
    if (offset.x !== this.appliedOffset.x || offset.y !== this.appliedOffset.y) {
      const scroll = this.scroll();
      this.scrollTo({ x: scroll.x + offset.x - this.appliedOffset.x, y: scroll.y + offset.y - this.appliedOffset.y });
    }
    this.appliedOffset = offset;
  }

  /**
   * The scroll position, as last set when the browser's is that rounded, so moves by fractions of a pixel, such as
   * each step of a resize, add up rather than each being rounded away.
   */
  private scroll(): Point {
    const { scrollLeft, scrollTop } = this.host;
    const set = this.scrollSet;
    return Math.abs(scrollLeft - set.x) < 1 && Math.abs(scrollTop - set.y) < 1 ? set : { x: scrollLeft, y: scrollTop };
  }

  private scrollTo(scroll: Point): void {
    this.host.scrollLeft = scroll.x;
    this.host.scrollTop = scroll.y;
    this.scrollSet = scroll;
  }

  /** The height of the viewport between what covers its top and its bottom. */
  private visibleHeight(): number {
    return Math.max(0, this.host.clientHeight - this.insetTop() - this.insetBottom());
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

  /**
   * Takes the touch as it now stands when a finger lands or lifts, so the content under the fingers left stays under
   * them. A second finger makes it a pinch, which is taken from the browser at once: Safari then leaves its own
   * pinch alone, and no tap follows.
   */
  protected touchChange(event: TouchEvent): void {
    const before = this.touch;
    this.touch = null;
    const fingers = this.fingers(event);
    if (!fingers) {
      return;
    }
    if (fingers.count > 1 && event.cancelable) {
      event.preventDefault();
    }
    this.applyFrame();
    this.touch = {
      content: this.contentPoint(fingers.at),
      spread: fingers.spread,
      zoom: this.current(),
      at: fingers.at,
      moved: fingers.count > 1 || !!before?.moved,
    };
  }

  protected touchMove(event: TouchEvent): void {
    const touch = this.touch;
    const fingers = this.fingers(event);
    if (!touch || !fingers) {
      return;
    }
    if (!touch.moved) {
      if (Math.hypot(fingers.at.x - touch.at.x, fingers.at.y - touch.at.y) < dragThreshold) {
        return;
      }
      // The pan starts from here, so the content doesn't jump by the distance that told it from a tap.
      touch.moved = true;
      touch.content = this.contentPoint(fingers.at);
    }
    if (event.cancelable) {
      event.preventDefault();
    }
    const zoom = touch.spread > 0 ? (touch.zoom * fingers.spread) / touch.spread : this.current();
    this.zoomWith(zoom, touch.content, fingers.at);
  }

  /**
   * The fingers down in the viewport: how many, the point at their centre there, and how far from it they are on
   * average, which is what a pinch changes. A finger that went down elsewhere on the page isn't one of them.
   */
  private fingers(event: TouchEvent): { count: number; at: Point; spread: number } | null {
    const down = Array.from(event.touches).filter((touch) => this.host.contains(touch.target as Node | null));
    if (down.length === 0) {
      return null;
    }
    const x = down.reduce((sum, touch) => sum + touch.clientX, 0) / down.length;
    const y = down.reduce((sum, touch) => sum + touch.clientY, 0) / down.length;
    const spread = down.reduce((sum, touch) => sum + Math.hypot(touch.clientX - x, touch.clientY - y), 0) / down.length;
    return { count: down.length, at: this.viewportPointOf(x, y), spread };
  }

  /**
   * Safari's own pinch events. On a trackpad they are the only sign of a pinch, so they zoom about the pointer. On a
   * touch screen they come as well as the touches, which already zoom, so there they are only taken from the browser.
   */
  protected gesture(event: Event & { scale?: number; clientX?: number; clientY?: number }): void {
    event.preventDefault();
    if (this.touch) {
      return;
    }
    if (event.type === 'gesturestart') {
      this.gestureZoom = this.current();
    } else if (event.scale) {
      this.zoomTo(this.gestureZoom * event.scale, this.viewportPointOf(event.clientX ?? 0, event.clientY ?? 0));
    }
  }

  /** Where a point of the window is in the viewport, from its top left. */
  private viewportPointOf(clientX: number, clientY: number): Point {
    const box = this.host.getBoundingClientRect();
    return { x: clientX - box.left, y: clientY - box.top };
  }

  protected wheel(event: WheelEvent): void {
    if (!event.ctrlKey && !event.metaKey) {
      return;
    }
    event.preventDefault();
    // A mouse wheel's notch is about 100 and a pinch's events a few each, so each event moves at most one step.
    const delta = Math.max(-50, Math.min(50, event.deltaY));
    this.zoomTo(this.current() * Math.exp(-delta * 0.004), this.viewportPointOf(event.clientX, event.clientY));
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
