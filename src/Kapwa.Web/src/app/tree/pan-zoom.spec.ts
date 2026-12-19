import { Component, signal, viewChild } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { afterEach, vi } from 'vitest';
import { PanZoom, PanZoomContent, maxZoom, minZoom } from './pan-zoom';

@Component({
  imports: [PanZoom, PanZoomContent],
  template: `
    <div class="viewport" appPanZoom [insetTop]="inset()" [insetBottom]="insetBottom()" tabindex="0">
      <div class="content" appPanZoomContent [width]="2000" [height]="1000">
        <button type="button">A box</button>
      </div>
    </div>
  `,
})
class Host {
  readonly panZoom = viewChild.required(PanZoom);
  readonly inset = signal(0);
  readonly insetBottom = signal(0);
}

/** Gives an element the scroll state and size jsdom has no layout for, rounding the scroll position as browsers do. */
function giveLayout(el: HTMLElement): void {
  let left = 0;
  let top = 0;
  Object.defineProperties(el, {
    clientWidth: { value: 800, configurable: true },
    clientHeight: { value: 400, configurable: true },
    scrollLeft: { get: () => left, set: (v: number) => (left = Math.max(0, Math.round(v))), configurable: true },
    scrollTop: { get: () => top, set: (v: number) => (top = Math.max(0, Math.round(v))), configurable: true },
  });
}

function pointer(type: string, target: Element, x: number, y: number): void {
  const event = new MouseEvent(type, { bubbles: true, clientX: x, clientY: y, button: 0 });
  Object.assign(event, { pointerId: 1, pointerType: 'mouse' });
  target.dispatchEvent(event);
}

