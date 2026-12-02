import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { PersonPage } from './person.page';
import { CitationLinkView, PersonView } from '../core/models';
import { pendingRequest } from '../testing/http';

const url = '/api/trees/t1/persons/p1';

function link(id: string, citationId: string, overrides: Partial<CitationLinkView['untrusted']> = {}): CitationLinkView {
  return {
    citationLinkId: id,
    citationId,
    sourceId: `src-${citationId}`,
    untrusted: { quote: null, note: null, sourceTitle: `Libro ${citationId}`, ...overrides },
  };
}

function person(overrides: Partial<PersonView> = {}): PersonView {
  return {
    id: 'p1',
    sex: 'male',
    livingStatus: 'deceased',
    version: 1,
    names: [
      {
        id: 'n1',
        order: 0,
        untrusted: { nameAsWritten: 'Juan Cruz' },
        sortKey: 'cruz juan',
        parts: [{ type: 'given', untrusted: { value: 'Juan' } }],
      },
    ],
    facts: [
      {
        id: 'f1',
        type: 'baptism',
        kind: 'event',
        untrusted: { value: null, dateAsWritten: '3 Mar 1917', placeAsWritten: 'Manila' },
        participants: [
          { personId: 'p9', role: 'child', untrusted: { roleAsWritten: 'padrino', nameAsWritten: 'Pedro' } },
        ],
        order: 0,
        unsourced: false,
        citations: [
          link('l1', 'cit1', { quote: 'bautizado ayer', note: 'page 2' }),
          link('l2', 'cit4'),
        ],
      },
      {
        id: 'f2',
        type: 'birth',
        kind: 'event',
        untrusted: { value: null, dateAsWritten: null, placeAsWritten: null },
        participants: [],
        order: 1,
        unsourced: true,
        citations: [],
      },
    ],
    relationships: [
      {
        id: 'r1',
        kind: 'parent_child',
        relationshipType: 'biological',
        status: null,
        role: 'parent',
        otherPerson: { personId: 'p2', untrusted: { nameAsWritten: 'Luis Cruz' } },
        order: 0,
        unsourced: false,
        citations: [link('l3', 'cit2')],
      },
    ],
    externalIds: [{ system: 'familysearch', untrusted: { value: 'ABCD-123' } }],
    entries: [
      {
        entryNameId: 'en1',
        citationId: 'cit1',
        sourceId: 'src-cit1',
        untrusted: { nameAsWritten: 'Juan Krus', description: 'padrino', sourceTitle: 'Libro cit1' },
      },
      {
        entryNameId: 'en2',
        citationId: 'cit3',
        sourceId: 'src-cit3',
        untrusted: { nameAsWritten: 'Juan Cruz Sr', description: null, sourceTitle: 'Libro cit3' },
      },
    ],
    ...overrides,
  };
}

describe('PersonPage', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([{ path: 'trees/:treeId/persons/:personId', component: PersonPage }]),
      ],
    });
    http = TestBed.inject(HttpTestingController);
  });

  async function open(body: PersonView | null): Promise<HTMLElement> {
    const harness = await RouterTestingHarness.create('/trees/t1/persons/p1');
    const request = await pendingRequest(http, url);
    if (body) {
      request.flush(body);
    } else {
      request.flush({ code: 'person_not_found', message: 'no' }, { status: 404, statusText: 'Not Found' });
    }
    await harness.fixture.whenStable();
    harness.detectChanges();
    return harness.routeNativeElement as HTMLElement;
  }

  const hrefs = (el: Element) =>
    Array.from(el.querySelectorAll('a')).map((a) => a.getAttribute('href'));

  it('shows each fact and relationship with the entries it cites and their quoted words', async () => {
    const el = await open(person());
    const fact = el.querySelector('#fact-f1')!;
    expect(hrefs(fact)).toContain('/trees/t1/citations/cit1#link-l1');
    expect(hrefs(fact)).toContain('/trees/t1/citations/cit4#link-l2');
    expect(fact.textContent).toContain('Libro cit1');
    expect(fact.textContent).toContain('Libro cit4');
    expect(fact.textContent).toContain('"bautizado ayer"');
    expect(fact.textContent).toContain('page 2');
    expect(fact.textContent).not.toContain('unsourced');
    expect(hrefs(el.querySelector('#relationship-r1')!)).toContain('/trees/t1/citations/cit2#link-l3');

    const unsourced = el.querySelector('#fact-f2')!;
    expect(unsourced.textContent).toContain('unsourced');
    expect(unsourced.querySelector('ul.citations')).toBeNull();
  });

  it('lists the entries that name the person', async () => {
    const el = await open(person());
    const named = el.querySelector('.named-in')!;
    expect(named.textContent).toContain('Juan Krus');
    expect(named.textContent).toContain('padrino');
    expect(named.textContent).toContain('Libro cit1');
    expect(named.textContent).toContain('Juan Cruz Sr');
    expect(named.textContent).toContain('Libro cit3');
    expect(hrefs(named)).toEqual(['/trees/t1/citations/cit1', '/trees/t1/citations/cit3']);
  });

  it('gives an entry whose name was not transcribed a link that can be read', async () => {
    const entry = {
      entryNameId: 'en9',
      citationId: 'cit9',
      sourceId: 'src-cit9',
      untrusted: { nameAsWritten: null, description: 'padrino', sourceTitle: 'Libro cit9' },
    };
    const el = await open(person({ entries: [entry] }));
    expect(el.querySelector('.named-in a')!.textContent).toBe('name not transcribed');
  });

  it('says none yet when no entry names the person', async () => {
    const el = await open(person({ entries: [] }));
    expect(el.querySelector('.named-in')).toBeNull();
    expect(el.textContent).toContain('none yet');
  });

  it('shows a message for an unknown person', async () => {
    const el = await open(null);
    expect(el.textContent).toContain('No such person.');
  });

  it('links participants and the other person to their person pages', async () => {
    const el = await open(person());
    expect(hrefs(el.querySelector('#fact-f1')!)).toContain('/trees/t1/persons/p9');
    expect(hrefs(el.querySelector('#relationship-r1')!)).toContain('/trees/t1/persons/p2');
  });

  it('still loads the next person after a load fails', async () => {
    const harness = await RouterTestingHarness.create('/trees/t1/persons/p1');
    (await pendingRequest(http, url)).flush('down', { status: 500, statusText: 'Server Error' });
    await harness.fixture.whenStable();

    await harness.navigateByUrl('/trees/t1/persons/p2');
    (await pendingRequest(http, '/api/trees/t1/persons/p2')).flush(person({ id: 'p2' }));
    await harness.fixture.whenStable();
    harness.detectChanges();
    expect((harness.routeNativeElement as HTMLElement).textContent).toContain('Juan Cruz');
  });
});
