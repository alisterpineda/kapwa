import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { CitationPage } from './citation.page';
import { CitationView, CitedConclusionView, EntryNameView, PersonView } from '../core/models';
import { dialogDrawn, findButton, noContent, typeInto } from '../testing/dialog';
import { pendingRequest } from '../testing/http';

const url = '/api/citations/cit1';

const named = (personId: string, name: string) => ({ personId, sex: 'male', untrusted: { nameAsWritten: name } });

function entryName(id: string, nameAsWritten: string | null, description: string | null, person: EntryNameView['person']): EntryNameView {
  return { id, position: 0, untrusted: { nameAsWritten, description }, person };
}

function cite(id: string, targetType: string, targetId: string, overrides: Partial<CitedConclusionView> = {}): CitedConclusionView {
  return {
    citationLinkId: id,
    position: 0,
    targetType,
    targetId,
    conclusionType: targetType === 'fact' ? 'baptism' : 'parent_child',
    targetDeleted: false,
    persons: [],
    untrusted: { quote: null, note: null, sourceTitle: null },
    ...overrides,
  };
}

function citation(overrides: Partial<CitationView> = {}): CitationView {
  return {
    id: 'cit1',
    version: 1,
    source: {
      id: 'src1',
      derivedFromSourceId: null,
      untrusted: { title: 'Libro de bautismos', repositoryName: 'Archivo Diocesano', notes: null },
    },
    folioSide: 'verso',
    accessDate: null,
    untrusted: { book: null, folio: '12', entryNumber: '112', film: null, imageNumber: null, url: 'https://example.org/x', notes: null },
    media: [],
    externalIds: [],
    names: [],
    cites: [],
    ...overrides,
  };
}

function residenceFact(date: string): PersonView['facts'][number] {
  return {
    id: 'f1',
    type: 'residence',
    kind: 'event',
    untrusted: { value: 'Calle Real', dateAsWritten: date, placeAsWritten: null },
    date: { normalized: date, sortDate: '1914-11-17', qualifier: 'exact', calendar: 'gregorian' },
    participants: [],
    order: 0,
    unsourced: false,
    citations: [],
  };
}

function personWith(facts: PersonView['facts']): PersonView {
  return { id: 'p1', sex: 'male', livingStatus: 'deceased', version: 1, names: [], facts, relationships: [], externalIds: [], entries: [] };
}

