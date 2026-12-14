import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Router, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { PlacePage } from './place.page';
import { CitationLinkView, FactView, PlacePageView } from '../core/models';
import { dialogDrawn, findButton, noContent, typeInto } from '../testing/dialog';
import { signInAs } from '../testing/session';
import { pendingRequest } from '../testing/http';

const url = '/api/places/pl2';

function place(overrides: Partial<PlacePageView> = {}): PlacePageView {
  return {
    id: 'pl2',
    version: 1,
    untrusted: { name: 'Maribojoc', alternativeNames: [] },
    ancestors: [{ id: 'pl1', parentPlaceId: null, untrusted: { name: 'Bohol' } }],
    children: [{ id: 'pl3', parentPlaceId: 'pl2', untrusted: { name: 'Jandig' }, factCount: 6, personCount: 6 }],
    factCount: 2,
    facts: [],
    personCount: 3,
    citationCount: 1,
    ...overrides,
  };
}

function link(id: string, citationId: string, recordDate?: string): CitationLinkView {
  return {
    citationLinkId: id,
    citationId,
    sourceId: 's1',
    recordDate: recordDate ? { normalized: recordDate, sortDate: recordDate, qualifier: 'exact', calendar: 'gregorian' } : null,
    locator: null,
    recordEvent: null,
    untrusted: { sourceTitle: 'Maribojoc registro' },
  };
}

function fact(id: string, type: string, kind: 'event' | 'state', who: [string, string, string][], date: string | null, citations: CitationLinkView[]): FactView {
  return {
    id,
    type,
    kind,
    untrusted: { value: null, notes: null },
    participants: who.map(([personId, role, name]) => ({ personId, role, sex: null, untrusted: { roleAsWritten: null, nameAsWritten: name } })),
    date: date ? { normalized: date, sortDate: date.slice(0, 10).padEnd(10, '-01').slice(0, 10), qualifier: 'exact', calendar: 'gregorian' } : null,
    order: 0,
    unsourced: citations.length === 0,
    citations,
  };
}

@Component({ template: 'Places list' })
class PlacesListStub {}

