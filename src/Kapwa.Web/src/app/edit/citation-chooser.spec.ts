import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { CitationListItem } from '../core/models';
import { CitationChooser } from './citation-chooser';

function item(id: string, title: string, entry: string, names: string[]): CitationListItem {
  return {
    citationId: id,
    sourceId: `s-${id}`,
    folioSide: null,
    createdAt: '2026-01-01T00:00:00Z',
    untrusted: { sourceTitle: title, book: null, folio: null, entryNumber: entry, film: null, imageNumber: null, names },
  };
}

describe('CitationChooser', () => {
  beforeEach(() => {
    vi.useFakeTimers();
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
  });
  afterEach(() => vi.useRealTimers());

  it('finds citations by what is typed and keeps the one chosen with its quote', () => {
    const http = TestBed.inject(HttpTestingController);
    const fixture = TestBed.createComponent(CitationChooser);
    const chooser = fixture.componentInstance;
    const el = fixture.nativeElement as HTMLElement;
    fixture.detectChanges();
    expect(chooser.value()).toBeNull();
    expect(el.textContent).not.toContain('Quote');

    const box = el.querySelector<HTMLInputElement>('input[role="combobox"]')!;
    expect(el.querySelector(`label[for="${box.id}"]`)?.textContent?.trim()).toBe('Cited by');
    box.value = 'Maribojoc';
    box.dispatchEvent(new Event('input'));
    vi.advanceTimersByTime(250);
    http.expectOne('/api/citations?q=Maribojoc&limit=8').flush({
      truncated: false,
      results: [item('c1', 'Maribojoc baptisms', '12', ['Juan Alag']), item('c2', 'Maribojoc marriages', '45', ['Maria Cruz', 'Jose Lopez'])],
    });
    fixture.detectChanges();

    const options = Array.from(el.querySelectorAll<HTMLElement>('[role="option"]'));
    expect(options.length).toBe(2);
    expect(options[0].textContent).toContain('Maribojoc baptisms · entry 12');
    expect(options[1].textContent).toContain('Maribojoc marriages · entry 45');
    expect(options[1].textContent).toContain('Maria Cruz');

    options[1].click();
    fixture.detectChanges();
    expect(el.textContent).toContain('Maribojoc marriages');
    expect(Array.from(el.querySelectorAll('button')).some((b) => b.textContent?.trim() === 'Remove')).toBe(true);
    expect(chooser.value()).toEqual({ citationId: 'c2', quote: null });

    const quote = el.querySelector<HTMLTextAreaElement>('textarea')!;
    expect(el.querySelector(`label[for="${quote.id}"]`)?.textContent?.trim()).toBe('Quote');
    quote.value = 'hijo legítimo';
    quote.dispatchEvent(new Event('input'));
    expect(chooser.value()).toEqual({ citationId: 'c2', quote: 'hijo legítimo' });

    Array.from(el.querySelectorAll('button')).find((b) => b.textContent?.trim() === 'Remove')!.click();
    fixture.detectChanges();
    expect(chooser.value()).toBeNull();
    expect(el.querySelector('textarea')).toBeNull();
    http.verify();
  });
});
