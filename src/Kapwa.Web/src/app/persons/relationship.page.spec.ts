import '../testing/layout';
import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Router, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { routes } from '../app.routes';
import { KinshipConnectionView, KinshipStepView, KinshipView, PersonView, RelatedPersonView, SearchHit } from '../core/models';
import { findButton } from '../testing/dialog';
import { openRequest, pendingRequest } from '../testing/http';
import { personView } from '../testing/person';

const nora = personView('p1', 'Nora Ellis');
const mabel = personView('p2', 'Mabel Whitlock');

function related(personId: string, name: string): RelatedPersonView {
  return { personId, sex: 'female', untrusted: { nameAsWritten: name }, life: null };
}

const names: Record<string, string> = { p1: 'Nora Ellis', p2: 'Mabel Whitlock', p3: 'Mabel Hale' };

/** The answer for two people, related as `kin` says, or not at all without it. */
function kinship(personId: string, otherPersonId: string, kin: string | null): KinshipView {
  return {
    personId,
    otherPersonId,
    people: [related(personId, names[personId]), related(otherPersonId, names[otherPersonId])],
    connections: kin ? [{ kin, ancestorIds: [], toPerson: [], toOther: [], couple: null }] : [],
    more: 0,
  };
}

function hit(id: string, name: string): SearchHit {
  return { id, sex: 'female', lifeStatus: null, parentPlaceId: null, untrusted: { nameAsWritten: name, writtenAs: null, writtenInSourceTitle: null } };
}

const family: Record<string, string> = {
  ...names,
  e1: 'Edmund Whitlock',
  e2: 'Clara Whitlock',
  a1: 'Arthur Whitlock',
  j1: 'John Hale',
  m1: 'Mary Hale',
  c1: 'Rose Hale',
  c2: 'Anne Ellis',
};

function step(personId: string, ...parents: string[]): KinshipStepView {
  return {
    personId,
    links: parents.map((p) => ({ relationshipId: `${p}-${personId}`, parentPersonId: p, relationshipType: 'birth', status: null, unsourced: false })),
  };
}

function way(kin: string, more: Partial<KinshipConnectionView> = {}): KinshipConnectionView {
  return { kin, ancestorIds: [], toPerson: [], toOther: [], couple: null, ...more };
}

/** The answer for p1 and p2 with these connections, everyone in the family named. */
function ways(connections: KinshipConnectionView[], more = 0): KinshipView {
  const people = Object.entries(family).map(([id, name]) => related(id, name));
  return { personId: 'p1', otherPersonId: 'p2', people, connections, more };
}

