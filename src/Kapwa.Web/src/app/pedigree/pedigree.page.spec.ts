import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { RouterTestingHarness } from '@angular/router/testing';
import { vi } from 'vitest';
import { PedigreePage } from './pedigree.page';
import { PedigreeView } from '../core/models';
import { dialogDrawn, typeInto } from '../testing/dialog';
import { pendingRequest } from '../testing/http';

function slot(number: number, personId: string, name: string | null, moreParents = 0) {
  return { number, personId, sex: 'male', moreParents, untrusted: { nameAsWritten: name } };
}

function pedigree(rootPersonId: string, rootName: string): PedigreeView {
  return {
    rootPersonId,
    slots: [
      slot(1, rootPersonId, rootName),
      slot(2, 'p2', 'Father Name'),
      slot(3, 'p3', 'Mother Name', 1),
      slot(5, 'p5', 'Maternal Grandfather'),
    ],
  };
}

describe('PedigreePage', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([{ path: 'persons/:personId/pedigree', component: PedigreePage }]),
      ],
    });
    http = TestBed.inject(HttpTestingController);
  });

  async function open(): Promise<{ harness: RouterTestingHarness; el: HTMLElement }> {
    const harness = await RouterTestingHarness.create('/persons/p1/pedigree');
    const request = await pendingRequest(http, '/api/persons/p1/pedigree');
    request.flush(pedigree('p1', 'Root Name'));
    await harness.fixture.whenStable();
    harness.detectChanges();
    return { harness, el: harness.routeNativeElement as HTMLElement };
  }

  const cells = (el: HTMLElement) => Array.from(el.querySelectorAll<HTMLElement>('.pedigree-cell'));
  const cell = (el: HTMLElement, slotId: string) => el.querySelector<HTMLElement>(`.pedigree-cell[data-slot="${slotId}"]`)!;
  const boxes = (el: HTMLElement) => Array.from(el.querySelectorAll<HTMLElement>('.pedigree-box'));

  it('places each ancestor in its ahnentafel cell', async () => {
    const { el } = await open();
    const filled = new Map([[1, 'Root Name'], [2, 'Father Name'], [3, 'Mother Name'], [5, 'Maternal Grandfather']]);
    for (let number = 1; number <= 15; number++) {
      const found = el.querySelector<HTMLElement>(`.pedigree-cell[data-slot="${number}"]`);
      const name = filled.get(number);
      if (name) {
        expect(found?.querySelector('.pedigree-box button')?.textContent).toContain(name);
      } else {
        expect(found?.querySelector('.pedigree-box') ?? null).toBeNull();
      }
    }
    expect(boxes(el).length).toBe(4);
    expect(cell(el, '4').textContent?.trim()).toBe('Add father');
    expect(cell(el, '6-7').textContent?.trim()).toBe('Add parents of Mother Name');
    expect(cell(el, '10-11').textContent?.trim()).toBe('Add parents of Maternal Grandfather');
    expect(cells(el).length).toBe(7);
    expect(el.textContent).not.toContain('-');
  });

  it('draws each ancestor as a SpartanNG button', async () => {
    const { el } = await open();
    const filled = [1, 2, 3, 5];
    for (let number = 1; number <= 15; number++) {
      const buttons = el.querySelectorAll(`.pedigree-cell[data-slot="${number}"] .pedigree-box button`);
      if (filled.includes(number)) {
        expect(buttons.length).toBe(1);
        expect(buttons[0].hasAttribute('hlmBtn')).toBe(true);
      } else {
        expect(buttons.length).toBe(0);
      }
    }
  });

  it('draws each ancestor with life years, birthplace, citations, an open link and add actions where parents are missing', async () => {
    const harness = await RouterTestingHarness.create('/persons/p1/pedigree');
    (await pendingRequest(http, '/api/persons/p1/pedigree')).flush({
      rootPersonId: 'p1',
      slots: [
        { ...slot(1, 'p1', 'Eleuterio Alagon'), conclusions: 2, cited: 1 },
        {
          ...slot(2, 'p2', 'Antonio Alagon'),
          life: { birth: { normalized: 'abt 1891', sortDate: '1891-01-01', qualifier: 'about', calendar: 'gregorian' }, death: null },
          birthPlace: { name: 'Maribojoc' },
          conclusions: 9,
          cited: 9,
        },
        { ...slot(3, 'p3', 'Aleja Ramasola'), sex: 'female', conclusions: 0, cited: 0 },
      ],
    });
    await harness.fixture.whenStable();
    harness.detectChanges();
    const el = harness.routeNativeElement as HTMLElement;

    const father = cell(el, '2').querySelector<HTMLElement>('.pedigree-box')!;
    expect(father.textContent).toContain('Antonio Alagon');
    expect(father.textContent).toContain('b. about 1891');
    expect(father.textContent).toContain('b. Maribojoc · 9 of 9 cited');
    expect(father.textContent).not.toContain('Male');
    expect(father.classList.contains('border-l-sky-700')).toBe(true);
    expect(father.querySelector('button')?.getAttribute('aria-label')).toBe('Father of Eleuterio Alagon: Antonio Alagon, b. about 1891');
    const mother = cell(el, '3').querySelector<HTMLElement>('.pedigree-box')!;
    expect(mother.textContent).toContain('Dates not recorded');
    expect(mother.textContent).toContain('No conclusions yet');
    expect(mother.classList.contains('border-l-rose-700')).toBe(true);
    expect(cell(el, '1').textContent).toContain('1 of 2 cited');

    for (const [number, name] of [[1, 'Eleuterio Alagon'], [2, 'Antonio Alagon'], [3, 'Aleja Ramasola']] as const) {
      const link = cell(el, `${number}`).querySelector('a[aria-label^="Open"]');
      expect(link?.getAttribute('aria-label')).toBe(`Open ${name}`);
      expect(link?.getAttribute('href')).toBe(`/persons/p${number}`);
    }

    expect(cell(el, '4-5').textContent?.trim()).toBe('Add parents of Antonio Alagon');
    expect(cell(el, '6-7').textContent?.trim()).toBe('Add parents of Aleja Ramasola');
    expect(el.querySelector('.overflow-x-auto .pedigree')).not.toBeNull();

    cell(el, '4-5').querySelector('button')!.click();
    await dialogDrawn('app-relative-dialog');
    const dialog = () => document.body.querySelector('app-relative-dialog')!;
    expect(dialog().querySelector('h2')!.textContent!.trim()).toBe('Add parent of Antonio Alagon');
    typeInto('#person-picker-search', 'luis');
    dialog().querySelector<HTMLButtonElement>('#person-picker-search + button')!.click();
    http.expectOne('/api/search?q=luis&kind=person').flush({
      kind: 'person',
      truncated: false,
      results: [{ id: 'p9', sex: 'male', livingStatus: null, parentPlaceId: null, untrusted: { nameAsWritten: 'Luis Cruz', writtenAs: null, writtenInSourceTitle: null } }],
    });
    await vi.waitFor(() => {
      TestBed.tick();
      expect(dialog().querySelectorAll('button.hit').length).toBe(1);
    });
    dialog().querySelector<HTMLButtonElement>('button.hit')!.click();
    Array.from(dialog().querySelectorAll<HTMLButtonElement>('button')).find((b) => b.textContent?.trim() === 'Proven')!.click();
    document.body.querySelector<HTMLButtonElement>('app-relative-dialog button[type="submit"]')!.click();
    const post = http.expectOne('/api/persons/p2/relatives');
    post.flush({ relationshipId: 'r9', personId: 'p9' });
    const reload = await pendingRequest(http, '/api/persons/p1/pedigree');
    reload.flush({ rootPersonId: 'p1', slots: [slot(1, 'p1', 'Eleuterio Alagon')] });
    document.body.querySelectorAll('.cdk-overlay-container').forEach((c) => (c.innerHTML = ''));
  });

  it('calls a root with no name what their own page calls them, and says when the pedigree could not be loaded', async () => {
    const harness = await RouterTestingHarness.create('/persons/p1/pedigree');
    (await pendingRequest(http, '/api/persons/p1/pedigree')).flush({ rootPersonId: 'p1', slots: [slot(1, 'p1', null)] });
    await harness.fixture.whenStable();
    harness.detectChanges();
    const el = harness.routeNativeElement as HTMLElement;
    expect(el.querySelector('h1')?.textContent).toContain('Pedigree of Unnamed person');
    expect(el.querySelector('.pedigree-box button')?.textContent).toContain('Unnamed person');

    await harness.navigateByUrl('/persons/p9/pedigree');
    (await pendingRequest(http, '/api/persons/p9/pedigree')).flush('down', { status: 500, statusText: 'Server Error' });
    await harness.fixture.whenStable();
    harness.detectChanges();
    expect(el.querySelector('[role="alert"]')?.textContent).toContain('Could not load this page. Try again.');
  });

  it('re-roots on the clicked person', async () => {
    const { harness, el } = await open();
    cell(el, '5').querySelector('button')!.click();
    const request = await pendingRequest(http, '/api/persons/p5/pedigree');
    expect(TestBed.inject(Router).url).toBe('/persons/p5/pedigree');
    request.flush(pedigree('p5', 'Maternal Grandfather'));
    await harness.fixture.whenStable();
    harness.detectChanges();
    expect(cell(el, '1').querySelector('button')?.textContent).toContain('Maternal Grandfather');
  });

  it('links extra parents and the root to person pages', async () => {
    const { el } = await open();
    const more = Array.from(cell(el, '3').querySelectorAll('a')).find((a) => a.textContent?.includes('more'));
    expect(more?.textContent).toContain('+1 more');
    expect(more?.getAttribute('href')).toBe('/persons/p3');
    const rootLink = el.querySelector('h1 a');
    expect(rootLink?.textContent).toContain('Root Name');
    expect(rootLink?.getAttribute('href')).toBe('/persons/p1');
  });
});
