import { TestBed } from '@angular/core/testing';
import { ClampedNotes } from './clamped-notes';

/** Makes every notes paragraph report the given heights, as jsdom lays nothing out. */
function stubHeights(scrollHeight: number, clientHeight: number): void {
  vi.spyOn(HTMLElement.prototype, 'scrollHeight', 'get').mockReturnValue(scrollHeight);
  vi.spyOn(HTMLElement.prototype, 'clientHeight', 'get').mockReturnValue(clientHeight);
}

async function render(notes: string) {
  const fixture = TestBed.createComponent(ClampedNotes);
  fixture.componentRef.setInput('notes', notes);
  await fixture.whenStable();
  return { el: fixture.nativeElement as HTMLElement, stable: () => fixture.whenStable() };
}

describe('ClampedNotes', () => {
  afterEach(() => vi.restoreAllMocks());

  it('cuts notes to three lines and has no toggle when they fit', async () => {
    stubHeights(40, 40);
    const { el } = await render('short');

    expect(el.querySelector('p.notes')!.classList).toContain('line-clamp-3');
    expect(el.querySelector('.notes-toggle')).toBeNull();
  });

  it('shows the rest of notes that run past three lines, and cuts them again', async () => {
    stubHeights(120, 60);
    const { el, stable } = await render('one\ntwo\nthree\nfour\nfive');
    const toggle = el.querySelector<HTMLButtonElement>('.notes-toggle')!;

    expect(toggle.textContent).toBe('Show more');
    expect(toggle.getAttribute('aria-expanded')).toBe('false');

    toggle.click();
    await stable();

    expect(el.querySelector('p.notes')!.classList).not.toContain('line-clamp-3');
    expect(toggle.textContent).toBe('Show less');
    expect(toggle.getAttribute('aria-expanded')).toBe('true');

    toggle.click();
    await stable();

    expect(el.querySelector('p.notes')!.classList).toContain('line-clamp-3');
    expect(toggle.textContent).toBe('Show more');
  });
});