describe('RelationshipPage', () => {
  let http: HttpTestingController;
  let harness: RouterTestingHarness;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter(routes)],
    });
    http = TestBed.inject(HttpTestingController);
  });

  const url = () => TestBed.inject(Router).url;
  const root = () => harness.routeNativeElement as HTMLElement;
  const textOf = (element: Element) => element.textContent!.replace(/\s+/g, ' ').trim();
  const heading = () => textOf(root().querySelector('h1')!);

  async function draw(): Promise<void> {
    await harness.fixture.whenStable();
    harness.detectChanges();
  }

  /** Opens `address` as a viewer, up to the read of p1. */
  async function visit(address: string): Promise<void> {
    harness = await RouterTestingHarness.create();
    const navigation = harness.navigateByUrl(address);
    (await pendingRequest(http, '/api/auth/me')).flush({ userId: 'u1', userName: 'viewer', role: 'viewer' });
    await navigation;
  }

  /** Opens the relationship page of p1 at `address` and answers the read of p1 with `answer`. */
  async function open(address = '/persons/p1/relationship', answer: PersonView = nora): Promise<void> {
    await visit(address);
    (await pendingRequest(http, '/api/persons/p1')).flush(answer);
    await draw();
  }

  const kinshipRequest = () => openRequest(http, (r) => r.url.endsWith('/kinship'));

  /** Opens the page of p1 and p2 and draws `answer` as how they are related. */
  async function compare(answer: KinshipView): Promise<void> {
    await open('/persons/p1/relationship?to=p2');
    (await kinshipRequest()).flush(answer);
    await draw();
  }

  it('asks whom to compare, then says how they are related and keeps both in the address', async () => {
    await open();
    expect(heading()).toBe('How is someone related to Nora Ellis?');
    http.expectNone((r) => r.url.endsWith('/kinship'));

    const box = root().querySelector<HTMLInputElement>('#person-picker-search')!;
    box.value = 'Mabel';
    findButton(root(), 'Search')!.click();
    (await openRequest(http, (r) => r.url === '/api/search')).flush({
      kind: 'person',
      truncated: false,
      results: [hit('p1', 'Nora Ellis'), hit('p2', 'Mabel Whitlock')],
    });
    await draw();
    const hits = Array.from(root().querySelectorAll<HTMLButtonElement>('button.hit'));
    expect(hits.map(textOf)).toEqual(['Mabel Whitlock']);
    expect(findButton(root(), 'New person')).toBeUndefined();

    hits[0].click();
    const request = await kinshipRequest();
    expect(url()).toBe('/persons/p1/relationship?to=p2');
    expect(request.request.urlWithParams).toBe('/api/persons/p1/kinship?to=p2');
    request.flush(kinship('p1', 'p2', "great-uncle's wife"));
    await draw();
    expect(heading()).toBe("Mabel Whitlock is Nora Ellis's great-uncle's wife");
    expect(root().querySelector('app-person-picker')).toBeNull();

    findButton(root(), 'Choose someone else')!.click();
    await vi.waitFor(() => expect(url()).toBe('/persons/p1/relationship'));
    await draw();
    expect(heading()).toBe('How is someone related to Nora Ellis?');
    expect(root().querySelector('app-person-picker')).not.toBeNull();
  });

  it('swaps the two people', async () => {
    await compare(kinship('p1', 'p2', 'aunt'));

    findButton(root(), 'Swap')!.click();
    (await pendingRequest(http, '/api/persons/p2')).flush(mabel);
    await draw();
    const request = await kinshipRequest();
    expect(url()).toBe('/persons/p2/relationship?to=p1');
    expect(request.request.urlWithParams).toBe('/api/persons/p2/kinship?to=p1');
    request.flush(kinship('p2', 'p1', 'niece'));
    await draw();
    expect(heading()).toBe("Nora Ellis is Mabel Whitlock's niece");
  });

  it('says that no relationship was found', async () => {
    await compare(kinship('p1', 'p2', null));

    expect(heading()).toBe('No relationship found in the tree');
    expect(textOf(root())).toContain('Nothing recorded links Nora Ellis and Mabel Whitlock by a shared ancestor or through one couple.');
    expect(textOf(root()).toLowerCase()).not.toContain('not related');
    expect(findButton(root(), 'Choose someone else')).toBeDefined();
    expect(findButton(root(), 'Swap')).toBeDefined();
  });

  it('offers someone else when the one chosen is gone', async () => {
    await open('/persons/p1/relationship?to=p2');
    (await kinshipRequest()).flush({ code: 'person_not_found', message: 'No such person.' }, { status: 404, statusText: 'Not Found' });
    await draw();

    expect(textOf(root())).toContain('The person you chose is no longer in the tree.');
    findButton(root(), 'Choose someone else')!.click();
    await vi.waitFor(() => expect(url()).toBe('/persons/p1/relationship'));
    await draw();
    expect(root().querySelector('app-person-picker')).not.toBeNull();
  });

  it('asks whom to compare again when the one chosen turns out to be the person themselves', async () => {
    await open('/persons/p1/relationship?to=p2');
    (await kinshipRequest()).flush({ code: 'invalid_value', message: 'Give two different people.' }, { status: 400, statusText: 'Bad Request' });
    await vi.waitFor(() => expect(url()).toBe('/persons/p1/relationship'));
    await draw();

    expect(heading()).toBe('How is someone related to Nora Ellis?');
    expect(root().querySelector('app-person-picker')).not.toBeNull();
    expect(root().querySelector('[role="alert"]')).toBeNull();
  });

  it('says that the relationship could not be loaded after any other failure', async () => {
    await open('/persons/p1/relationship?to=p2');
    (await kinshipRequest()).flush(null, { status: 500, statusText: 'Server Error' });
    await draw();

    expect(textOf(root().querySelector('[role="alert"]')!)).toBe('The relationship could not be loaded. Try again.');
    expect(findButton(root(), 'Choose someone else')).toBeDefined();
  });

  it('puts the ID of the person kept in the address', async () => {
    await compare(kinship('p1', 'p3', 'sister'));

    const request = await kinshipRequest();
    expect(url()).toBe('/persons/p1/relationship?to=p3');
    expect(request.request.urlWithParams).toBe('/api/persons/p1/kinship?to=p3');
    request.flush(kinship('p1', 'p3', 'sister'));
    await draw();
    expect(heading()).toBe("Mabel Hale is Nora Ellis's sister");
  });

  it("goes to the kept person's relationship page, with the one chosen, when the person was merged already", async () => {
    await visit('/persons/p1/relationship?to=p2');
    // Nothing waits for the page to settle here: it goes on at once to p7.
    (await pendingRequest(http, '/api/persons/p1')).flush(personView('p7', 'Nora Hale'));

    await vi.waitFor(() => expect(url()).toBe('/persons/p7/relationship?to=p2'));
  });

  it('draws the path with a link on each name, and lists the other ways', async () => {
    const challenged = step('a1', 'e1', 'e2');
    challenged.links[1].status = 'challenged';
    await compare(
      ways([
        way("great-uncle's wife", {
          ancestorIds: ['e1', 'e2'],
          toPerson: [step('c2', 'e1', 'e2'), step('p1', 'c2')],
          toOther: [challenged],
          couple: { side: 'other', partnerPersonId: 'a1', relation: 'spouse', ended: false, unsourced: false, child: null },
        }),
        way('third cousin', {
          ancestorIds: ['j1', 'm1'],
          toPerson: [step('c1', 'j1', 'm1'), step('p1', 'c1')],
          toOther: [step('c2', 'j1', 'm1'), step('p2', 'c2')],
        }),
      ]),
    );

    const first = root().querySelector('app-kinship-path')!;
    const links = Array.from(first.querySelectorAll('a'), (a) => [textOf(a), a.getAttribute('href')]);
    expect(links).toEqual([
      ['Edmund Whitlock', '/persons/e1'],
      ['Clara Whitlock', '/persons/e2'],
      ['Anne Ellis', '/persons/c2'],
      ['Nora Ellis', '/persons/p1'],
      ['Arthur Whitlock', '/persons/a1'],
      ['Mabel Whitlock', '/persons/p2'],
    ]);
    expect(textOf(first.querySelector('[data-slot="badge"]')!)).toBe('Challenged (Clara Whitlock)');
    const tinted = Array.from(first.querySelectorAll('[data-slot="item"].bg-primary\\/10'), textOf);
    expect(tinted).toEqual(['Nora Ellis', 'Mabel Whitlock']);
    expect(first.querySelectorAll('[data-slot="item"].border-primary:not(.border-border)')).toHaveLength(2);

    const further = root().querySelector('hlm-collapsible')!;
    expect(textOf(further)).toContain("Also Nora Ellis's third cousin");
    expect(textOf(further)).toContain('Through John Hale and Mary Hale');
    const content = further.querySelector('hlm-collapsible-content')!;
    expect(content.getAttribute('data-state')).toBe('closed');

    findButton(further as HTMLElement, 'Show path')!.click();
    await draw();
    expect(content.getAttribute('data-state')).toBe('open');
    expect(content.querySelector('a[href="/persons/j1"]')).not.toBeNull();
  });

  it('says whom a further way runs through', async () => {
    await compare(
      ways([
        way('daughter'),
        way('granddaughter', { ancestorIds: ['p1'], toOther: [step('c1', 'p1'), step('p2', 'c1')] }),
        way("daughter's wife", {
          ancestorIds: ['p1'],
          toOther: [step('c2', 'p1')],
          couple: { side: 'other', partnerPersonId: 'c2', relation: 'spouse', ended: false, unsourced: false, child: null },
        }),
        way('stepdaughter', { ancestorIds: ['p1'], toOther: [step('p2', 'p1')] }),
      ]),
    );

    const through = Array.from(root().querySelectorAll('hlm-collapsible'), (c) => {
      const line = c.querySelector('.through');
      return line ? textOf(line) : null;
    });
    expect(through).toEqual(['Through Rose Hale', 'Through Anne Ellis', null]);
  });

  it.each([
    [0, null],
    [1, 'And 1 more way.'],
    [2, 'And 2 more ways.'],
  ])('counts the ways it leaves out: %i', async (more, expected) => {
    await compare(ways([way('sister'), way('cousin')], more));

    const line = root().querySelector('.more-ways');
    expect(line ? textOf(line) : null).toBe(expected);
  });
});
