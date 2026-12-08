import { Component, signal, viewChild } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { PanZoom, PanZoomContent, maxZoom, minZoom } from './pan-zoom';

@Component({
  imports: [PanZoom, PanZoomContent],
  template: `
    <div class="viewport" appPanZoom [insetTop]="inset()" tabindex="0">
      <div class="content" appPanZoomContent [width]="2000" [height]="1000">
        <button type="button">A box</button>
      </div>
    </div>
  `,
})
class Host {
  readonly panZoom = viewChild.required(PanZoom);
  readonly inset = signal(0);
}

/** Gives an element the scroll state and size jsdom has no layout for. */
function giveLayout(el: HTMLElement): void {
  let left = 0;
  let top = 0;
  Object.defineProperties(el, {
    clientWidth: { value: 800, configurable: true },
    clientHeight: { value: 400, configurable: true },
    scrollLeft: { get: () => left, set: (v: number) => (left = Math.max(0, v)), configurable: true },
    scrollTop: { get: () => top, set: (v: number) => (top = Math.max(0, v)), configurable: true },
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
    giveLayout(viewport);
    return { fixture, viewport, content, panZoom: fixture.componentInstance.panZoom() };
  }

  it('sizes the content and zooms it in steps, within the bounds', () => {
    const { fixture, content, panZoom } = create();
    expect(content.style.width).toBe('2000px');
    expect(content.style.height).toBe('1000px');
    expect(panZoom.zoom()).toBe(1);

    panZoom.zoomIn();
    fixture.detectChanges();
    expect(panZoom.zoom()).toBeCloseTo(1.2);
    expect(content.style.zoom).toBe(String(panZoom.zoom()));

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
    viewport.scrollLeft = 100;
    panZoom.zoomTo(1.5, { x: 200, y: 0 });
    // The content point under x = 200 was 300; at 1.5 it is at 450, so the view scrolls to 250.
    expect(viewport.scrollLeft).toBe(250);

    panZoom.fit();
    expect(panZoom.zoom()).toBeCloseTo(0.38);
    panZoom.zoomTo(1);
    panZoom.centreOn(1000, 500);
    expect(viewport.scrollLeft).toBe(600);
    expect(viewport.scrollTop).toBe(300);
  });

  it('leaves room for what covers its top, and centres in the part below it', () => {
    const { fixture, viewport, panZoom } = create();
    viewport.scrollTop = 200;
    fixture.componentInstance.inset.set(100);
    fixture.detectChanges();
    expect(viewport.style.paddingTop).toBe('100px');
    // The centre of the uncovered part moves down by 50 and the content by 100, so the view follows by 50.
    expect(viewport.scrollTop).toBe(250);

    // 400 high less the 100 covered leaves 300, so the centre is 150 below the inset.
    panZoom.centreOn(1000, 500);
    expect(viewport.scrollTop).toBe(350);
    // Zooming without a pointer keeps that centre: content y 500 lands at 100 + 750, scrolled up by 600 to 250.
    panZoom.zoomTo(1.5);
    expect(viewport.scrollTop).toBe(600);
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
});
