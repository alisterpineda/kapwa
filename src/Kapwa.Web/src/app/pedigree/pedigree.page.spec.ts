import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { RouterTestingHarness } from '@angular/router/testing';
import { PedigreePage } from './pedigree.page';
import { PedigreeView } from '../core/models';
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
        provideRouter([{ path: 'trees/:treeId/persons/:personId/pedigree', component: PedigreePage }]),
      ],
    });
    http = TestBed.inject(HttpTestingController);
  });

  async function open(): Promise<{ harness: RouterTestingHarness; el: HTMLElement }> {
    const harness = await RouterTestingHarness.create('/trees/t1/persons/p1/pedigree');
    const request = await pendingRequest(http, '/api/trees/t1/persons/p1/pedigree');
    request.flush(pedigree('p1', 'Root Name'));
    await harness.fixture.whenStable();
    harness.detectChanges();
    return { harness, el: harness.routeNativeElement as HTMLElement };
  }

  const boxes = (el: HTMLElement) => Array.from(el.querySelectorAll<HTMLElement>('.pedigree-box'));

  it('draws fifteen boxes with ancestors in their ahnentafel places', async () => {
    const { el } = await open();
    const all = boxes(el);
    expect(all.length).toBe(15);
    const filled = new Map([[1, 'Root Name'], [2, 'Father Name'], [3, 'Mother Name'], [5, 'Maternal Grandfather']]);
    all.forEach((box, index) => {
      const number = index + 1;
      const name = filled.get(number);
      if (name) {
        expect(box.querySelector('button')?.textContent).toContain(name);
      } else {
        expect(box.querySelector('button')).toBeNull();
        expect(box.textContent?.trim()).toBe('-');
      }
    });
  });

  it('draws each ancestor as a SpartanNG button', async () => {
    const { el } = await open();
    const all = boxes(el);
    const filled = [0, 1, 2, 4];
    all.forEach((box, index) => {
      const buttons = box.querySelectorAll('button');
      if (filled.includes(index)) {
        expect(buttons.length).toBe(1);
        expect(buttons[0].hasAttribute('hlmBtn')).toBe(true);
      } else {
        expect(buttons.length).toBe(0);
      }
    });
  });

  it("shows each ancestor's sex in plain words", async () => {
    const { el } = await open();
    const text = boxes(el)[1].textContent ?? '';
    expect(text).toContain('Male');
    expect(text).not.toContain('male');
  });

  it('calls a root with no name what their own page calls them, and says when the pedigree could not be loaded', async () => {
    const harness = await RouterTestingHarness.create('/trees/t1/persons/p1/pedigree');
    (await pendingRequest(http, '/api/trees/t1/persons/p1/pedigree')).flush({ rootPersonId: 'p1', slots: [slot(1, 'p1', null)] });
    await harness.fixture.whenStable();
    harness.detectChanges();
    const el = harness.routeNativeElement as HTMLElement;
    expect(el.querySelector('h1')?.textContent).toContain('Pedigree of Unnamed person');
    expect(el.querySelector('.pedigree-box button')?.textContent).toContain('Unnamed person');

    await harness.navigateByUrl('/trees/t1/persons/p9/pedigree');
    (await pendingRequest(http, '/api/trees/t1/persons/p9/pedigree')).flush('down', { status: 500, statusText: 'Server Error' });
    await harness.fixture.whenStable();
    harness.detectChanges();
    expect(el.querySelector('[role="alert"]')?.textContent).toContain('Could not load this page. Try again.');
  });

  it('re-roots on the clicked person', async () => {
    const { harness, el } = await open();
    boxes(el)[4].querySelector('button')!.click();
    const request = await pendingRequest(http, '/api/trees/t1/persons/p5/pedigree');
    expect(TestBed.inject(Router).url).toBe('/trees/t1/persons/p5/pedigree');
    request.flush(pedigree('p5', 'Maternal Grandfather'));
    await harness.fixture.whenStable();
    harness.detectChanges();
    expect(boxes(el)[0].querySelector('button')?.textContent).toContain('Maternal Grandfather');
  });

  it('links extra parents and the root to person pages', async () => {
    const { el } = await open();
    const more = boxes(el)[2].querySelector('a');
    expect(more?.textContent).toContain('+1 more');
    expect(more?.getAttribute('href')).toBe('/trees/t1/persons/p3');
    const rootLink = el.querySelector('h1 a');
    expect(rootLink?.textContent).toContain('Root Name');
    expect(rootLink?.getAttribute('href')).toBe('/trees/t1/persons/p1');
  });
});
