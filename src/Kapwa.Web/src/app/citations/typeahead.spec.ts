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
  return { id, sex: null, livingStatus: null, parentPlaceId: null, untrusted: { nameAsWritten: title, writtenAs: null, writtenInSourceTitle: null } };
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
    const key = (k: string) => {
      box.dispatchEvent(new KeyboardEvent('keydown', { key: k, bubbles: true }));
      fixture.detectChanges();
    };
    return { http, fixture, box, type, key, host: fixture.componentInstance };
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
    const { http, fixture, box, type, key, host } = setup();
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
    const options = (fixture.nativeElement as HTMLElement).querySelectorAll('[role="option"]');
    expect(options.length).toBe(2);
    expect(box.getAttribute('aria-activedescendant')).toBe(options[1].id);
    key('Enter');

    expect(host.picked.map((h) => h.id)).toEqual(['b']);
    expect(box.getAttribute('aria-expanded')).toBe('false');
    expect((fixture.nativeElement as HTMLElement).querySelector('[role="listbox"]')).toBeNull();
  });

  it('offers the extra option with what was typed', () => {
    const { http, fixture, type, key, host } = setup('New source');
    type('Mar');
    vi.advanceTimersByTime(300);
    http.expectOne('/api/search?q=Mar&kind=source').flush({ kind: 'source', truncated: false, results: [] });
    fixture.detectChanges();

    const options = (fixture.nativeElement as HTMLElement).querySelectorAll('[role="option"]');
    expect(options.length).toBe(1);
    expect(options[0].textContent).toContain('New source');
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
