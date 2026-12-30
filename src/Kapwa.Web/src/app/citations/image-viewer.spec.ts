import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { ImageActionTarget, ImageViewer, PendingImage, rotationFitScale } from './image-viewer';
import { Keyboard } from '../core/keyboard';
import { MediaView } from '../core/models';
import { clearOverlays, openRowMenu } from '../testing/dialog';

function media(id: string, name: string | null = null, citationHoldingId: string | null = 'h1', originalFileName: string | null = null): MediaView {
  return {
    mediaId: id,
    citationId: 'cit1',
    citationHoldingId,
    sourceId: null,
    holdingIds: [],
    contentType: 'image/png',
    byteSize: 10,
    sha256: 'x',
    untrusted: { name, originalFileName, notes: null },
  };
}

function pending(id: string, fileName: string, name: string | null = null): PendingImage {
  return { id, file: new File(['x'], fileName, { type: 'image/png' }), url: `blob:${id}`, name };
}

@Component({
  imports: [ImageViewer],
  template: `
    <app-image-viewer
      [media]="media()"
      [pending]="pending"
      [copies]="copies"
      [canEdit]="canEdit"
      (editRequested)="edits.push($event)"
      (removeRequested)="removals.push($event)"
    />
  `,
})
class Host {
  media = signal<MediaView[]>([]);
  pending: PendingImage[] = [];
  copies: { id: string; name: string }[] = [];
  canEdit = true;
  edits: ImageActionTarget[] = [];
  removals: ImageActionTarget[] = [];
}

