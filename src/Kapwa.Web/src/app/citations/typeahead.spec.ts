import '../testing/layout';
import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { SearchHit } from '../core/models';
import { Typeahead } from './typeahead';

@Component({
  imports: [Typeahead],
  template: `<app-typeahead
    kind="source"
    label="Source"
    [extra]="extra"
    (picked)="picked.push($event)"
    (extraPicked)="extraPicked.push($event)"
  />`,
})
class Host {
  extra: string | null = null;
  picked: SearchHit[] = [];
  extraPicked: string[] = [];
}

function hit(id: string, title: string): SearchHit {
  return { id, sex: null, lifeStatus: null, parentPlaceId: null, untrusted: { nameAsWritten: title, writtenAs: null, writtenInSourceTitle: null } };
}

describe('Typeahead', () => {
  beforeEach(() => {
    vi.useFakeTimers();
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
  });
  afterEach(() => vi.useRealTimers());

  function setup(extra: string | null = null) {
    const http = TestBed.inject(HttpTestingController);
    const fixture = TestBed.createComponent(Host);
    fixture.componentInstance.extra = extra;
    fixture.detectChanges();
    const box = (fixture.nativeElement as HTMLElement).querySelector<HTMLInputElement>('input[role="combobox"]')!;
    const type = (text: string) => {
      box.value = text;
      box.dispatchEvent(new Event('input'));
    };
    const key = (k: 'ArrowDown' | 'Enter' | 'Escape') => {
      // The list's key manager reads the key code.
      const keyCode = { ArrowDown: 40, Enter: 13, Escape: 27 }[k];
      box.dispatchEvent(new KeyboardEvent('keydown', { key: k, keyCode, bubbles: true }));
      fixture.detectChanges();
    };
    // The list floats in an overlay on the page, not inside the box.
    const options = () => Array.from(document.body.querySelectorAll<HTMLElement>('[role="option"]'));
    return { http, fixture, box, type, key, options, host: fixture.componentInstance };
  }

  it('searches once after a pause in typing and not for one character', () => {
    const { http, type } = setup();
    type('M');
    vi.advanceTimersByTime(300);
    http.expectNone((r) => r.url === '/api/search');

    type('Ma');
    vi.advanceTimersByTime(100);
    type('Mar');
    vi.advanceTimersByTime(300);
    http.expectOne('/api/search?q=Mar&kind=source').flush({ kind: 'source', truncated: false, results: [] });
    http.verify();
  });

  it('picks the option the arrow keys reached', () => {
    const { http, fixture, box, type, key, options, host } = setup();
    type('Mar');
    vi.advanceTimersByTime(300);
    http
      .expectOne('/api/search?q=Mar&kind=source')
      .flush({ kind: 'source', truncated: false, results: [hit('a', 'Maribojoc A'), hit('b', 'Maribojoc B')] });
    fixture.detectChanges();

    expect(box.getAttribute('aria-expanded')).toBe('true');
    expect(box.getAttribute('aria-activedescendant')).toBeNull();
    key('ArrowDown');
    key('ArrowDown');
    expect(options().length).toBe(2);
    expect(box.getAttribute('aria-activedescendant')).toBe(options()[1].id);
    key('Enter');

    expect(host.picked.map((h) => h.id)).toEqual(['b']);
    expect(box.value).toBe('Maribojoc B');
    expect(box.getAttribute('aria-expanded')).toBe('false');
  });

  it('shows no list under two letters or before the search answers', () => {
    const { http, fixture, box, type, options } = setup();
    type('M');
    fixture.detectChanges();
    expect(box.getAttribute('aria-expanded')).toBe('false');

    type('Mar');
    fixture.detectChanges();
    expect(box.getAttribute('aria-expanded')).toBe('false');
    vi.advanceTimersByTime(300);
    http.expectOne('/api/search?q=Mar&kind=source').flush({ kind: 'source', truncated: false, results: [hit('a', 'Maribojoc A')] });
    fixture.detectChanges();
    expect(box.getAttribute('aria-expanded')).toBe('true');
    expect(options().length).toBe(1);

    type('M');
    fixture.detectChanges();
    expect(box.getAttribute('aria-expanded')).toBe('false');
  });

  it('stays closed after Escape until the arrow keys open it again', () => {
    const { http, fixture, box, type, key, options } = setup();
    type('Mar');
    vi.advanceTimersByTime(300);
    http.expectOne('/api/search?q=Mar&kind=source').flush({ kind: 'source', truncated: false, results: [hit('a', 'Maribojoc A')] });
    fixture.detectChanges();
    expect(box.getAttribute('aria-expanded')).toBe('true');

    document.body.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', keyCode: 27, bubbles: true }));
    fixture.detectChanges();
    expect(box.getAttribute('aria-expanded')).toBe('false');

    key('ArrowDown');
    expect(box.getAttribute('aria-expanded')).toBe('true');
    expect(box.getAttribute('aria-activedescendant')).toBe(options()[0].id);
  });

  it('takes no record found for earlier text', () => {
    const { http, fixture, type, key, options, host } = setup();
    type('Mar');
    vi.advanceTimersByTime(300);
    http.expectOne('/api/search?q=Mar&kind=source').flush({ kind: 'source', truncated: false, results: [hit('a', 'Maribojoc A')] });
    fixture.detectChanges();

    type('Mari');
    fixture.detectChanges();
    expect(options()[0].getAttribute('aria-disabled')).toBe('true');
    key('ArrowDown');
    key('Enter');
    expect(host.picked).toEqual([]);
    vi.advanceTimersByTime(300);
    http.expectOne('/api/search?q=Mari&kind=source').flush({ kind: 'source', truncated: false, results: [] });
  });

  it('offers the extra option with what was typed', () => {
    const { http, fixture, type, key, options, host } = setup('New source');
    type('Mar');
    vi.advanceTimersByTime(300);
    http.expectOne('/api/search?q=Mar&kind=source').flush({ kind: 'source', truncated: false, results: [] });
    fixture.detectChanges();

    expect(options().length).toBe(1);
    expect(options()[0].textContent).toContain('New source');
    key('Enter');
    expect(host.extraPicked).toEqual([]);
    key('ArrowDown');
    key('Enter');
    expect(host.extraPicked).toEqual(['Mar']);
  });

  it('keeps Enter from the form around it while no list is open', () => {
    const { box, type } = setup();
    type('Mar');
    const enter = new KeyboardEvent('keydown', { key: 'Enter', bubbles: true, cancelable: true });
    box.dispatchEvent(enter);
    expect(enter.defaultPrevented).toBe(true);
  });
});
