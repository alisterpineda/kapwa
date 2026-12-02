import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { CitationPage } from './citation.page';
import { CitationView, CitedConclusionView, EntryNameView } from '../core/models';
import { pendingRequest } from '../testing/http';

const url = '/api/trees/t1/citations/cit1';

const named = (personId: string, name: string) => ({ personId, untrusted: { nameAsWritten: name } });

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
      templateKey: null,
      derivedFromSourceId: null,
      untrusted: { title: 'Libro de bautismos', repositoryName: 'Archivo Diocesano', fields: null, notes: null },
    },
    folioSide: 'verso',
    accessDate: null,
    templateKey: null,
    templateVersion: null,
    untrusted: { book: null, folio: '12', entryNumber: '112', film: null, imageNumber: null, url: 'https://example.org/x', fields: null, notes: null },
    media: [],
    externalIds: [],
    names: [],
    cites: [],
    ...overrides,
  };
}

describe('CitationPage', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([{ path: 'trees/:treeId/citations/:citationId', component: CitationPage }]),
      ],
    });
    http = TestBed.inject(HttpTestingController);
  });

  async function open(body: CitationView | null): Promise<HTMLElement> {
    const harness = await RouterTestingHarness.create('/trees/t1/citations/cit1');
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
          entryName('n1', 'Juan Krus', 'niño', { personId: 'p1', untrusted: { nameAsWritten: 'Juan Cruz' } }),
          entryName('n2', 'Pedro Echavez', 'padrino', null),
          entryName('n3', null, null, null),
        ],
      }),
    );
    const names = el.querySelectorAll('.entry-name');
    expect(names[0].textContent).toContain('Juan Krus');
    expect(names[0].textContent).toContain('niño');
    expect(names[0].textContent).toContain('entry_name n1');
    expect(hrefs(names[0])).toEqual(['/trees/t1/persons/p1']);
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
    expect(hrefs(el.querySelector('#link-l1')!)).toEqual(['/trees/t1/persons/p1#fact-f1']);
    expect(text(el, '#link-l1')).toContain('baptism');
    expect(text(el, '#link-l1')).toContain('"bautizó"');
    expect(hrefs(el.querySelector('#link-l2')!)).toEqual([
      '/trees/t1/persons/p2#relationship-r1',
      '/trees/t1/persons/p1#relationship-r1',
    ]);
    expect(text(el, '#link-l2')).toContain('"hijo de"');
    expect(text(el, '#link-l2')).toContain('clear');
    expect(text(el, '#link-l3')).toContain('cites a deleted fact');
    expect(el.querySelector('#link-l3 a')).toBeNull();
    expect(text(el, '#link-l4')).toContain('cites a deleted relationship');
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
});