describe('ImageViewer', () => {
  afterEach(() => clearOverlays());

  async function render(
    items: MediaView[],
    options: { copies?: { id: string; name: string }[]; canEdit?: boolean; pending?: PendingImage[] } = {},
  ) {
    const fixture = TestBed.createComponent(Host);
    fixture.componentInstance.media.set(items);
    fixture.componentInstance.pending = options.pending ?? [];
    fixture.componentInstance.copies = options.copies ?? [];
    fixture.componentInstance.canEdit = options.canEdit ?? true;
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

  it('shows muted original file name for an unnamed image and keeps generic alt text', async () => {
    const v = await render([media('m1', 'page.png', 'h1', 'page.png')]);
    const caption = v.el.querySelector('[data-image-caption]')!;
    expect(caption.textContent!.trim()).toBe('page.png');
    expect(caption.querySelector('span')!.classList).toContain('text-muted-foreground');
    expect(v.img()!.getAttribute('alt')).toBe('Citation image');
  });

  it('shows the repository copy label in the current-image bar rather than a toolbar select', async () => {
    const v = await render([media('m1', 'Register page', 'h1', 'page.png'), media('m2', null, null)], {
      copies: [
        { id: 'h1', name: 'FamilySearch' },
        { id: 'h2', name: 'Parish B' },
      ],
    });
    expect(v.el.querySelector('[data-image-copy] select')).toBeNull();
    expect(v.el.querySelector('[data-image-copy-label]')!.textContent!.trim()).toBe('From FamilySearch');
    await v.click('Next');
    expect(v.el.querySelector('[data-image-copy-label]')).toBeNull();
  });

  it('opens edit details from the caption or actions menu, and remove from the actions menu', async () => {
    const v = await render([media('m1', 'Register page', 'h1', 'page.png')]);
    v.el.querySelector<HTMLButtonElement>('[data-image-caption]')!.click();
    expect(v.fixture.componentInstance.edits.length).toBe(1);
    expect(v.fixture.componentInstance.edits[0]).toMatchObject({ kind: 'stored', media: { mediaId: 'm1' } });

    const items = openRowMenu(v.el.querySelector('[data-image-bar]')!);
    expect(items.map((item) => item.textContent!.trim())).toEqual(['Edit details', 'Download', 'Open in new tab', 'Remove image']);
    items[0].click();
    expect(v.fixture.componentInstance.edits.length).toBe(2);

    const itemsAgain = openRowMenu(v.el.querySelector('[data-image-bar]')!);
    itemsAgain[3].click();
    expect(v.fixture.componentInstance.removals.length).toBe(1);
    expect(v.fixture.componentInstance.removals[0]).toMatchObject({ kind: 'stored', media: { mediaId: 'm1' } });
  });

  it('shows a read-only viewer the caption, copy label and Download link without edit actions', async () => {
    const v = await render([media('m1', 'Register page', 'h1', 'page.png')], {
      copies: [{ id: 'h1', name: 'FamilySearch' }],
      canEdit: false,
    });
    expect(v.el.querySelector('button[data-image-caption]')).toBeNull();
    expect(v.el.querySelector('[data-image-caption]')!.textContent!.trim()).toBe('Register page');
    expect(v.el.querySelector('[data-image-copy-label]')!.textContent!.trim()).toBe('From FamilySearch');
    expect(v.el.querySelector('button.row-menu')).toBeNull();
    const download = v.el.querySelector<HTMLAnchorElement>('[data-image-download]')!;
    expect(download.getAttribute('href')).toBe('/api/media/m1');
    expect(download.getAttribute('download')).toBe('Register page');
  });

  it('supports multiple staged pending images with badge, stepping, and pending actions', async () => {
    const v = await render([], {
      pending: [pending('p1', 'front.png', 'Front page'), pending('p2', 'back.png')],
    });
    const badge = v.el.querySelector('[data-pending-badge]')!;
    expect(badge.textContent!.trim()).toBe('Saves with citation');
    expect(badge.hasAttribute('hlmBadge')).toBe(true);
    expect(v.img()!.getAttribute('src')).toBe('blob:p1');
    expect(v.el.textContent).toContain('1 of 2');
    expect(v.el.querySelector('[data-image-caption]')!.textContent!.trim()).toBe('Front page');
    // Left caption container expands so negative-margin caption buttons do not truncate when no copy label sits beside them.
    expect(v.el.querySelector('[data-image-bar] > div:first-child')!.classList).toContain('flex-1');

    // Staged images are not uploaded yet, so Download and Open in new tab are omitted.
    const items = openRowMenu(v.el.querySelector('[data-image-bar]')!);
    expect(items.map((item) => item.textContent!.trim())).toEqual(['Edit details', 'Remove image']);

    await v.click('Next');
    expect(v.img()!.getAttribute('src')).toBe('blob:p2');
    expect(v.el.querySelector('[data-image-caption]')!.textContent!.trim()).toBe('back.png');
  });

  it('draws its controls as SpartanNG buttons', async () => {
    const v = await render([media('m1'), media('m2')]);
    for (const label of ['Previous', 'Next', 'Zoom in', 'Zoom out', 'Fit', 'Rotate']) {
      expect(v.button(label).hasAttribute('hlmBtn')).toBe(true);
    }
  });

  it('offers no stepping with one image', async () => {
    const v = await render([media('m1')]);
    expect(v.button('Next')).toBeUndefined();
    expect(v.button('Previous')).toBeUndefined();
  });

  it('rotates 90 degrees at a time and resets on Fit or image switch', async () => {
    const v = await render([media('m1'), media('m2')]);
    await v.click('Rotate');
    expect(v.transform()).toContain('rotate(90deg)');
    await v.click('Rotate');
    expect(v.transform()).toContain('rotate(180deg)');
    await v.click('Fit');
    expect(v.transform()).not.toContain('rotate(');
    await v.click('Rotate');
    expect(v.transform()).toContain('rotate(90deg)');
    await v.click('Next');
    expect(v.transform()).not.toContain('rotate(');
  });

  it('resets rotation, zoom and pan when the shown image is removed at index 0', async () => {
    const v = await render([media('m1'), media('m2')]);
    const frame = v.img()!.parentElement!;
    await v.click('Rotate');
    await v.click('Zoom in');
    frame.dispatchEvent(new MouseEvent('pointerdown', { clientX: 10, clientY: 10, bubbles: true }));
    frame.dispatchEvent(new MouseEvent('pointermove', { clientX: 40, clientY: 25, bubbles: true }));
    frame.dispatchEvent(new MouseEvent('pointerup', { clientX: 40, clientY: 25, bubbles: true }));
    await v.settle();
    expect(v.transform()).toContain('rotate(90deg)');
    expect(v.transform()).toContain('scale(1.25)');
    expect(v.transform()).toContain('translate(30px, 15px)');

    // Removing the first image keeps index at 0 while switching to m2; transform must reset.
    v.fixture.componentInstance.media.set([media('m2')]);
    await v.settle();
    expect(v.img()!.getAttribute('src')).toBe('/api/media/m2');
    expect(v.transform()).toMatch(/^translate\(0px(, 0px)?\) scale\(1\)$/);
  });

  it('scales a 90-degree rotated landscape image to fit inside its frame without clipping', async () => {
    expect(rotationFitScale({ width: 460, height: 220 }, { width: 340, height: 220 }, { width: 400, height: 260 }, 0)).toBe(1);
    expect(rotationFitScale({ width: 460, height: 220 }, { width: 340, height: 220 }, { width: 400, height: 260 }, 90)).toBeCloseTo(220 / 340, 4);
    expect(rotationFitScale({ width: 460, height: 220 }, { width: 120, height: 90 }, { width: 120, height: 90 }, 90)).toBe(1);

    const v = await render([media('m1')]);
    const frame = v.img()!.parentElement!;
    const img = v.img()!;
    Object.defineProperty(frame, 'clientWidth', { value: 460, configurable: true });
    Object.defineProperty(frame, 'clientHeight', { value: 220, configurable: true });
    Object.defineProperty(img, 'clientWidth', { value: 340, configurable: true });
    Object.defineProperty(img, 'clientHeight', { value: 220, configurable: true });
    Object.defineProperty(img, 'naturalWidth', { value: 400, configurable: true });
    Object.defineProperty(img, 'naturalHeight', { value: 260, configurable: true });
    img.dispatchEvent(new Event('load'));
    await v.click('Rotate');
    const match = /scale\(([^)]+)\)/.exec(v.transform())!;
    expect(Number(match[1])).toBeCloseTo(220 / 340, 4);
    expect(v.transform()).toContain('rotate(90deg)');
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

  it('shows a thumbnail strip using small thumbnails with fallback and jumps to the clicked one', async () => {
    const v = await render([media('m1'), media('m2'), media('m3')]);
    const strip = v.el.querySelector('ul[data-image-strip]')!;
    const thumbs = Array.from(strip.querySelectorAll<HTMLButtonElement>('li > button'));
    const thumbImgs = Array.from(strip.querySelectorAll<HTMLImageElement>('li > button > img'));
    expect(thumbs.length).toBe(3);
    expect(thumbImgs[0].getAttribute('src')).toBe('/api/media/m1/thumbnail/small');
    thumbImgs[0].dispatchEvent(new Event('error'));
    await v.settle();
    expect(thumbImgs[0].getAttribute('src')).toBe('/api/media/m1');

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
