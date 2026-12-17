import '../testing/layout';
import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { firstValueFrom } from 'rxjs';
import { pendingRequest } from '../testing/http';
import { existingPlace } from './place-choice';
import { PlacePicker } from './place-picker';

describe('PlacePicker', () => {
  let http: HttpTestingController;
  let picker: PlacePicker;
  let el: HTMLElement;
  let draw: () => void;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
    const fixture = TestBed.createComponent(PlacePicker);
    picker = fixture.componentInstance;
    el = fixture.nativeElement as HTMLElement;
    draw = () => fixture.detectChanges();
    draw();
  });

  afterEach(() => http.verify());

  const box = () => el.querySelector<HTMLInputElement>('input[role="combobox"]')!;
  const text = (e: Element) => (e.textContent ?? '').replace(/\s+/g, ' ').trim();
  /** Each option's lines, joined by a bar. The list floats in an overlay on the page, not inside the picker. */
  const options = () =>
    Array.from(document.body.querySelectorAll('[role="option"]')).map((option) => Array.from(option.querySelectorAll('span.grid > span')).map(text).join(' | '));
  /** The chosen place's name, whether it is new, and the places it sits in. */
  const picked = () =>
    [el.querySelector('.picked-name'), el.querySelector('.picked [hlmBadge]'), el.querySelector('.picked-path')]
      .filter((e) => e !== null)
      .map((e) => text(e!))
      .join(' | ');

  function type(value: string): void {
    box().value = value;
    box().dispatchEvent(new Event('input'));
  }

  function key(name: 'ArrowDown' | 'Enter'): void {
    // The list's key manager reads the key code.
    box().dispatchEvent(new KeyboardEvent('keydown', { key: name, keyCode: name === 'ArrowDown' ? 40 : 13, cancelable: true }));
    draw();
  }

  const hit = (id: string, name: string, parentNames: string[]) => ({
    id,
    sex: null,
    lifeStatus: null,
    parentPlaceId: null,
    untrusted: { nameAsWritten: name, writtenAs: null, writtenInSourceTitle: null, parentNames },
  });

  it('offers the places of a name with the places they sit in, and a new place last', async () => {
    type('san isidro');
    (await pendingRequest(http, '/api/search?q=san%20isidro&kind=place')).flush({
      kind: 'place',
      truncated: false,
      results: [hit('pl1', 'San Isidro', ['Bohol', 'Philippines']), hit('pl2', 'San Isidro', ['Cebu', 'Philippines'])],
    });
    draw();
    expect(options()).toEqual(['San Isidro | Bohol, Philippines', 'San Isidro | Cebu, Philippines', 'Create “san isidro” | At the top level']);
    expect(document.body.querySelector('.hint')).not.toBeNull();

    // The first is highlighted once the search answers.
    key('ArrowDown');
    key('Enter');
    expect(picked()).toBe('San Isidro | Cebu, Philippines');
    expect(box()).toBeNull();
    expect(await firstValueFrom(picker.resolve())).toBe('pl2');
  });

  it('shows the other name a place was found by', async () => {
    type('mala');
    (await pendingRequest(http, '/api/search?q=mala&kind=place')).flush({
      kind: 'place',
      truncated: false,
      results: [
        hit('pl1', 'Malabon', ['Philippines']),
        { ...hit('pl3', 'Maribojoc', ['Bohol']), untrusted: { ...hit('pl3', 'Maribojoc', ['Bohol']).untrusted, writtenAs: 'Malabojoc' } },
      ],
    });
    draw();
    expect(options().slice(0, 2)).toEqual(['Malabon | Philippines', 'Maribojoc | also written Malabojoc | Bohol']);

    type('Malabojoc, Bohol');
    draw();
    (await pendingRequest(http, '/api/places/match?q=Malabojoc,%20Bohol')).flush({
      matches: [{ placeId: 'pl3', untrusted: { placeNames: ['Maribojoc', 'Bohol'], newNames: [], writtenAs: 'Malabojoc' } }],
    });
    draw();
    expect(options()).toEqual(['Maribojoc | also written Malabojoc | Bohol']);
  });

  it('takes nothing with Enter while the options are for earlier text', async () => {
    type('cebu');
    (await pendingRequest(http, '/api/search?q=cebu&kind=place')).flush({ kind: 'place', truncated: false, results: [hit('pl1', 'Cebu', [])] });
    draw();
    type('cebu city');
    draw();
    expect(options()[0]).toBe('Cebu');
    key('Enter');
    expect(el.querySelector('.picked')).toBeNull();

    (await pendingRequest(http, '/api/search?q=cebu%20city&kind=place')).flush({ kind: 'place', truncated: false, results: [] });
    draw();
    key('Enter');
    expect(picked()).toBe('cebu city | New');
  });

  it('creates the new places of a typed path when asked for the place, once', async () => {
    type('Tinago, Jandig, Maribojoc');
    (await pendingRequest(http, '/api/places/match?q=Tinago,%20Jandig,%20Maribojoc')).flush({
      matches: [{ placeId: 'pl3', untrusted: { placeNames: ['Maribojoc', 'Bohol'], newNames: ['Jandig', 'Tinago'] } }],
    });
    draw();
    expect(options()).toEqual(['Create “Tinago” | Jandig (new), Maribojoc, Bohol']);
    expect(document.body.querySelector('.hint')).toBeNull();

    // Once the search answers, its first option is highlighted, for Enter to take.
    key('Enter');
    expect(picked()).toBe('Tinago | New | Jandig (new), Maribojoc, Bohol');
    http.expectNone('/api/places/path');

    const resolved = firstValueFrom(picker.resolve());
    const post = http.expectOne('/api/places/path');
    expect(post.request.body).toEqual({ names: ['Jandig', 'Tinago'], parentPlaceId: 'pl3' });
    post.flush({ id: 'pl9' });
    expect(await resolved).toBe('pl9');
    draw();
    expect(picked()).toBe('Tinago | Jandig, Maribojoc, Bohol');

    // Saving again sends the place now created.
    expect(await firstValueFrom(picker.resolve())).toBe('pl9');
  });

  it('offers a path that names an existing place as that place', async () => {
    type('Maribojoc, Bohol');
    (await pendingRequest(http, '/api/places/match?q=Maribojoc,%20Bohol')).flush({
      matches: [{ placeId: 'pl3', untrusted: { placeNames: ['Maribojoc', 'Bohol', 'Philippines'], newNames: [] } }],
    });
    draw();
    expect(options()).toEqual(['Maribojoc | Bohol, Philippines']);
  });

  it('clears the place it starts on and gives none', async () => {
    picker.value.set(existingPlace('pl1', 'Maribojoc'));
    draw();
    expect(picked()).toBe('Maribojoc');
    el.querySelector<HTMLButtonElement>('button.clear')!.click();
    draw();
    expect(el.querySelector('.picked')).toBeNull();
    expect(box()).not.toBeNull();
    expect(await firstValueFrom(picker.resolve())).toBeNull();
  });

  it('offers no new place when new places are not allowed', async () => {
    TestBed.resetTestingModule();
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
    const fixture = TestBed.createComponent(PlacePicker);
    fixture.componentRef.setInput('allowNew', false);
    el = fixture.nativeElement as HTMLElement;
    draw = () => fixture.detectChanges();
    draw();
    expect(box().placeholder).toBe('Search places');

    type('san isidro');
    (await pendingRequest(http, '/api/search?q=san%20isidro&kind=place')).flush({
      kind: 'place',
      truncated: false,
      results: [hit('pl1', 'San Isidro', ['Bohol'])],
    });
    draw();
    expect(options()).toEqual(['San Isidro | Bohol']);

    type('Tinago, Jandig, Maribojoc');
    (await pendingRequest(http, '/api/places/match?q=Tinago,%20Jandig,%20Maribojoc')).flush({
      matches: [
        { placeId: 'pl3', untrusted: { placeNames: ['Maribojoc', 'Bohol'], newNames: ['Jandig', 'Tinago'] } },
        { placeId: 'pl4', untrusted: { placeNames: ['Tinago', 'Jandig'], newNames: [] } },
      ],
    });
    draw();
    expect(options()).toEqual(['Tinago | Jandig']);
  });
});
