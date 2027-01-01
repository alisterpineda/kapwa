import '../testing/layout';
import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Router, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { routes } from '../app.routes';
import { KinshipConnectionView, KinshipStepView, KinshipView, PersonView, SearchHit, TreePersonView } from '../core/models';
import { commandItems, findButton } from '../testing/dialog';
import { openRequest, pendingRequest } from '../testing/http';
import { personView } from '../testing/person';
import { personHit } from '../testing/person-picker';
import { personInSlot, personSlots, slotSearchBox } from '../testing/person-slot';

const nora = personView('p1', 'Nora Ellis');
const mabel = personView('p2', 'Mabel Whitlock');

function related(personId: string, name: string): TreePersonView {
  return { personId, sex: 'female', untrusted: { nameAsWritten: name }, life: null };
}

const names: Record<string, string> = { p1: 'Nora Ellis', p2: 'Mabel Whitlock', p3: 'Mabel Hale' };

/** The answer for two people, related as `kin` says, or not at all without it. */
function kinship(personId: string, otherPersonId: string, kin: string | null): KinshipView {
  return {
    personId,
    otherPersonId,
    people: [related(personId, names[personId]), related(otherPersonId, names[otherPersonId])],
    connections: kin ? [way(kin)] : [],
    couples: [],
    possibleMatches: [],
    more: 0,
  };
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
    links: parents.map((p) => ({ relationshipId: `${p}-${personId}`, parentPersonId: p, relationshipType: 'birth', status: null, unsourced: false, possibleMatchIds: [] })),
  };
}

function way(kin: string, more: Partial<KinshipConnectionView> = {}): KinshipConnectionView {
  return { kin, ancestorIds: [], toPerson: [], toOther: [], couple: null, kinOf: {}, shared: null, possibleMatchIds: [], alternativeMatchIds: [], ...more };
}