describe('PlacePage', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([
        { path: 'places', component: PlacesListStub },
        { path: 'places/:placeId', component: PlacePage },
      ])],
    });
    http = TestBed.inject(HttpTestingController);
    signInAs('editor');
  });

  afterEach(() => {
    document.body.querySelectorAll('.cdk-overlay-container').forEach((c) => (c.innerHTML = ''));
  });

  async function open(body: PlacePageView | null): Promise<HTMLElement> {
    const harness = await RouterTestingHarness.create('/places/pl2');
    const request = await pendingRequest(http, url);
    if (body) {
      request.flush(body);
    } else {
      request.flush({ code: 'place_not_found', message: 'no' }, { status: 404, statusText: 'Not Found' });
    }
    await harness.fixture.whenStable();
    harness.detectChanges();
    return harness.routeNativeElement as HTMLElement;
  }

  it('shows a viewer the place with no Edit, Delete or Merge button', async () => {
    signInAs('viewer');
    const el = await open(place());
    expect(el.querySelector('h1')!.textContent).toContain('Maribojoc');
    for (const text of ['Edit', 'Delete', 'Merge into another place…']) {
      expect(findButton(el, text), text).toBeUndefined();
    }
  });

  it('shows a place with the places above and below it', async () => {
    const el = await open(place());
    expect(el.querySelector('h1')!.textContent).toContain('Maribojoc');
    const above = Array.from(el.querySelectorAll('.ancestors a'));
    expect(above.map((a) => a.textContent!.trim())).toEqual(['Bohol']);
    expect(above[0].getAttribute('href')).toBe('/places/pl1');
    const below = Array.from(el.querySelectorAll('.children a'));
    expect(below.map((a) => a.textContent!.trim())).toEqual(['Jandig']);
    expect(below[0].getAttribute('href')).toBe('/places/pl3');
    expect(el.querySelector('.counts')!.textContent!.trim()).toBe('2 facts · 3 people · 1 citation · 1 place within');
  });

  it('lists the facts at a place with filters by type and a date order that flips', async () => {
    const el = await open(
      place({
        factCount: 3,
        personCount: 2,
        citationCount: 2,
        facts: [
          fact('f1', 'birth', 'event', [['p1', 'child', 'Antonio']], '1891', [link('l1', 'c1'), link('l2', 'c2')]),
          fact('f2', 'marriage', 'event', [['p1', 'groom', 'Antonio'], ['p2', 'bride', 'Aleja']], '1914-11-17', [link('l3', 'c1')]),
          fact('f3', 'residence', 'state', [['p2', 'subject', 'Aleja']], null, [link('l4', 'c1', '1920-05-01')]),
        ],
      }),
    );
    expect(el.querySelector('h1')!.parentElement).toBe(findButton(el, 'Edit')!.parentElement);
    expect(el.querySelector('.counts')!.textContent!.trim()).toBe('3 facts · 2 people · 2 citations · 1 place within');
    const filters = Array.from(el.querySelectorAll('.fact-filters button')).map((b) => b.textContent!.trim());
    expect(filters).toEqual(['All 3', 'Birth 1', 'Marriage 1', 'Residence 1']);
    const rows = () => Array.from(el.querySelectorAll('table tbody tr'));
    const kinds = () => rows().map((r) => r.querySelectorAll('td')[1].textContent!.trim());
    expect(Array.from(el.querySelectorAll('table th')).map((h) => h.textContent!.trim())).toEqual(['Date', 'Fact', 'Who', 'Cited by']);
    expect(kinds()).toEqual(['Birth', 'Marriage', 'Residence']);
    expect(rows()[2].querySelectorAll('td')[0].textContent).toContain('as of');

    findButton(el, 'Date')!.click();
    TestBed.tick();
    expect(kinds()).toEqual(['Marriage', 'Birth', 'Residence']);

    findButton(el, 'Marriage 1')!.click();
    TestBed.tick();
    expect(kinds()).toEqual(['Marriage']);
    const cells = rows()[0].querySelectorAll('td');
    expect(Array.from(cells[2].querySelectorAll('a')).map((a) => a.getAttribute('href'))).toEqual(['/persons/p1', '/persons/p2']);
    expect(cells[2].textContent!.replace(/\s+/g, ' ').trim()).toBe('Antonio & Aleja');
    expect(cells[3].querySelectorAll('.citation-chip').length).toBe(1);

    findButton(el, 'All 3')!.click();
    TestBed.tick();
    const birth = rows().find((r) => r.textContent!.includes('Birth'))!;
    expect(birth.querySelectorAll('.citation-chip').length).toBe(0);
    findButton(birth as HTMLElement, '2 citations')!.click();
    TestBed.tick();
    expect(birth.querySelectorAll('.citation-chip').length).toBe(2);

    const below = el.querySelector('.children')!;
    expect(below.textContent).toContain('Jandig');
    expect(below.textContent!.replace(/\s+/g, ' ')).toContain('6 facts · 6 people');
  });

  it('starts another place with every fact shown, in date order', async () => {
    const harness = await RouterTestingHarness.create('/places/pl2');
    (await pendingRequest(http, url)).flush(
      place({
        factCount: 2,
        facts: [
          fact('f1', 'birth', 'event', [['p1', 'child', 'Antonio']], '1891', [link('l1', 'c1'), link('l2', 'c2')]),
          fact('f2', 'marriage', 'event', [['p1', 'groom', 'Antonio'], ['p2', 'bride', 'Aleja']], '1914-11-17', [link('l3', 'c1')]),
        ],
      }),
    );
    await harness.fixture.whenStable();
    harness.detectChanges();
    const el = harness.routeNativeElement as HTMLElement;
    findButton(el, 'Date')!.click();
    findButton(el, 'Birth 1')!.click();
    TestBed.tick();
    findButton(el, '2 citations')!.click();
    TestBed.tick();

    await harness.navigateByUrl('/places/pl3');
    (await pendingRequest(http, '/api/places/pl3')).flush(
      place({
        id: 'pl3',
        untrusted: { name: 'Jandig', alternativeNames: [] },
        children: [],
        factCount: 2,
        facts: [
          fact('f1', 'birth', 'event', [['p1', 'child', 'Antonio']], '1891', [link('l1', 'c1'), link('l2', 'c2')]),
          fact('f3', 'death', 'event', [['p3', 'deceased', 'Pedro']], '1950', [link('l5', 'c3')]),
        ],
      }),
    );
    await harness.fixture.whenStable();
    harness.detectChanges();
    const page = harness.routeNativeElement as HTMLElement;
    const kinds = Array.from(page.querySelectorAll('table tbody tr')).map((r) => r.querySelectorAll('td')[1].textContent!.trim());
    expect(kinds).toEqual(['Birth', 'Death']);
    expect(findButton(page, 'All 2')!.className).toContain('bg-primary');
    expect(findButton(page, 'Birth 1')!.className).not.toContain('bg-primary');
    expect(page.querySelectorAll('.citation-chip').length).toBe(1);
    expect(findButton(page, '2 citations')).toBeTruthy();
  });

  it('shows the ancestors from the parent up to the root', async () => {
    const el = await open(
      place({
        ancestors: [
          { id: 'pl1', parentPlaceId: 'pl0', untrusted: { name: 'Bohol' } },
          { id: 'pl0', parentPlaceId: null, untrusted: { name: 'Philippines' } },
        ],
      }),
    );
    expect(Array.from(el.querySelectorAll('.ancestors a')).map((a) => a.textContent!.trim())).toEqual(['Bohol', 'Philippines']);
  });

  it('deletes a place nothing is in and explains why one in use cannot be', async () => {
    const used = await open(place());
    expect(findButton(used, 'Delete')!.disabled).toBe(true);
    expect(used.textContent).toContain('Move or remove its facts and the places in it first.');
    TestBed.inject(Router).navigateByUrl('/places');
    await vi.waitFor(() => expect(TestBed.inject(Router).url).toBe('/places'));
    http.verify();

    TestBed.inject(Router).navigateByUrl('/places/pl2');
    (await pendingRequest(http, url)).flush(place({ factCount: 0, children: [] }));
    await vi.waitFor(() => {
      TestBed.tick();
      expect(findButton(document.body, 'Delete')).toBeDefined();
    });
    const el = document.body;
    expect(findButton(el, 'Delete')!.disabled).toBe(false);
    expect(el.textContent).not.toContain('Move or remove its facts and the places in it first.');
    findButton(el, 'Delete')!.click();
    await dialogDrawn('app-delete-place-dialog');
    expect(document.body.querySelector('app-delete-place-dialog')!.textContent).toContain('Delete this place?');
    findButton(document.body.querySelector<HTMLElement>('app-delete-place-dialog')!, 'Delete')!.click();
    const request = http.expectOne(url);
    expect(request.request.method).toBe('DELETE');
    request.flush(null, noContent);
    await vi.waitFor(() => expect(TestBed.inject(Router).url).toBe('/places'));
    await vi.waitFor(() => expect(document.body.textContent).toContain('Places list'));
  });

  it('renames a place and moves it under another', async () => {
    const el = await open(place());
    findButton(el, 'Edit')!.click();
    await dialogDrawn('app-place-dialog');
    expect(document.body.querySelector<HTMLInputElement>('#place-name')!.value).toBe('Maribojoc');
    typeInto('#place-name', 'Loon');
    document.body.querySelector<HTMLButtonElement>('app-place-dialog app-place-picker button.clear')!.click();
    TestBed.tick();
    typeInto('app-place-dialog app-place-picker input', 'cebu');
    (await pendingRequest(http, '/api/search?q=cebu&kind=place')).flush({
      kind: 'place',
      truncated: false,
      results: [{ id: 'pl9', sex: null, livingStatus: null, parentPlaceId: null, untrusted: { nameAsWritten: 'Cebu', writtenAs: null, writtenInSourceTitle: null, parentNames: [] } }],
    });
    TestBed.tick();
    document.body.querySelector<HTMLElement>('app-place-dialog [role="option"]')!.click();
    document.body.querySelector<HTMLButtonElement>('app-place-dialog button[type="submit"]')!.click();
    const put = http.expectOne(url);
    expect(put.request.method).toBe('PUT');
    expect(put.request.body).toEqual({ name: 'Loon', parentPlaceId: 'pl9', alternativeNames: [] });
    put.flush(null, noContent);
    (await pendingRequest(http, url)).flush(place({ untrusted: { name: 'Loon', alternativeNames: [] } }));
    await vi.waitFor(() => {
      TestBed.tick();
      expect(el.querySelector('h1')!.textContent).toContain('Loon');
    });
  });

  it('starts the dialog on the place\'s parent and sends none when it is cleared', async () => {
    const el = await open(place());
    findButton(el, 'Edit')!.click();
    await dialogDrawn('app-place-dialog');
    expect(document.body.querySelector('app-place-dialog')!.textContent).toContain('Bohol');
    document.body.querySelector<HTMLButtonElement>('app-place-dialog app-place-picker button.clear')!.click();
    document.body.querySelector<HTMLButtonElement>('app-place-dialog button[type="submit"]')!.click();
    const put = http.expectOne(url);
    expect(put.request.body).toEqual({ name: 'Maribojoc', parentPlaceId: null, alternativeNames: [] });
    put.flush(null, noContent);
    (await pendingRequest(http, url)).flush(place({ ancestors: [] }));
  });

  it("shows the server's message when a place would sit under itself", async () => {
    const el = await open(place());
    findButton(el, 'Edit')!.click();
    await dialogDrawn('app-place-dialog');
    document.body.querySelector<HTMLButtonElement>('app-place-dialog button[type="submit"]')!.click();
    http
      .expectOne(url)
      .flush({ code: 'invalid_parent', message: 'A place cannot sit under itself.' }, { status: 400, statusText: 'Bad Request' });
    await new Promise((resolve) => setTimeout(resolve));
    TestBed.tick();
    const dialog = document.body.querySelector('app-place-dialog')!;
    expect(dialog.textContent).toContain('A place cannot sit under itself.');
    expect(dialog.querySelector<HTMLButtonElement>('button[type="submit"]')!.disabled).toBe(false);
  });

  it('lists other names and swaps one with the main name', async () => {
    const names = { name: 'Maribojoc', alternativeNames: ['Malabojoc', 'Mariboxoc'] };
    const el = await open(place({ untrusted: names }));
    expect(el.querySelector('.also-written')!.textContent!.trim()).toBe('Also written: Malabojoc, Mariboxoc');
    const others = () =>
      Array.from(document.body.querySelectorAll<HTMLInputElement>('app-place-dialog input[aria-label="Other name"]')).map((i) => i.value);
    const dialogButtons = (text: string) =>
      Array.from(document.body.querySelectorAll<HTMLButtonElement>('app-place-dialog button')).filter((b) => b.textContent!.trim() === text);

    findButton(el, 'Edit')!.click();
    await dialogDrawn('app-place-dialog');
    expect(others()).toEqual(['Malabojoc', 'Mariboxoc']);
    dialogButtons('Make main')[1].click();
    TestBed.tick();
    expect(document.body.querySelector<HTMLInputElement>('#place-name')!.value).toBe('Mariboxoc');
    expect(others()).toEqual(['Malabojoc', 'Maribojoc']);
    document.body.querySelector<HTMLButtonElement>('app-place-dialog button[type="submit"]')!.click();
    const swap = http.expectOne(url);
    expect(swap.request.body).toEqual({ name: 'Mariboxoc', parentPlaceId: 'pl1', alternativeNames: ['Malabojoc', 'Maribojoc'] });
    swap.flush(null, noContent);
    (await pendingRequest(http, url)).flush(place({ untrusted: { name: 'Mariboxoc', alternativeNames: ['Malabojoc', 'Maribojoc'] } }));
    await vi.waitFor(() => {
      TestBed.tick();
      expect(el.querySelector('.also-written')!.textContent!.trim()).toBe('Also written: Malabojoc, Maribojoc');
    });

    findButton(el, 'Edit')!.click();
    await vi.waitFor(() => expect(others()).toEqual(['Malabojoc', 'Maribojoc']));
    dialogButtons('Add another name')[0].click();
    TestBed.tick();
    const boxes = document.body.querySelectorAll<HTMLInputElement>('app-place-dialog input[aria-label="Other name"]');
    boxes[2].value = 'Malabohoc';
    boxes[2].dispatchEvent(new Event('input'));
    document.body.querySelectorAll<HTMLButtonElement>('app-place-dialog button[aria-label="Remove other name"]')[1].click();
    TestBed.tick();
    expect(others()).toEqual(['Malabojoc', 'Malabohoc']);
    document.body.querySelector<HTMLButtonElement>('app-place-dialog button[type="submit"]')!.click();
    const edited = http.expectOne(url);
    expect(edited.request.body).toEqual({ name: 'Mariboxoc', parentPlaceId: 'pl1', alternativeNames: ['Malabojoc', 'Malabohoc'] });
    edited.flush(null, noContent);
    (await pendingRequest(http, url)).flush(place());
  });

  it('merges a place into another and shows the one that stays', async () => {
    const el = await open(place({ untrusted: { name: 'Malabojoc', alternativeNames: ['Maribojok'] } }));
    findButton(el, 'Merge into another place…')!.click();
    await dialogDrawn('app-merge-place-dialog');
    const dialog = document.body.querySelector<HTMLElement>('app-merge-place-dialog')!;
    expect(findButton(dialog, 'Merge')!.disabled).toBe(true);

    typeInto('app-merge-place-dialog app-place-picker input', 'mari');
    (await pendingRequest(http, '/api/search?q=mari&kind=place')).flush({
      kind: 'place',
      truncated: false,
      results: [{ id: 'pl7', sex: null, livingStatus: null, parentPlaceId: 'pl1', untrusted: { nameAsWritten: 'Maribojoc', writtenAs: null, writtenInSourceTitle: null, parentNames: ['Bohol'] } }],
    });
    TestBed.tick();
    expect(Array.from(dialog.querySelectorAll('[role="option"]')).some((o) => o.classList.contains('create'))).toBe(false);
    dialog.querySelector<HTMLElement>('[role="option"]')!.click();
    (await pendingRequest(http, '/api/places/pl7')).flush(
      place({ id: 'pl7', untrusted: { name: 'Maribojoc', alternativeNames: ['Malabojoc'] }, children: [], factCount: 5 }),
    );
    await vi.waitFor(() => {
      TestBed.tick();
      expect(dialog.textContent).toContain('Moves 2 facts, 1 place and 1 name');
    });
    expect(dialog.querySelector('.kept')!.textContent).toContain('Maribojoc');
    expect(dialog.querySelector('.kept')!.textContent).toContain('In Bohol');

    findButton(dialog, 'Merge')!.click();
    const post = http.expectOne('/api/places/pl2/merge');
    expect(post.request.method).toBe('POST');
    expect(post.request.body).toEqual({ intoPlaceId: 'pl7' });
    post.flush(null, noContent);
    await vi.waitFor(() => expect(TestBed.inject(Router).url).toBe('/places/pl7'));
    (await pendingRequest(http, '/api/places/pl7')).flush(place({ id: 'pl7', untrusted: { name: 'Maribojoc', alternativeNames: ['Malabojoc', 'Maribojok'] } }));
  });

  it("goes to the kept place when a merged place's address is opened", async () => {
    await open(place({ id: 'pl7' }));
    await vi.waitFor(() => expect(TestBed.inject(Router).url).toBe('/places/pl7'));
    (await pendingRequest(http, '/api/places/pl7')).flush(place({ id: 'pl7' }));
  });

  it('shows a message for an unknown place', async () => {
    const el = await open(null);
    expect(el.textContent).toContain('No such place.');
    expect(findButton(el, 'Edit')).toBeUndefined();
  });
});
