import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { ImageViewer } from './image-viewer';
import { Keyboard } from '../core/keyboard';
import { MediaView } from '../core/models';

function media(id: string, name: string | null = null, citationHoldingId = 'h1', originalFileName: string | null = null): MediaView {
  return { mediaId: id, citationId: 'cit1', citationHoldingId, sourceId: null, holdingIds: [], contentType: 'image/png', byteSize: 10, sha256: 'x', untrusted: { name, originalFileName, notes: null } };
}

@Component({
  imports: [ImageViewer],
  template: '<app-image-viewer [media]="media" [copies]="copies" (copyChosen)="chosen.push($event)" />',
})
class Host {
  media: MediaView[] = [];
  copies: { id: string; name: string }[] = [];
  chosen: { mediaId: string; citationHoldingId: string | null }[] = [];
}

describe('ImageViewer', () => {
  async function render(items: MediaView[], copies: { id: string; name: string }[] = []) {
    const fixture = TestBed.createComponent(Host);
    fixture.componentInstance.media = items;
    fixture.componentInstance.copies = copies;
    await fixture.whenStable();
    const el = fixture.nativeElement as HTMLElement;
    const settle = async () => {
      await fixture.whenStable();
      fixture.detectChanges();
    };
    const button = (label: string) =>
      Array.from(el.querySelectorAll('button')).find(
        (b) => (b.getAttribute('aria-label') ?? b.textContent!.trim()) === label,
      ) as HTMLButtonElement;
    const click = async (label: string) => {
      button(label).click();
      await settle();
    };
    const img = () => el.querySelector('img') as HTMLImageElement | null;
    const transform = () => img()!.style.transform;
    fixture.detectChanges();
    return { fixture, el, button, click, img, transform, settle };
  }

  it('shows the first image and steps to the next', async () => {
    const v = await render([media('m1', 'Page <b>one</b>'), media('m2')]);
    expect(v.img()!.getAttribute('src')).toBe('/api/media/m1');
    expect(v.el.textContent).toContain('1 of 2');
    expect(v.el.textContent).toContain('Page <b>one</b>');
    expect(v.el.querySelector('figcaption b')).toBeNull();
    expect(v.button('Previous').disabled).toBe(true);
    await v.click('Next');
    expect(v.img()!.getAttribute('src')).toBe('/api/media/m2');
    expect(v.el.textContent).toContain('2 of 2');
    expect(v.button('Next').disabled).toBe(true);
    expect(v.button('Previous').disabled).toBe(false);
  });

  it('shows no caption for an image still named by the file it came as', async () => {
    const v = await render([media('m1', 'page.png', 'h1', 'page.png')]);
    expect(v.el.querySelector('figcaption')).toBeNull();
    expect(v.img()!.getAttribute('alt')).toBe('Citation image');
  });

  it('shows the copy each image was taken from in a From choice and reports a change', async () => {
    const onCopy = (id: string, holding: string | null): MediaView => ({ ...media(id), citationHoldingId: holding });
    const v = await render([onCopy('m1', 'h1'), onCopy('m2', null)], [
      { id: 'h1', name: 'FamilySearch' },
      { id: 'h2', name: 'Parish B' },
    ]);
    const select = () => v.el.querySelector<HTMLSelectElement>('[data-image-copy] select')!;
    const shown = () => select().selectedOptions[0].textContent!.trim();
    expect(v.el.textContent).toContain('From');
    expect(shown()).toBe('FamilySearch');
    await v.click('Next');
    expect(shown()).toBe('Not said');
    select().value = 'h2';
    select().dispatchEvent(new Event('change'));
    expect(v.fixture.componentInstance.chosen).toEqual([{ mediaId: 'm2', citationHoldingId: 'h2' }]);
  });

  it('offers no From choice without copies', async () => {
    const v = await render([media('m1')]);
    expect(v.el.querySelector('[data-image-copy] select')).toBeNull();
  });

  it('draws its controls as SpartanNG buttons', async () => {
    const v = await render([media('m1'), media('m2')]);
    for (const label of ['Previous', 'Next', 'Zoom in', 'Zoom out', 'Fit']) {
      expect(v.button(label).hasAttribute('hlmBtn')).toBe(true);
    }
  });

  it('offers no stepping with one image', async () => {
    const v = await render([media('m1')]);
    expect(v.button('Next')).toBeUndefined();
    expect(v.button('Previous')).toBeUndefined();
  });

  it('zooms in steps, stops at the limits and resets', async () => {
    const v = await render([media('m1')]);
    await v.click('Zoom in');
    await v.click('Zoom in');
    expect(v.transform()).toContain('scale(1.5625)');
    await v.click('Fit');
    expect(v.transform()).toContain('scale(1)');
    for (let i = 0; i < 20; i++) {
      await v.click('Zoom out');
    }
    expect(v.transform()).toContain('scale(0.25)');
    for (let i = 0; i < 20; i++) {
      await v.click('Zoom in');
    }
    expect(v.transform()).toContain('scale(8)');
  });

  it('zooms with the wheel only while Ctrl or Command is held, and otherwise says how', async () => {
    const v = await render([media('m1')]);
    vi.useFakeTimers();
    try {
      const frame = v.img()!.parentElement!;
      const wheel = (init: WheelEventInit) => {
        const event = new WheelEvent('wheel', { cancelable: true, bubbles: true, ...init });
        frame.dispatchEvent(event);
        return event;
      };
      const scaleNow = () => Number(/scale\(([^)]+)\)/.exec(v.transform())![1]);
      const plain = wheel({ deltaY: -100 });
      v.fixture.detectChanges();
      expect(v.transform()).toContain('scale(1)');
      expect(plain.defaultPrevented).toBe(false);
      expect(v.el.querySelector('[role="status"]')?.textContent).toContain(`Hold ${TestBed.inject(Keyboard).modifier} and scroll to zoom`);
      const ctrl = wheel({ deltaY: -10, ctrlKey: true });
      v.fixture.detectChanges();
      expect(scaleNow()).toBeCloseTo(Math.exp(0.1), 3);
      expect(ctrl.defaultPrevented).toBe(true);
      wheel({ deltaY: 10, metaKey: true });
      v.fixture.detectChanges();
      expect(scaleNow()).toBeCloseTo(1, 3);
      vi.advanceTimersByTime(1500);
      v.fixture.detectChanges();
      expect(v.el.querySelector('[role="status"]')).toBeNull();
    } finally {
      vi.useRealTimers();
    }
  });

  it("zooms with Safari's pinch gesture and keeps the page from zooming", async () => {
    const v = await render([media('m1')]);
    const frame = v.img()!.parentElement!;
    const gesture = (type: string, scale: number) => {
      const event = new UIEvent(type, { cancelable: true, bubbles: true });
      Object.defineProperty(event, 'scale', { value: scale });
      frame.dispatchEvent(event);
      return event;
    };
    expect(gesture('gesturestart', 1).defaultPrevented).toBe(true);
    expect(gesture('gesturechange', 2).defaultPrevented).toBe(true);
    await v.settle();
    expect(v.el.textContent).toContain('200%');
    // Safari may also send the pinch as Ctrl-held wheel events, which must not zoom a second time.
    frame.dispatchEvent(new WheelEvent('wheel', { deltaY: -100, ctrlKey: true, cancelable: true, bubbles: true }));
    gesture('gesturechange', 3);
    gesture('gestureend', 3);
    await v.settle();
    expect(v.el.textContent).toContain('300%');
    gesture('gesturestart', 1);
    gesture('gesturechange', 0.5);
    await v.settle();
    expect(v.el.textContent).toContain('150%');
  });

  it('fills the height its column leaves it from the wide layout', async () => {
    const v = await render([media('m1'), media('m2')]);
    const host = v.el.querySelector('app-image-viewer')!;
    const frame = v.img()!.parentElement!;
    expect(host.classList).toContain('lg:flex-1');
    expect(frame.classList).toContain('lg:flex-1');
    expect(frame.classList).toContain('h-[40vh]');
    expect([...frame.classList].some((c) => c.includes('100vh'))).toBe(false);
  });

  it('leaves a one-finger drag to the page until the image is zoomed, and pinches with two', async () => {
    const v = await render([media('m1')]);
    const frame = v.img()!.parentElement!;
    const pointer = (type: string, id: number, x: number, y: number) => {
      const event = new MouseEvent(type, { clientX: x, clientY: y, bubbles: true });
      Object.defineProperty(event, 'pointerId', { value: id });
      Object.defineProperty(event, 'pointerType', { value: 'touch' });
      frame.dispatchEvent(event);
    };
    pointer('pointerdown', 1, 100, 100);
    pointer('pointermove', 1, 130, 100);
    pointer('pointerup', 1, 130, 100);
    await v.settle();
    expect(v.transform()).toMatch(/translate\(0px(, 0px)?\)/);
    expect(frame.classList).toContain('touch-pan-y');
    pointer('pointerdown', 1, 100, 100);
    pointer('pointerdown', 2, 200, 100);
    pointer('pointermove', 2, 300, 100);
    await v.settle();
    expect(v.transform()).toContain('scale(2)');
    pointer('pointerup', 1, 100, 100);
    pointer('pointerup', 2, 300, 100);
    await v.settle();
    expect(frame.classList).toContain('touch-none');
    pointer('pointerdown', 1, 100, 100);
    pointer('pointermove', 1, 130, 100);
    pointer('pointerup', 1, 130, 100);
    await v.settle();
    expect(v.transform()).toContain('translate(30px');
  });

  it('zooms from the toolbar and from the keyboard and shows the zoom as a percentage', async () => {
    const v = await render([media('m1')]);
    const percent = () => v.el.textContent;
    await v.click('Zoom in');
    expect(percent()).toContain('125%');
    await v.click('Zoom out');
    await v.click('Zoom out');
    expect(percent()).toContain('80%');
    await v.click('Fit');
    expect(percent()).toContain('100%');
    const frame = v.el.querySelector('[aria-label="Citation image"]') as HTMLElement;
    expect(frame.getAttribute('tabindex')).toBe('0');
    const press = async (key: string) => {
      frame.dispatchEvent(new KeyboardEvent('keydown', { key, bubbles: true, cancelable: true }));
      await v.settle();
    };
    await press('+');
    expect(percent()).toContain('125%');
    await press('=');
    expect(percent()).toContain('156%');
    await press('-');
    expect(percent()).toContain('125%');
    await press('0');
    expect(percent()).toContain('100%');
  });

  it('zooms a mouse wheel notch with Ctrl by no more than a toolbar step', async () => {
    const v = await render([media('m1')]);
    const frame = v.img()!.parentElement!;
    frame.dispatchEvent(new WheelEvent('wheel', { deltaY: -100, ctrlKey: true, cancelable: true, bubbles: true }));
    await v.settle();
    expect(v.el.textContent).toContain('125%');
    frame.dispatchEvent(new WheelEvent('wheel', { deltaY: 100, ctrlKey: true, cancelable: true, bubbles: true }));
    frame.dispatchEvent(new WheelEvent('wheel', { deltaY: 100, ctrlKey: true, cancelable: true, bubbles: true }));
    await v.settle();
    expect(v.el.textContent).toContain('80%');
  });

  it("leaves the browser's own zoom keys alone", async () => {
    const v = await render([media('m1')]);
    const frame = v.el.querySelector('[aria-label="Citation image"]') as HTMLElement;
    for (const init of [{ key: '+', ctrlKey: true }, { key: '-', metaKey: true }, { key: '0', ctrlKey: true }, { key: '=', altKey: true }]) {
      const event = new KeyboardEvent('keydown', { ...init, bubbles: true, cancelable: true });
      frame.dispatchEvent(event);
      expect(event.defaultPrevented).toBe(false);
    }
    await v.settle();
    expect(v.el.textContent).toContain('100%');
  });

  it('pans by the distance dragged', async () => {
    const v = await render([media('m1')]);
    const frame = v.img()!.parentElement!;
    const pointer = (type: string, x: number, y: number) =>
      frame.dispatchEvent(new MouseEvent(type, { clientX: x, clientY: y, bubbles: true }));
    pointer('pointerdown', 10, 10);
    pointer('pointermove', 40, 25);
    pointer('pointerup', 40, 25);
    await v.settle();
    expect(v.transform()).toContain('translate(30px, 15px)');
  });

  it('resets zoom when the image changes', async () => {
    const v = await render([media('m1'), media('m2')]);
    await v.click('Zoom in');
    expect(v.transform()).toContain('scale(1.25)');
    await v.click('Next');
    expect(v.transform()).toContain('scale(1)');
  });

  it('shows a thumbnail strip for multiple images and jumps to the clicked one', async () => {
    const v = await render([media('m1'), media('m2'), media('m3')]);
    const strip = v.el.querySelector('ul[data-image-strip]')!;
    const thumbs = Array.from(strip.querySelectorAll<HTMLButtonElement>('li > button'));
    expect(thumbs.length).toBe(3);
    expect(thumbs[0].getAttribute('role')).toBeNull();
    expect(thumbs[0].getAttribute('aria-current')).toBe('true');
    await v.click('Zoom in');
    expect(v.transform()).toContain('scale(1.25)');
    thumbs[2].click();
    await v.settle();
    expect(v.img()!.getAttribute('src')).toBe('/api/media/m3');
    expect(v.el.textContent).toContain('3 of 3');
    expect(v.transform()).toContain('scale(1)');
    expect(thumbs[2].getAttribute('aria-current')).toBe('true');
  });

  it('says when there are no images', async () => {
    const v = await render([]);
    expect(v.el.textContent).toContain('No images attached.');
    expect(v.img()).toBeNull();
  });
});