/** The answer for p1 and p2 with these connections, everyone in the family named. */
function ways(connections: KinshipConnectionView[], more = 0): KinshipView {
  const people = Object.entries(family).map(([id, name]) => related(id, name));
  return { personId: 'p1', otherPersonId: 'p2', people, connections, couples: [], possibleMatches: [], more };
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

  const slot = (which: 'person' | 'other') => root().querySelector<HTMLElement>(`app-person-slot.${which}`)!;
  /** Who stands in a slot, or null while it asks for someone. */
  const inSlot = (which: 'person' | 'other') => personInSlot(slot(which));
  const swapButton = () => root().querySelector<HTMLButtonElement>('button.swap')!;

  /** Opens a slot's list. */
  const change = (which: 'person' | 'other') => personSlots(http, draw).open(slot(which));
  /** Types into the open slot's search, which answers with these hits. */
  const search = (q: string, hits: SearchHit[]) => personSlots(http, draw).search(q, hits);
  /** Clicks the choice with this text. */
  const pick = (text: string) => personSlots(http, draw).pick(text);

  /** Opens `address` as a viewer, up to the read of p1. */
  async function visit(address: string, selfId: string | null = null): Promise<void> {
    harness = await RouterTestingHarness.create();
    const navigation = harness.navigateByUrl(address);
    (await pendingRequest(http, '/api/auth/me')).flush({ userId: 'u1', userName: 'viewer', role: 'viewer', personId: selfId });
    await navigation;
  }

  /** Opens the relationship page of p1 at `address` and answers the read of p1 with `answer`. */
  async function open(address = '/persons/p1/relationship', answer: PersonView = nora, selfId: string | null = null): Promise<void> {
    await visit(address, selfId);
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

    expect([inSlot('person'), inSlot('other')]).toEqual(['Nora Ellis', null]);
    await change('other');
    await search('Mabel', [personHit('p1', 'Nora Ellis'), personHit('p2', 'Mabel Whitlock')]);
    expect(commandItems().map(textOf)).toEqual(['Mabel Whitlock']);
    await pick('Mabel Whitlock');
    const request = await kinshipRequest();
    expect(url()).toBe('/persons/p1/relationship?to=p2');
    expect(request.request.urlWithParams).toBe('/api/persons/p1/kinship?to=p2');
    request.flush(kinship('p1', 'p2', "great-uncle's wife"));
    await draw();
    expect(heading()).toBe("Mabel Whitlock is Nora Ellis's great-uncle's wife");
    expect([inSlot('person'), inSlot('other')]).toEqual(['Nora Ellis', 'Mabel Whitlock']);
  });

  it('changes either person in place, and keeps the other', async () => {
    await compare(kinship('p1', 'p2', 'aunt'));

    await change('other');
    expect([inSlot('person'), inSlot('other')]).toEqual(['Nora Ellis', 'Mabel Whitlock']);
    await search('Mabel', [personHit('p1', 'Nora Ellis'), personHit('p2', 'Mabel Whitlock'), personHit('p3', 'Mabel Hale')]);
    expect(commandItems().map(textOf)).toEqual(['Mabel Hale']);
    await pick('Mabel Hale');
    const sister = await kinshipRequest();
    expect(url()).toBe('/persons/p1/relationship?to=p3');
    await draw();
    expect([inSlot('person'), inSlot('other')]).toEqual(['Nora Ellis', 'Mabel Hale']);
    sister.flush(kinship('p1', 'p3', 'sister'));
    await draw();

    await change('person');
    await search('Mabel', [personHit('p2', 'Mabel Whitlock'), personHit('p3', 'Mabel Hale')]);
    expect(commandItems().map(textOf)).toEqual(['Mabel Whitlock']);
    await pick('Mabel Whitlock');
    (await pendingRequest(http, '/api/persons/p2')).flush(mabel);
    await draw();
    expect(url()).toBe('/persons/p2/relationship?to=p3');
    expect([inSlot('person'), inSlot('other')]).toEqual(['Mabel Whitlock', 'Mabel Hale']);
    (await kinshipRequest()).flush(kinship('p2', 'p3', 'niece'));
    await draw();
    expect(heading()).toBe("Mabel Hale is Mabel Whitlock's niece");
  });

  it('offers the user themselves until something is typed, once they have said who they are', async () => {
    await open('/persons/p1/relationship', nora, 'p2');

    await change('other');
    expect(commandItems().map(textOf)).toEqual(['You']);
    await search('Mabel', [personHit('p3', 'Mabel Hale')]);
    expect(commandItems().map(textOf)).toEqual(['Mabel Hale']);

    await search('Ma', []);
    const box = slotSearchBox();
    box.value = '';
    box.dispatchEvent(new Event('input'));
    await draw();
    await pick('You');
    await kinshipRequest();
    expect(url()).toBe('/persons/p1/relationship?to=p2');
  });

  it('takes the first hit on Enter, but never one for text no longer there', async () => {
    await open('/persons/p1/relationship', nora, 'p9');
    await change('other');
    const box = slotSearchBox();
    const press = async (key: string, keyCode: number) => {
      box.dispatchEvent(new KeyboardEvent('keydown', { key, keyCode, bubbles: true }));
      await draw();
    };
    await search('Mabel', [personHit('p2', 'Mabel Whitlock'), personHit('p3', 'Mabel Hale')]);

    box.value = 'Mabel Ha';
    box.dispatchEvent(new Event('input'));
    await draw();
    await press('Enter', 13);
    await press('ArrowDown', 40);
    await press('Enter', 13);
    expect(url()).toBe('/persons/p1/relationship');

    (await openRequest(http, (r) => r.url === '/api/search' && r.params.get('q') === 'Mabel Ha')).flush({ kind: 'person', truncated: false, results: [personHit('p3', 'Mabel Hale')] });
    await draw();
    await press('Enter', 13);
    await kinshipRequest();
    expect(url()).toBe('/persons/p1/relationship?to=p3');
  });

  it('moves through the hits with the arrow keys, starting from the first', async () => {
    await open();
    await change('other');
    const box = slotSearchBox();
    const active = () => commandItems().filter((choice) => choice.getAttribute('aria-selected') === 'true').map(textOf);
    const press = async (key: string, keyCode: number) => {
      box.dispatchEvent(new KeyboardEvent('keydown', { key, keyCode, bubbles: true }));
      await draw();
    };
    await search('Mabel', [personHit('p2', 'Mabel Whitlock'), personHit('p3', 'Mabel Hale')]);
    expect(active()).toEqual(['Mabel Whitlock']);

    await press('ArrowDown', 40);
    expect(active()).toEqual(['Mabel Hale']);
    await press('ArrowUp', 38);
    expect(active()).toEqual(['Mabel Whitlock']);
  });

  it.each([null, 'p1'])('does not offer the user when they are %s', async (selfId) => {
    await open('/persons/p1/relationship', nora, selfId);

    await change('other');
    expect(commandItems()).toEqual([]);
    expect(swapButton().disabled).toBe(true);
  });

  it('swaps the two people', async () => {
    await compare(kinship('p1', 'p2', 'aunt'));

    swapButton().click();
    const read = await pendingRequest(http, '/api/persons/p2');
    await draw();
    expect([inSlot('person'), inSlot('other')]).toEqual(['Mabel Whitlock', 'Nora Ellis']);
    read.flush(mabel);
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
    expect([inSlot('person'), inSlot('other')]).toEqual(['Nora Ellis', 'Mabel Whitlock']);
    expect(swapButton().disabled).toBe(false);
  });

  it('offers someone else when the one chosen is gone', async () => {
    await open('/persons/p1/relationship?to=p2');
    (await kinshipRequest()).flush({ code: 'person_not_found', message: 'No such person.' }, { status: 404, statusText: 'Not Found' });
    await draw();

    expect(textOf(root())).toContain('The person you chose is no longer in the tree.');
    expect(inSlot('other')).toBeNull();
    expect(inSlot('person')).toBe('Nora Ellis');
  });

  it('asks whom to compare again when the one chosen turns out to be the person themselves', async () => {
    await open('/persons/p1/relationship?to=p2');
    (await kinshipRequest()).flush({ code: 'invalid_value', message: 'Give two different people.' }, { status: 400, statusText: 'Bad Request' });
    await vi.waitFor(() => expect(url()).toBe('/persons/p1/relationship'));
    await draw();

    expect(heading()).toBe('How is someone related to Nora Ellis?');
    expect(inSlot('other')).toBeNull();
    expect(root().querySelector('[role="alert"]')).toBeNull();
  });

  it('asks again after any other failure', async () => {
    await open('/persons/p1/relationship?to=p2');
    (await kinshipRequest()).flush(null, { status: 500, statusText: 'Server Error' });
    await draw();

    expect(textOf(root().querySelector('[role="alert"]')!)).toBe('The relationship could not be loaded.');

    findButton(root(), 'Try again')!.click();
    (await kinshipRequest()).flush(kinship('p1', 'p2', 'aunt'));
    await draw();
    expect(heading()).toBe("Mabel Whitlock is Nora Ellis's aunt");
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

  it('draws every way in one chart, and picks one out when it is chosen', async () => {
    const challenged = step('a1', 'e1', 'e2');
    challenged.links[1].status = 'challenged';
    await compare({
      ...ways([
        way("uncle's wife", {
          ancestorIds: ['e1', 'e2'],
          toPerson: [step('c2', 'e1', 'e2'), step('p1', 'c2')],
          toOther: [challenged],
          couple: { side: 'other', partnerPersonId: 'a1', relation: 'spouse', ended: false, unsourced: false, children: [], possibleMatchIds: [] },
          kinOf: { e1: 'grandfather', e2: 'grandmother', c2: 'mother', a1: 'uncle' },
        }),
        way('second cousin', {
          ancestorIds: ['j1'],
          toPerson: [step('c2', 'j1'), step('p1', 'c2')],
          toOther: [step('c1', 'j1'), step('p2', 'c1')],
          kinOf: { j1: 'grandfather', c2: 'mother', c1: 'aunt' },
          shared: { toPerson: 'grandparent', toOther: 'grandparent' },
        }),
      ]),
      couples: [{ personId: 'a1', partnerPersonId: 'p2', relation: 'spouse', ended: false, unsourced: false }],
    });

    expect(heading()).toBe("Mabel Whitlock is Nora Ellis's uncle's wife and second cousin");
    // Each way stands out by itself, and the "and" between them does not.
    expect([...root().querySelectorAll('h1 .text-primary')].map((e) => e.textContent)).toEqual(["uncle's wife", 'second cousin']);
    const boxes = () => Array.from(root().querySelectorAll('app-kinship-chart app-kin-box'));
    const nameIn = (box: Element) => textOf(box.querySelector('a')!);
    const faded = () => boxes().filter((box) => box.classList.contains('opacity-30')).map(nameIn).sort();
    const about = (name: string) => textOf(boxes().find((box) => nameIn(box) === name)!.querySelector('.kin-line')!);
    expect(boxes().map(nameIn).sort()).toEqual([
      'Anne Ellis', 'Arthur Whitlock', 'Clara Whitlock', 'Edmund Whitlock', 'John Hale', 'Mabel Whitlock', 'Nora Ellis', 'Rose Hale',
    ]);
    const band = root().querySelector('.kinship-steps .couple')!;
    expect(textOf(band.querySelector('.couple-word')!)).toBe('wife of');
    expect(band.querySelector('.border-l')).toBeNull();
    expect(boxes().find((box) => nameIn(box) === 'Anne Ellis')!.querySelector('a')!.getAttribute('href')).toBe('/persons/c2');
    expect(Array.from(root().querySelectorAll('app-kinship-chart .kin-box.border-primary a'), textOf).sort()).toEqual(['Mabel Whitlock', 'Nora Ellis']);
    expect(Array.from(root().querySelectorAll('app-kinship-chart .note'), textOf)).toEqual(['Challenged (Clara Whitlock)']);
    expect(root().querySelectorAll('app-kinship-chart .band')).toHaveLength(1);
    expect(about('Mabel Whitlock')).toBe("Uncle's wife");
    expect(faded()).toEqual([]);
    expect(root().querySelectorAll('.route')).toHaveLength(0);

    const options = Array.from(root().querySelectorAll<HTMLButtonElement>('.ways button'));
    expect(options.map(textOf)).toEqual(["Uncle's wife through Edmund Whitlock and Clara Whitlock", 'Second cousin through John Hale']);
    options[1].click();
    await draw();
    expect(faded()).toEqual(['Arthur Whitlock', 'Clara Whitlock', 'Edmund Whitlock']);
    expect(root().querySelector('app-kinship-chart .band')!.classList).toContain('opacity-30');
    expect(root().querySelectorAll('.route').length).toBeGreaterThan(0);
    expect(textOf(root().querySelector('.reason')!)).toBe('They share a grandparent: John Hale.');
    expect(about('Mabel Whitlock')).toBe('Second cousin');

    options[1].click();
    await draw();
    expect(faded()).toEqual([]);
    expect(textOf(root().querySelector('.reason')!)).toBe('They are related in 2 ways.');
  });

  it('walks each way by itself for a phone', async () => {
    await compare(
      ways([
        way('daughter', { ancestorIds: ['p1'], toOther: [step('p2', 'p1')] }),
        way('granddaughter', { ancestorIds: ['p1'], toOther: [step('c1', 'p1'), step('p2', 'c1')], kinOf: { c1: 'daughter' } }),
      ]),
    );

    const sections = Array.from(root().querySelectorAll('.kinship-steps section'));
    expect(sections.map((section) => textOf(section.querySelector('h2')!))).toEqual(['Daughter', 'Granddaughter through Rose Hale']);
    expect(sections.map((section) => section.querySelectorAll('li').length)).toEqual([2, 3]);
    expect(sections.map((section) => section.querySelector('p')?.textContent ?? null)).toEqual([null, "Through Rose Hale, Nora Ellis's daughter."]);
  });

  it('says which two people a way depends on', async () => {
    const reasons = (within: Element = root()) => Array.from(within.querySelectorAll('.reason'), textOf);
    const possible = step('c2', 'p2');
    possible.links[0].possibleMatchIds = ['m1'];
    const possibly = way('grandmother', { ancestorIds: ['p2'], toPerson: [possible, step('p1', 'c2')], kinOf: { c2: 'mother' }, possibleMatchIds: ['m1'] });
    const possibleMatches = [{ possibleMatchId: 'm1', personId: 'c2', otherPersonId: 'c1' }];
    const only = 'Only if Anne Ellis and Rose Hale are the same person, which is not settled.';
    await compare({
      ...ways([way('sister', { ancestorIds: ['e1'], toPerson: [step('p1', 'e1')], toOther: [step('p2', 'e1')], shared: { toPerson: 'parent', toOther: 'parent' } }), possibly]),
      possibleMatches,
    });

    expect(heading()).toBe("Mabel Whitlock is Nora Ellis's sister");
    expect(reasons()[0]).toBe('They are related in 2 ways, 1 of them only if two people are the same.');
    const options = Array.from(root().querySelectorAll<HTMLButtonElement>('.ways button'));
    expect(options.map(textOf)).toEqual(['Sister through Edmund Whitlock', 'Possibly grandmother through Anne Ellis']);
    expect(Array.from(root().querySelectorAll('app-kinship-chart .note'), textOf)).toEqual(['Possible match']);
    const sections = Array.from(root().querySelectorAll('.kinship-steps section'));
    expect(sections.map((section) => Array.from(section.querySelectorAll('h2 ~ p'), textOf))).toEqual([
      ['They share a parent: Edmund Whitlock.'],
      ["Through Anne Ellis, Nora Ellis's mother.", only],
    ]);

    options[1].click();
    await draw();
    expect(reasons()).toEqual(["Through Anne Ellis, Nora Ellis's mother.", only]);

    swapButton().click();
    (await pendingRequest(http, '/api/persons/p2')).flush(mabel);
    await draw();
    (await kinshipRequest()).flush({ ...ways([possibly]), personId: 'p2', otherPersonId: 'p1', possibleMatches });
    await draw();
    expect(heading()).toBe("Nora Ellis is possibly Mabel Whitlock's grandmother");
    expect(reasons()).toContain(only);
  });

  it('says that the two may be the same person', async () => {
    const reasons = () => Array.from(root().querySelectorAll('.reason'), textOf);
    const possibleMatches = [{ possibleMatchId: 'm1', personId: 'p1', otherPersonId: 'p2' }];
    await compare({ ...ways([]), possibleMatches });

    expect(heading()).toBe('Possibly the same person');
    expect(reasons()).toEqual(['They are recorded as people who may be one.']);
    expect(textOf(root())).not.toContain('Nothing recorded links');
    expect(root().querySelector('app-kinship-chart')).toBeNull();

    swapButton().click();
    (await pendingRequest(http, '/api/persons/p2')).flush(mabel);
    await draw();
    (await kinshipRequest()).flush({
      ...ways([way('sister', { ancestorIds: ['e1'], toPerson: [step('p2', 'e1')], toOther: [step('p1', 'e1')], shared: { toPerson: 'parent', toOther: 'parent' } })]),
      personId: 'p2', otherPersonId: 'p1', possibleMatches,
    });
    await draw();
    expect(heading()).toBe("Nora Ellis is Mabel Whitlock's sister");
    expect(reasons()).toEqual(['They share a parent: Edmund Whitlock.', 'They are recorded as people who may be one.']);
  });

  it('puts a band behind two people on a phone only when they are recorded as a couple', async () => {
    const sisters = ways([way('sister', { ancestorIds: ['e1', 'e2'], toPerson: [step('p1', 'e1', 'e2')], toOther: [step('p2', 'e1', 'e2')] })]);
    await compare(sisters);
    expect(root().querySelectorAll('.kinship-steps .couple')).toHaveLength(0);

    swapButton().click();
    (await pendingRequest(http, '/api/persons/p2')).flush(mabel);
    await draw();
    const couples = [{ personId: 'e1', partnerPersonId: 'e2', relation: 'spouse' as const, ended: false, unsourced: false }];
    (await kinshipRequest()).flush({ ...sisters, personId: 'p2', otherPersonId: 'p1', couples });
    await draw();
    expect(Array.from(root().querySelectorAll('.kinship-steps .couple a'), textOf)).toEqual(['Edmund Whitlock', 'Clara Whitlock']);
  });

  it.each([
    [1, "Nora Ellis and Mabel Whitlock are Anne Ellis's parents"],
    [3, 'Nora Ellis and Mabel Whitlock have 3 children together'],
  ])('draws %i shared children with both parents', async (count, title) => {
    const children = ['c2', 'c1', 'a1'].slice(0, count).map((id) => step(id, 'p1', 'p2'));
    const couple = { side: 'person' as const, partnerPersonId: 'p2', relation: 'co_parent' as const, ended: false, unsourced: false, children, possibleMatchIds: [] };
    await compare(ways([way('co-parent', { ancestorIds: ['p2'], couple })]));

    expect(heading()).toBe(title);
    expect(root().querySelectorAll('app-kinship-chart app-kin-box')).toHaveLength(2 + count);
  });

  it.each([
    ['keeps an uncited birth link solid neutral', { unsourced: true }, 0, 0],
    ['dashes an adopted link without warning amber', { relationshipType: 'adopted' }, 2, 0],
    ['dashes and warns on a challenged link', { status: 'challenged' }, 2, 2],
  ])('%s', async (_, extra, dashedCount, warnedCount) => {
    const linkStep = step('p2', 'p1');
    Object.assign(linkStep.links[0], extra);
    await compare(ways([way('daughter', { ancestorIds: ['p1'], toOther: [linkStep] })]));

    expect(root().querySelectorAll('app-kinship-chart .line[stroke-dasharray]')).toHaveLength(dashedCount);
    expect(root().querySelectorAll('app-kinship-chart .line.stroke-warning')).toHaveLength(warnedCount);
    expect(root().querySelector('.ways')).toBeNull();
  });

  it('keeps a picked route purple even when its links are uncited or challenged', async () => {
    const uncited = step('p2', 'p1');
    uncited.links[0].unsourced = true;
    const challenged = step('p2', 'p1');
    challenged.links[0].status = 'challenged';
    await compare(
      ways([
        way('daughter', { ancestorIds: ['p1'], toOther: [uncited] }),
        way('stepdaughter', { ancestorIds: ['p1'], toOther: [challenged] }),
      ]),
    );

    const buttons = root().querySelectorAll<HTMLButtonElement>('.ways button');
    buttons[0].click();
    await draw();
    expect(root().querySelectorAll('app-kinship-chart .route.stroke-primary')).toHaveLength(2);
    expect(root().querySelectorAll('app-kinship-chart .route.stroke-warning')).toHaveLength(0);

    buttons[1].click();
    await draw();
    expect(root().querySelectorAll('app-kinship-chart .route.stroke-primary[stroke-dasharray]')).toHaveLength(2);
  });

  it.each([
    [0, 'They are related in 2 ways.'],
    [3, 'They are related in 5 ways, of which the closest 2 show.'],
  ])('says how many ways there are, and how many are left out: %i', async (more, expected) => {
    const link = (kin: string) => way(kin, { ancestorIds: ['p1'], toOther: [step('p2', 'p1')] });
    await compare(ways([link('daughter'), link('stepdaughter')], more));

    expect(textOf(root().querySelector('.reason')!)).toBe(expected);
  });
});