describe('CitationPage', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([{ path: 'citations/:citationId', component: CitationPage }]),
      ],
    });
    http = TestBed.inject(HttpTestingController);
  });

  async function open(body: CitationView | null): Promise<HTMLElement> {
    const harness = await RouterTestingHarness.create('/citations/cit1');
    const request = await pendingRequest(http, url);
    if (body) {
      request.flush(body);
    } else {
      request.flush({ code: 'citation_not_found', message: 'no' }, { status: 404, statusText: 'Not Found' });
    }
    await harness.fixture.whenStable();
    harness.detectChanges();
    return harness.routeNativeElement as HTMLElement;
  }

  const hrefs = (el: Element) =>
    Array.from(el.querySelectorAll('a')).map((a) => a.getAttribute('href'));
  const text = (el: Element, selector: string) => el.querySelector(selector)!.textContent ?? '';

  it('shows each name with its description and its person or not linked', async () => {
    const el = await open(
      citation({
        names: [
          entryName('n1', 'Juan Krus', 'niño', { personId: 'p1', sex: 'male', untrusted: { nameAsWritten: 'Juan Cruz' } }),
          entryName('n2', 'Pedro Echavez', 'padrino', null),
          entryName('n3', null, null, null),
        ],
      }),
    );
    const names = el.querySelectorAll('.entry-name');
    expect(names[0].textContent).toContain('Juan Krus');
    expect(names[0].textContent).toContain('niño');
    expect(names[0].textContent).toContain('entry_name n1');
    expect(names[0].textContent!.replace(/\s+/g, ' ')).toContain('niño entry_name n1');
    expect(hrefs(names[0])).toEqual(['/persons/p1']);
    expect(names[1].textContent).toContain('padrino');
    expect(names[1].textContent).toContain('not linked');
    expect(names[1].querySelector('a')).toBeNull();
    expect(names[2].textContent).toContain('name not transcribed');
  });

  it('shows the register\'s notes and the entry\'s notes', async () => {
    const base = citation();
    const el = await open(
      citation({
        source: { ...base.source, untrusted: { ...base.source.untrusted, notes: 'Parish: A\nProvince: B' } },
        untrusted: { ...base.untrusted, notes: 'Fee: 1' },
      }),
    );
    expect(text(el, '.source-notes')).toContain('Parish: A');
    expect(text(el, '.source-notes')).toContain('Province: B');
    expect(text(el, '.citation-notes')).toContain('Fee: 1');
  });

  it('shows the facts and relationships that cite the entry with their people and quoted words', async () => {
    const el = await open(
      citation({
        cites: [
          cite('l1', 'fact', 'f1', { persons: [named('p1', 'Juan Cruz')], untrusted: { quote: 'bautizó', note: null, sourceTitle: null } }),
          cite('l2', 'relationship', 'r1', { persons: [named('p2', 'Luis Cruz'), named('p1', 'Juan Cruz')], untrusted: { quote: 'hijo de', note: 'clear', sourceTitle: null } }),
          cite('l3', 'fact', 'f2', { targetDeleted: true, conclusionType: null }),
          cite('l4', 'relationship', 'r2', { targetDeleted: true, conclusionType: null }),
        ],
      }),
    );
    expect(hrefs(el.querySelector('#link-l1')!)).toEqual(['/persons/p1#fact-f1']);
    expect(text(el, '#link-l1')).toContain('Baptism');
    expect(text(el, '#link-l1')).toContain('"bautizó"');
    expect(hrefs(el.querySelector('#link-l2')!)).toEqual([
      '/persons/p2#relationship-r1',
      '/persons/p1#relationship-r1',
    ]);
    expect(text(el, '#link-l2')).toContain('"hijo de"');
    expect(text(el, '#link-l2')).toContain('clear');
    expect(text(el, '#link-l2').replace(/\s+/g, ' ')).toContain('Juan Cruz "hijo de" clear');
    expect(text(el, '#link-l3')).toContain('cites a deleted fact');
    expect(el.querySelector('#link-l3 a')).toBeNull();
    expect(text(el, '#link-l4')).toContain('cites a deleted relationship');
  });

  it('says who is whose parent and names facts in plain words', async () => {
    const person = (id: string, name: string, sex: string | null) => ({ personId: id, sex, untrusted: { nameAsWritten: name } });
    const el = await open(
      citation({
        cites: [
          cite('l1', 'relationship', 'r1', { conclusionType: 'parent_child', persons: [person('p2', 'Agustin Alagon', 'male'), person('p1', 'Antonio Alagon', 'male')] }),
          cite('l2', 'relationship', 'r2', { conclusionType: 'parent_child', persons: [person('p3', 'Eleuterio Alagon', 'unknown'), person('p1', 'Antonio Alagon', 'male')] }),
          cite('l3', 'relationship', 'r3', { conclusionType: 'couple', persons: [person('p1', 'Antonio Alagon', 'male'), person('p4', 'Aleja Ramasola', 'female')] }),
          cite('l4', 'fact', 'f1', { conclusionType: 'marital_status', persons: [person('p1', 'Antonio Alagon', 'male')] }),
          cite('l5', 'relationship', 'r4', { conclusionType: 'parent_child', persons: [person('p5', 'Tomasa Molina', 'female'), person('p1', 'Antonio Alagon', 'male')] }),
        ],
      }),
    );
    const squash = (selector: string) => text(el, selector).replace(/\s+/g, ' ').trim();
    expect(squash('#link-l1')).toContain('Agustin Alagon, father of Antonio Alagon');
    expect(squash('#link-l2')).toContain('Eleuterio Alagon, parent of Antonio Alagon');
    expect(squash('#link-l5')).toContain('Tomasa Molina, mother of Antonio Alagon');
    expect(squash('#link-l3')).toContain('Antonio Alagon and Aleja Ramasola, spouses');
    expect(squash('#link-l4')).toContain('Marital status:');
    expect(hrefs(el.querySelector('#link-l1')!)).toEqual([
      '/persons/p2#relationship-r1',
      '/persons/p1#relationship-r1',
    ]);
    const clone = el.cloneNode(true) as HTMLElement;
    clone.querySelectorAll('app-record-ref').forEach((r) => r.remove());
    const rest = clone.textContent ?? '';
    expect(rest).not.toContain('parent_child');
    expect(rest).not.toMatch(/[a-z]_[a-z]/);
  });

  it('puts the image beside the entry\'s details', async () => {
    const el = await open(
      citation({
        names: [
          entryName('n1', 'Juan Krus', null, { personId: 'p1', sex: 'male', untrusted: { nameAsWritten: 'Juan Cruz' } }),
          entryName('n2', 'Pedro Echavez', null, null),
        ],
        cites: [cite('l1', 'fact', 'f1')],
      }),
    );
    const layout = el.querySelector('.citation-layout')!;
    expect(layout.children.length).toBe(2);
    const [image, details] = Array.from(layout.children);
    expect(image.querySelector('app-image-viewer')).not.toBeNull();
    expect(details.querySelector('.locator')).not.toBeNull();
    expect(details.querySelectorAll('.entry-name').length).toBe(2);
    expect(details.querySelectorAll('[id^="link-"]').length).toBe(1);
    expect(el.querySelectorAll('.entry-name').length).toBe(2);
  });

  it('shows the locator fields that have a value', async () => {
    const el = await open(citation());
    const entry = Array.from(el.querySelectorAll('.locator dt')).find((dt) => dt.textContent === 'Entry')!;
    expect(entry.nextElementSibling!.textContent).toContain('112');
    expect(el.querySelector('.locator')!.textContent).not.toContain('Book');
    expect(el.querySelector('.locator')!.textContent).toContain('https://example.org/x');
    expect(el.querySelector('.locator a')).toBeNull();
  });

  it('shows the source and repository', async () => {
    const el = await open(citation());
    expect(text(el, 'h1')).toContain('Libro de bautismos');
    expect(el.textContent).toContain('Archivo Diocesano');
  });

  it('shows a message for an unknown citation', async () => {
    const el = await open(null);
    expect(el.textContent).toContain('No such citation.');
  });
  describe('editing what the entry cites', () => {
    const buttonIn = findButton;

    const dialogs = 'app-fact-dialog, app-confirm-dialog, app-citation-link-dialog, app-relationship-dialog';
    const dialog = () => document.body.querySelector(dialogs);
    const settle = (): Promise<void> => dialogDrawn(dialogs);

    const type = typeInto;

    const citedFact = () =>
      citation({ cites: [cite('l1', 'fact', 'f1', { conclusionType: 'residence', persons: [named('p1', 'Juan Cruz')] })] });

    afterEach(() => {
      document.body.querySelectorAll('.cdk-overlay-container').forEach((c) => (c.innerHTML = ''));
    });

    it('edits a fact the entry cites with the values the person\'s page holds', async () => {
      const el = await open(citedFact());
      buttonIn(el.querySelector('#link-l1')!, 'Edit')!.click();
      (await pendingRequest(http, '/api/persons/p1')).flush(personWith([residenceFact('17 Nov 1914')]));
      await settle();
      expect(document.body.querySelector<HTMLInputElement>('#fact-date')!.value).toBe('17 Nov 1914');
      type('#fact-date', '18 Nov 1914');
      document.body.querySelector<HTMLButtonElement>('app-fact-dialog button[type="submit"]')!.click();
      const put = http.expectOne('/api/facts/f1');
      expect(put.request.method).toBe('PUT');
      expect(put.request.body.date).toBe('18 Nov 1914');
      put.flush(null, noContent);
      (await pendingRequest(http, url)).flush(citedFact());
    });

    it('says the record could not be loaded and opens no dialog when the person fails to load', async () => {
      const el = await open(citedFact());
      buttonIn(el.querySelector('#link-l1')!, 'Edit')!.click();
      (await pendingRequest(http, '/api/persons/p1')).flush('down', { status: 500, statusText: 'Server Error' });
      await new Promise((resolve) => setTimeout(resolve));
      TestBed.tick();
      expect(dialog()).toBeNull();
      expect(el.querySelector('[role="alert"]')?.textContent).toContain('could not be loaded');
    });

    it('removes the fact, not only its citation, when asked', async () => {
      const el = await open(citedFact());
      buttonIn(el.querySelector('#link-l1')!, 'Remove')!.click();
      await settle();
      http.expectNone('/api/facts/f1');
      buttonIn(document.body.querySelector('app-confirm-dialog')!, 'Remove')!.click();
      const del = await pendingRequest(http, '/api/facts/f1');
      expect(del.request.method).toBe('DELETE');
      del.flush(null, noContent);
      (await pendingRequest(http, url)).flush(citation());
    });

    it('removes only the citation link', async () => {
      const el = await open(citedFact());
      buttonIn(el.querySelector('#link-l1')!, 'Remove citation')!.click();
      await settle();
      http.expectNone('/api/citation-links/l1');
      buttonIn(document.body.querySelector('app-confirm-dialog')!, 'Remove')!.click();
      const del = await pendingRequest(http, '/api/citation-links/l1');
      expect(del.request.method).toBe('DELETE');
      del.flush(null, noContent);
      (await pendingRequest(http, url)).flush(citation());
    });

    it('edits the quoted words of the link', async () => {
      const el = await open(citedFact());
      buttonIn(el.querySelector('#link-l1')!, 'Edit quote')!.click();
      await settle();
      type('#citation-link-quote', 'vive en');
      document.body.querySelector<HTMLButtonElement>('app-citation-link-dialog button[type="submit"]')!.click();
      const put = http.expectOne('/api/citation-links/l1');
      expect(put.request.body.quote).toBe('vive en');
    });

    it('offers only to remove the citation of a deleted fact', async () => {
      const el = await open(
        citation({ cites: [cite('l3', 'fact', 'f2', { targetDeleted: true, conclusionType: null })] }),
      );
      const names = Array.from(el.querySelectorAll('#link-l3 button')).map((b) => b.textContent?.trim());
      expect(names).toEqual(['Remove citation']);
    });
  });
});