describe('PanZoom', () => {
  function create() {
    const fixture = TestBed.createComponent(Host);
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    const viewport = el.querySelector<HTMLElement>('.viewport')!;
    const content = el.querySelector<HTMLElement>('.content')!;
    const spacer = content.parentElement!;
    giveLayout(viewport);
    return { fixture, viewport, spacer, content, panZoom: fixture.componentInstance.panZoom() };
  }

  it('sizes the content and zooms it in steps, within the bounds', () => {
    const { fixture, content, panZoom } = create();
    expect(content.style.width).toBe('2000px');
    expect(content.style.height).toBe('1000px');
    expect(panZoom.zoom()).toBe(1);

    panZoom.zoomIn();
    fixture.detectChanges();
    expect(panZoom.zoom()).toBeCloseTo(1.2);
    expect(content.style.transform).toBe(`scale(${panZoom.zoom()})`);

    for (let i = 0; i < 20; i++) {
      panZoom.zoomIn();
    }
    expect(panZoom.zoom()).toBe(maxZoom);
    for (let i = 0; i < 40; i++) {
      panZoom.zoomOut();
    }
    expect(panZoom.zoom()).toBe(minZoom);
  });

  it('keeps the point under the anchor in place, fits the content, and centres on a point', () => {
    const { viewport, panZoom } = create();
    // The 600 of padding, three quarters of 800, puts the content 200 past the centre.
    panZoom.centreOn({ x: 300, y: 0 });
    expect(viewport.scrollLeft).toBe(500);
    panZoom.zoomTo(1.5, { x: 200, y: 0 });
    // The content point under x = 200 was 100; at 1.5 it is at 150, so the view scrolls to 150 - 200 + 600.
    expect(viewport.scrollLeft).toBe(550);

    panZoom.fit();
    expect(panZoom.zoom()).toBeCloseTo(0.38);
    panZoom.zoomTo(1);
    panZoom.centreOn({ x: 1000, y: 500 });
    expect(viewport.scrollLeft).toBe(1200);
    expect(viewport.scrollTop).toBe(600);
  });

  it('pads the content by three quarters of the uncovered part on every side, below what covers its top, and keeps the view when that changes', () => {
    const { fixture, viewport, spacer, content, panZoom } = create();
    panZoom.centreOn({ x: 1000, y: 500 });
    // Scrolled to the start, the content's left edge is at 600: a quarter of the way in from the right.
    expect(spacer.parentElement).toBe(viewport);
    expect(spacer.style.padding).toBe('300px 600px');
    // The spacer isn't zoomed, so zooming leaves its padding as it is; the content's margins give it its scaled size.
    panZoom.zoomTo(1.5);
    expect(spacer.style.padding).toBe('300px 600px');
    expect(content.style.transform).toBe('scale(1.5)');
    expect(content.style.transformOrigin).toMatch(/^0(px)? 0(px)?$/);
    expect(content.style.marginRight).toBe('1000px');
    expect(content.style.marginBottom).toBe('500px');
    panZoom.zoomTo(0.5);
    expect(content.style.marginRight).toBe('-1000px');
    expect(content.style.marginBottom).toBe('-500px');
    panZoom.zoomTo(1);

    fixture.componentInstance.inset.set(100);
    fixture.detectChanges();
    // 400 high less the 100 covered leaves 300: 225 of padding below, and the inset and 225 above.
    expect(spacer.style.padding).toBe('325px 600px 225px');
    // The centre is now at 250 and the content starts at 325, so the view scrolls to 500 + 75 to keep y = 500 there.
    expect(viewport.scrollTop).toBe(575);

    // Zooming without a pointer keeps that centre.
    panZoom.zoomTo(1.5);
    expect(viewport.scrollTop).toBe(825);
  });

  it('keeps the content clear of what covers the bottom of the viewport as it does the top', () => {
    const { fixture, viewport, spacer, panZoom } = create();
    panZoom.centreOn({ x: 1000, y: 500 });
    fixture.componentInstance.inset.set(100);
    fixture.componentInstance.insetBottom.set(100);
    fixture.detectChanges();
    // 400 high less the 200 covered leaves 200: 150 of padding past each inset.
    expect(spacer.style.padding).toBe('250px 600px');
    // The centre is back at 200 and the content starts at 250, so the view scrolls to 500 + 50 to keep y = 500 there.
    expect(viewport.scrollTop).toBe(550);

    // Zooming without a pointer keeps the centre of the part between them: y = 500 is at 750, less the 200, past 250.
    panZoom.zoomTo(1.5);
    expect(viewport.scrollTop).toBe(800);
  });

  it('adds up moves of a fraction of a pixel rather than rounding each away', () => {
    const { fixture, viewport, panZoom } = create();
    panZoom.centreOn({ x: 1000, y: 500 });
    // 500 past the start, which is 100 further from the top than the centre: a quarter of the 400 high.
    expect(viewport.scrollTop).toBe(600);
    // Each pixel of inset takes a quarter of a pixel off that, which the browser would round away on its own.
    for (let inset = 1; inset <= 8; inset++) {
      fixture.componentInstance.inset.set(inset);
      fixture.detectChanges();
    }
    expect(viewport.scrollTop).toBe(598);
  });

  it('pans on a drag past the threshold over empty space, never from a button', () => {
    const { viewport, content } = create();
    viewport.scrollLeft = 500;
    viewport.scrollTop = 200;

    pointer('pointerdown', content, 300, 300);
    pointer('pointermove', content, 302, 301);
    expect(viewport.scrollLeft).toBe(500);
    pointer('pointermove', content, 250, 260);
    expect(viewport.scrollLeft).toBe(550);
    expect(viewport.scrollTop).toBe(240);
    pointer('pointerup', content, 250, 260);
    pointer('pointermove', content, 100, 100);
    expect(viewport.scrollLeft).toBe(550);

    pointer('pointerdown', content.querySelector('button')!, 300, 300);
    pointer('pointermove', content, 200, 200);
    expect(viewport.scrollLeft).toBe(550);
  });

  it('zooms with ctrl and the wheel, and with keys when the viewport has focus', () => {
    const { viewport, panZoom } = create();
    viewport.dispatchEvent(new WheelEvent('wheel', { deltaY: -50, ctrlKey: true, bubbles: true, cancelable: true }));
    expect(panZoom.zoom()).toBeGreaterThan(1);
    const zoomed = panZoom.zoom();
    viewport.dispatchEvent(new WheelEvent('wheel', { deltaY: -50, bubbles: true, cancelable: true }));
    expect(panZoom.zoom()).toBe(zoomed);

    viewport.dispatchEvent(new KeyboardEvent('keydown', { key: '-', bubbles: true }));
    expect(panZoom.zoom()).toBeLessThan(zoomed);
    viewport.dispatchEvent(new KeyboardEvent('keydown', { key: '0', bubbles: true }));
    expect(panZoom.zoom()).toBeCloseTo(0.38);
  });

  describe('touch', () => {
    function touching() {
      const made = create();
      const fire = (type: string, touches: { clientX: number; clientY: number; target: Element }[]) => {
        const event = new Event(type, { bubbles: true, cancelable: true });
        Object.defineProperty(event, 'touches', { value: touches });
        made.viewport.dispatchEvent(event);
        return event;
      };
      const touch = (type: string, ...at: [number, number][]) =>
        fire(type, at.map(([clientX, clientY]) => ({ clientX, clientY, target: made.viewport })));
      made.panZoom.placeAt({ x: 500, y: 300 }, { x: 400, y: 200 });
      return { ...made, fire, touch };
    }

    it('takes every touch from the browser, pans with one finger and leaves a tap alone', () => {
      const { viewport, panZoom, touch } = touching();
      expect(viewport.style.touchAction).toBe('none');

      // A touch that stays put is a tap: nothing moves and its click is the browser's to make.
      expect(touch('touchstart', [400, 200]).defaultPrevented).toBe(false);
      expect(touch('touchmove', [402, 201]).defaultPrevented).toBe(false);
      expect(panZoom.viewportPoint({ x: 500, y: 300 })).toEqual({ x: 400, y: 200 });

      // Past the threshold it is a pan from there on, and the content follows the finger.
      touch('touchmove', [410, 200]);
      expect(touch('touchmove', [460, 280]).defaultPrevented).toBe(true);
      expect(panZoom.viewportPoint({ x: 500, y: 300 })).toEqual({ x: 450, y: 280 });
      expect(panZoom.zoom()).toBe(1);
    });

    it('pinches with two fingers about the point between them, from the moment the second lands', () => {
      const { panZoom, touch } = touching();

      // Fingers 200 apart about (400, 200) spread to 240 apart about (450, 200): the content under them follows.
      touch('touchstart', [300, 200]);
      expect(touch('touchstart', [300, 200], [500, 200]).defaultPrevented).toBe(true);
      expect(touch('touchmove', [330, 200], [570, 200]).defaultPrevented).toBe(true);
      expect(panZoom.zoom()).toBeCloseTo(1.2);
      const at = panZoom.viewportPoint({ x: 500, y: 300 });
      expect(at.x).toBeCloseTo(450, 0);
      expect(at.y).toBeCloseTo(200, 0);

      touch('touchmove', [0, 200], [2000, 200]);
      expect(panZoom.zoom()).toBe(maxZoom);

      // Lifting a finger leaves the other panning, with no jump and no change of zoom.
      const before = panZoom.viewportPoint({ x: 500, y: 300 });
      touch('touchend', [0, 200]);
      touch('touchmove', [0, 300]);
      expect(panZoom.zoom()).toBe(maxZoom);
      const after = panZoom.viewportPoint({ x: 500, y: 300 });
      expect(after.x).toBeCloseTo(before.x, 0);
      expect(after.y).toBeCloseTo(before.y + 100, 0);

      // Letting go leaves the view where it is, however fast the finger was moving.
      const left = panZoom.viewportPoint({ x: 500, y: 300 });
      touch('touchend');
      expect(panZoom.viewportPoint({ x: 500, y: 300 })).toEqual(left);
    });

    it('ignores a finger outside the viewport', () => {
      const { viewport, panZoom, fire } = touching();
      const outside = { clientX: 100, clientY: 10, target: document.body };
      const inside = (clientX: number, clientY: number) => ({ clientX, clientY, target: viewport });

      expect(fire('touchstart', [outside, inside(300, 200)]).defaultPrevented).toBe(false);
      fire('touchmove', [outside, inside(300, 210)]);
      fire('touchmove', [outside, inside(300, 350)]);
      expect(panZoom.zoom()).toBe(1);
      expect(panZoom.viewportPoint({ x: 500, y: 300 })).toEqual({ x: 400, y: 340 });
    });

    it("zooms with Safari's trackpad pinch, and only takes it from the browser while fingers are down", () => {
      const { viewport, panZoom, touch } = touching();
      const gesture = (type: string, scale: number) => {
        const event = Object.assign(new Event(type, { bubbles: true, cancelable: true }), { scale, clientX: 400, clientY: 200 });
        viewport.dispatchEvent(event);
        return event;
      };

      expect(gesture('gesturestart', 1).defaultPrevented).toBe(true);
      gesture('gesturechange', 1.2);
      expect(panZoom.zoom()).toBeCloseTo(1.2);
      expect(panZoom.viewportPoint({ x: 500, y: 300 }).x).toBeCloseTo(400, 0);

      touch('touchstart', [300, 200], [500, 200]);
      expect(gesture('gesturechange', 0.5).defaultPrevented).toBe(true);
      expect(panZoom.zoom()).toBeCloseTo(1.2);
    });
  });

  describe('reveal', () => {
    afterEach(() => vi.unstubAllGlobals());

    /** Places the content's top left at the viewport's, so content points are viewport points. */
    function atOrigin() {
      const made = create();
      made.panZoom.placeAt({ x: 0, y: 0 }, { x: 0, y: 0 });
      return made;
    }

    it('scrolls just far enough to bring an area in with a margin, easing the scroll', () => {
      const { viewport, panZoom } = atOrigin();
      const scrollTo = vi.fn();
      viewport.scrollTo = scrollTo;
      panZoom.reveal({ x: 900, y: 100, width: 200, height: 100 }, { x: 700, y: 100, width: 100, height: 100 });
      expect(scrollTo).toHaveBeenCalledWith({ left: 600 + 1100 - 776, top: 300, behavior: 'smooth' });
      expect(panZoom.viewportPoint({ x: 0, y: 0 })).toEqual({ x: 0, y: 0 });
    });

    it('jumps when the user asks for reduced motion, and keeps the box to hold in view over the far end of the area', () => {
      vi.stubGlobal('matchMedia', (query: string) => ({ matches: query === '(prefers-reduced-motion: reduce)' }));
      const { viewport, panZoom } = atOrigin();
      viewport.scrollTo = vi.fn();
      panZoom.reveal({ x: 200, y: 100, width: 1200, height: 100 }, { x: 100, y: 100, width: 100, height: 100 });
      expect(viewport.scrollTo).not.toHaveBeenCalled();
      expect(panZoom.viewportPoint({ x: 100, y: 100 })).toEqual({ x: 24, y: 100 });
    });

    it('leaves the view alone when the area is already in it, even with the box to hold partly out of it', () => {
      const { viewport, panZoom } = atOrigin();
      viewport.scrollTo = vi.fn();
      panZoom.reveal({ x: 100, y: 100, width: 300, height: 200 }, { x: 100, y: 100, width: 100, height: 100 });
      panZoom.reveal({ x: 100, y: 100, width: 300, height: 200 }, { x: 10, y: 10, width: 100, height: 100 });
      expect(viewport.scrollTo).not.toHaveBeenCalled();
      expect(panZoom.viewportPoint({ x: 0, y: 0 })).toEqual({ x: 0, y: 0 });
    });

    it('moves no further when the box to hold is already out of view on the side the view moves away from', () => {
      const { viewport, panZoom } = atOrigin();
      viewport.scrollTo = vi.fn();
      panZoom.reveal({ x: 700, y: 100, width: 200, height: 100 }, { x: -300, y: 100, width: 100, height: 100 });
      expect(viewport.scrollTo).not.toHaveBeenCalled();
    });
  });
});
