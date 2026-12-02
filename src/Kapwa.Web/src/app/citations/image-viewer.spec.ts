import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { ImageViewer } from './image-viewer';
import { MediaView } from '../core/models';

function media(id: string, caption: string | null = null): MediaView {
  return { mediaId: id, citationId: 'cit1', contentType: 'image/png', byteSize: 10, sha256: 'x', untrusted: { caption } };
}

@Component({
  imports: [ImageViewer],
  template: '<app-image-viewer treeId="t1" [media]="media" />',
})
class Host {
  media: MediaView[] = [];
}

describe('ImageViewer', () => {
  async function render(items: MediaView[]) {
    const fixture = TestBed.createComponent(Host);
    fixture.componentInstance.media = items;
    await fixture.whenStable();
    const el = fixture.nativeElement as HTMLElement;
    const settle = async () => {
      await fixture.whenStable();
      fixture.detectChanges();
    };
    const button = (label: string) =>
      Array.from(el.querySelectorAll('button')).find((b) => b.textContent!.trim() === label) as HTMLButtonElement;
    const click = async (label: string) => {
      button(label).click();
      await settle();
    };
    const img = () => el.querySelector('img') as HTMLImageElement | null;
    const transform = () => img()!.style.transform;
    fixture.detectChanges();
    return { el, button, click, img, transform, settle };
  }

  it('shows the first image and steps to the next', async () => {
    const v = await render([media('m1', 'Page <b>one</b>'), media('m2')]);
    expect(v.img()!.getAttribute('src')).toBe('/api/trees/t1/media/m1');
    expect(v.el.textContent).toContain('1 of 2');
    expect(v.el.textContent).toContain('Page <b>one</b>');
    expect(v.el.querySelector('figcaption b')).toBeNull();
    expect(v.button('Previous').disabled).toBe(true);
    await v.click('Next');
    expect(v.img()!.getAttribute('src')).toBe('/api/trees/t1/media/m2');
    expect(v.el.textContent).toContain('2 of 2');
    expect(v.button('Next').disabled).toBe(true);
    expect(v.button('Previous').disabled).toBe(false);
  });

  it('draws its controls as SpartanNG buttons', async () => {
    const v = await render([media('m1'), media('m2')]);
    for (const label of ['Previous', 'Next', 'Zoom in', 'Zoom out', 'Reset']) {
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
    await v.click('Reset');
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

  it('zooms with the wheel', async () => {
    const v = await render([media('m1')]);
    v.img()!.parentElement!.dispatchEvent(new WheelEvent('wheel', { deltaY: -100, cancelable: true }));
    await v.settle();
    expect(v.transform()).toContain('scale(1.25)');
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

  it('says when there are no images', async () => {
    const v = await render([]);
    expect(v.el.textContent).toContain('No images attached.');
    expect(v.img()).toBeNull();
  });
});
