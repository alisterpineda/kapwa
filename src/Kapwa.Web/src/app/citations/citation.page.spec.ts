import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { CitationPage } from './citation.page';
import { CitationClaimView, CitationView, ClaimSupportView } from '../core/models';
import { pendingRequest } from '../testing/http';

const url = '/api/trees/t1/citations/cit1';

function claim(id: string, supports: ClaimSupportView[], overrides: Partial<CitationClaimView> = {}): CitationClaimView {
  return {
    id,
    position: 0,
    type: 'baptism',
    quality: 'original',
    untrusted: { value: null, dateAsWritten: '3 Mar 1917', placeAsWritten: 'Manila', informant: null, sourceTitle: null },
    participants: [
      { recordPersonId: 'rp1', role: 'child', principal: true, untrusted: { roleAsWritten: 'bautizado', nameAsWritten: 'Juan Krus' } },
    ],
    supports,
    ...overrides,
  };
}

function support(id: string, targetType: string, targetId: string, overrides: Partial<ClaimSupportView> = {}): ClaimSupportView {
  return {
    supportLinkId: id,
    targetType,
    targetId,
    stance: 'supports',
    note: null,
    targetDeleted: false,
    needsReview: false,
    conclusionType: targetType === 'fact' ? 'baptism' : 'parent_child',
    persons: [],
    ...overrides,
  };
}

const named = (personId: string, name: string) => ({ personId, untrusted: { nameAsWritten: name } });

function citation(overrides: Partial<CitationView> = {}): CitationView {
  return {
    id: 'cit1',
    version: 1,
    source: {
      id: 'src1',
      templateKey: null,
      derivedFromSourceId: null,
      untrusted: { title: 'Libro de bautismos', repositoryName: 'Archivo Diocesano', fields: '{"volume":"IV"}', notes: null },
    },
    folioSide: 'verso',
    accessDate: null,
    templateKey: null,
    templateVersion: null,
    untrusted: { book: null, folio: '12', entryNumber: '112', film: null, imageNumber: null, url: 'https://example.org/x', fields: '{"page":"7"}', notes: null },
    recordPersons: [
      {
        id: 'rp1',
        position: 0,
        untrusted: { nameAsWritten: 'Juan Krus' },
        links: [{ identityLinkId: 'il1', personId: 'p1', status: 'asserted', confidence: 'high', reasoning: 'same parents', untrusted: { nameAsWritten: 'Juan Cruz' } }],
      },
      {
        id: 'rp2',
        position: 1,
        untrusted: { nameAsWritten: 'Luis Cruz' },
        links: [
          { identityLinkId: 'il2', personId: 'p4', status: 'asserted', confidence: 'medium', reasoning: null, untrusted: { nameAsWritten: 'Luis Cruz Sr' } },
          { identityLinkId: 'il3', personId: 'p3', status: 'rejected', confidence: 'low', reasoning: 'too young', untrusted: { nameAsWritten: 'Luis Cruz Jr' } },
        ],
      },
      { id: 'rp3', position: 2, untrusted: { nameAsWritten: null }, links: [] },
    ],
    claims: [
      claim('c1', [support('s1', 'fact', 'f1', { persons: [named('p1', 'Juan Cruz')] })]),
      claim('c2', [support('s2', 'relationship', 'r1', { needsReview: true, persons: [named('p2', 'Luis Cruz'), named('p1', 'Juan Cruz')] })], { type: 'parent_child' }),
      claim('c3', [support('s3', 'relationship', 'r2', { targetDeleted: true, conclusionType: null })]),
      claim('c4', []),
    ],
    media: [],
    externalIds: [],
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

  it('links each record-person and supported conclusion back to its person', async () => {
    const el = await open(citation());
    const people = el.querySelectorAll('.record-person');
    expect(hrefs(people[0])).toEqual(['/trees/t1/persons/p1']);
    expect(hrefs(el.querySelector('#claim-c1')!)).toContain('/trees/t1/persons/p1#fact-f1');
    const c2 = hrefs(el.querySelector('#claim-c2')!);
    expect(c2).toContain('/trees/t1/persons/p2#relationship-r1');
    expect(c2).toContain('/trees/t1/persons/p1#relationship-r1');
  });

  it('shows rejected, unlinked, deleted and unpromoted states', async () => {
    const el = await open(citation());
    const people = el.querySelectorAll('.record-person');
    expect(people[1].querySelector('.rejected')!.textContent).toContain('not');
    expect(hrefs(people[1].querySelector('.rejected')!)).toEqual(['/trees/t1/persons/p3']);
    expect(people[2].textContent).toContain('not linked');
    expect(people[2].textContent).toContain('name not transcribed');
    expect(text(el, '#claim-c1')).not.toContain('needs review');
    expect(text(el, '#claim-c2')).toContain('needs review');
    expect(text(el, '#claim-c3')).toContain('supports a deleted relationship');
    expect(el.querySelector('#claim-c3 a')).toBeNull();
    expect(text(el, '#claim-c4')).toContain('not promoted');
  });

  it('shows the locator fields that have a value', async () => {
    const el = await open(citation());
    const entry = Array.from(el.querySelectorAll('.locator dt')).find((dt) => dt.textContent === 'Entry')!;
    expect(entry.nextElementSibling!.textContent).toContain('112');
    expect(el.querySelector('.locator')!.textContent).not.toContain('Book');
    expect(el.querySelector('.locator')!.textContent).toContain('https://example.org/x');
    expect(el.querySelector('.locator a')).toBeNull();
  });

  it('shows the source, repository and template fields', async () => {
    const el = await open(citation());
    expect(text(el, 'h1')).toContain('Libro de bautismos');
    expect(el.textContent).toContain('Archivo Diocesano');
    expect(el.textContent).toContain('volume');
    expect(el.textContent).toContain('IV');
    expect(el.textContent).toContain('page');
  });

  it('shows a message for an unknown citation', async () => {
    const el = await open(null);
    expect(el.textContent).toContain('No such citation.');
  });

  it('shows each claim date as the record wrote it', async () => {
    const dated = claim('c9', [], {
      untrusted: { value: null, dateAsWritten: 'a tres de Marzo', placeAsWritten: null, informant: null, sourceTitle: null },
      date: { normalized: '1917-03-03', sortDate: '1917-03-03', qualifier: 'exact', calendar: 'gregorian' },
    });
    const el = await open(citation({ claims: [dated] }));
    expect(text(el, '#claim-c9')).toContain('a tres de Marzo');
    expect(text(el, '#claim-c9')).not.toContain('1917-03-03');
  });
});
