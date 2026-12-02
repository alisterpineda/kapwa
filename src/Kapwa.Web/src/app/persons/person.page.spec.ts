import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { PersonPage } from './person.page';
import { PersonView, SupportView } from '../core/models';
import { pendingRequest } from '../testing/http';

const url = '/api/trees/t1/persons/p1';

function support(claimId: string, citationId: string, overrides: Partial<SupportView> = {}): SupportView {
  return {
    supportLinkId: `s-${claimId}`,
    claimId,
    claimType: 'baptism',
    stance: 'supports',
    note: null,
    citationId,
    sourceId: `src-${citationId}`,
    untrusted: { value: null, dateAsWritten: null, placeAsWritten: null, informant: null, sourceTitle: `Libro ${citationId}` },
    needsReview: false,
    ...overrides,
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
          { personId: 'p9', role: 'godparent', principal: false, untrusted: { roleAsWritten: 'padrino', nameAsWritten: 'Pedro' } },
        ],
        support: [support('c1', 'cit1', { needsReview: true })],
        order: 0,
        unsourced: false,
      },
      {
        id: 'f2',
        type: 'birth',
        kind: 'event',
        untrusted: { value: null, dateAsWritten: null, placeAsWritten: null },
        participants: [],
        support: [],
        order: 1,
        unsourced: true,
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
        support: [support('c2', 'cit2', { claimType: 'parent_child', stance: 'contradicts' })],
        order: 0,
        unsourced: false,
      },
    ],
    recordPersons: [
      {
        recordPersonId: 'rp1',
        citationId: 'cit1',
        identityLinkId: 'il1',
        confidence: 'high',
        reasoning: 'same parents',
        untrusted: { nameAsWritten: 'Juan Krus', sourceTitle: 'Libro cit1' },
        sourceId: 'src-cit1',
      },
    ],
    externalIds: [{ system: 'familysearch', untrusted: { value: 'ABCD-123' } }],
    rejectedRecordPersons: [
      {
        recordPersonId: 'rp3',
        citationId: 'cit3',
        identityLinkId: 'il3',
        confidence: 'low',
        reasoning: 'different age',
        untrusted: { nameAsWritten: 'Juan Cruz Sr', sourceTitle: 'Libro cit3' },
        sourceId: 'src-cit3',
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

  it('links each supporting claim and record name to its citation', async () => {
    const el = await open(person());
    expect(hrefs(el.querySelector('#fact-f1')!)).toContain('/trees/t1/citations/cit1#claim-c1');
    expect(hrefs(el.querySelector('#relationship-r1')!)).toContain('/trees/t1/citations/cit2#claim-c2');
    const names = el.querySelector('.record-names')!;
    expect(hrefs(names)).toEqual(['/trees/t1/citations/cit1']);
  });

  it('marks unsourced, contradicting and needs-review evidence', async () => {
    const el = await open(person());
    const has = (selector: string, text: string) =>
      (el.querySelector(selector)!.textContent ?? '').includes(text);
    expect(has('#fact-f2', 'unsourced')).toBe(true);
    expect(has('#fact-f1', 'unsourced')).toBe(false);
    expect(has('#relationship-r1', 'unsourced')).toBe(false);
    expect(has('#fact-f1', 'needs review')).toBe(true);
    expect(has('#fact-f2', 'needs review')).toBe(false);
    expect(has('#relationship-r1', 'needs review')).toBe(false);
    expect(has('#relationship-r1', 'contradicts')).toBe(true);
    expect(has('#fact-f1', 'contradicts')).toBe(false);
  });

  it('lists rejected matches apart and omits the section when there are none', async () => {
    const el = await open(person());
    const section = el.querySelector('.rejected-matches')!;
    expect(section.textContent).toContain('Rejected matches');
    expect(section.textContent).toContain('Juan Cruz Sr');
    expect(hrefs(section)).toEqual(['/trees/t1/citations/cit3']);
  });

  it('omits the rejected matches section when there are none', async () => {
    const el = await open(person({ rejectedRecordPersons: [] }));
    expect(el.textContent).not.toContain('Rejected matches');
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

  it('states the stance of each supporting claim', async () => {
    const el = await open(person());
    expect(el.querySelector('#fact-f1 .support')!.textContent).toContain('supports');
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
