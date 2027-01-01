import { Component } from '@angular/core';
import '../testing/layout';
import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, TestRequest, provideHttpClientTesting } from '@angular/common/http/testing';
import { Router, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { PersonPage } from './person.page';
import { AssociationView, CitationLinkView, CoupleMarkView, LifeDatesView, PersonView, RelatedPersonView, MemoTableItem, IssueView, KinshipView } from '../core/models';
import { answerDiscardQuestion, cancelDialog, clickOutside, confirmDialog, dialogDrawn, dialogGone, findButton, hostConfirmations, menuItem, noContent, openMenuFrom, openRowMenu, pressEscape, typeInto } from '../testing/dialog';
import { loadOnTryAgain } from '../testing/failed-load';
import { pendingRequest } from '../testing/http';
import { PhotoImaging } from './photo-imaging';
import { answerRecordIssues, expectRecordIssues, issueView, namingPeople } from '../testing/issue';
import { expectKeptRecordPage, passOverKeptRecords } from '../testing/kept-records';
import { signInAs } from '../testing/session';
import { SessionService } from '../core/session.service';
import { Site } from '../core/site';
import { answerLinkedMemos, memoItem as memo } from '../testing/memo';
import { missingRecordNotice } from '../testing/missing-record';
import { possibleMatchView } from '../testing/person';
import { choosePersonOption, personHit, personOptions, pickPerson, searchPeople } from '../testing/person-picker';
import { Toasts } from '../core/toasts';

const url = '/api/persons/p1';

function link(id: string, citationId: string, overrides: Partial<CitationLinkView['untrusted']> = {}): CitationLinkView {
  return {
    citationLinkId: id,
    citationId,
    sourceId: `src-${citationId}`,
    untrusted: { sourceTitle: `Libro ${citationId}`, ...overrides },
  };
}

function person(overrides: Partial<PersonView> = {}): PersonView {
  return {
    id: 'p1',
    sex: 'male',
    untrusted: { notes: null },
    lifeStatus: { status: 'deceased', reason: 'death', year: null },
    version: 1,
    photo: null,
    names: [
      {
        id: 'n1',
        order: 0,
        untrusted: { nameAsWritten: 'Juan Cruz' },
        type: null,
        sortKey: 'cruz juan',
        parts: [{ type: 'given', untrusted: { value: 'Juan' } }],
      },
    ],
    facts: [
      {
        id: 'f1',
        type: 'baptism',
        kind: 'event',
        untrusted: { value: null, notes: null },
        participants: [
          { personId: 'p1', role: 'child', sex: 'male', untrusted: { roleAsWritten: 'bautizado', nameAsWritten: 'Juan Cruz' } },
        ],
        order: 0,
        unsourced: false,
        citations: [
          link('l1', 'cit1'),
          link('l2', 'cit4'),
        ],
      },
      {
        id: 'f2',
        type: 'birth',
        kind: 'event',
        untrusted: { value: null, notes: null },
        participants: [],
        order: 1,
        unsourced: true,
        citations: [],
      },
    ],
    relationships: [
      {
        id: 'r1',
        relationshipType: 'birth',
        status: null,
        role: 'parent',
        otherPerson: { personId: 'p2', sex: 'male', untrusted: { nameAsWritten: 'Luis Cruz' } },
        coParents: [],
        untrusted: { notes: null },
        order: 0,
        unsourced: false,
        citations: [link('l3', 'cit2')],
      },
    ],
    externalIds: [{ id: 'x1', system: 'familysearch', untrusted: { value: 'ABCD-123' } }],
    namedIn: [
      {
        citationNameId: 'en1',
        citationId: 'cit1',
        sourceId: 'src-cit1',
        untrusted: { nameAsWritten: 'Juan Krus', notes: 'padrino', sourceTitle: 'Libro cit1' },
      },
      {
        citationNameId: 'en2',
        citationId: 'cit3',
        sourceId: 'src-cit3',
        untrusted: { nameAsWritten: 'Juan Cruz Sr', notes: null, sourceTitle: 'Libro cit3' },
      },
    ],
    couples: [],
    associations: [],
    possibleMatches: [],
    masked: false,
    ...overrides,
  };
}

function fact(
  id: string,
  type: string,
  kind: 'event' | 'state',
  overrides: Partial<PersonView['facts'][number]> & {
    value?: string | null;
    /** The name of the fact's place record, whose ID is made from it. */
    placeName?: string;
    notes?: string | null;
    militaryForce?: string;
    unit?: string;
    rank?: string;
  } = {},
): PersonView['facts'][number] {
  const { value = null, placeName, notes = null, militaryForce, unit, rank, ...rest } = overrides;
  return {
    id,
    type,
    kind,
    untrusted: { value, notes, militaryForce, unit, rank },
    ...(placeName ? { place: { id: `pl-${placeName}`, parentPlaceId: null, untrusted: { name: placeName } } } : {}),
    participants: [],
    order: 0,
    unsourced: true,
    citations: [],
    ...rest,
  };
}

function dated(normalized: string, sortDate: string): PersonView['facts'][number]['date'] {
  return { normalized, sortDate, qualifier: 'exact', calendar: 'gregorian' };
}

function mark(factId: string, type: string, normalized: string | null, kind: string | null = null): CoupleMarkView {
  return { factId, type, date: normalized ? dated(normalized, normalized.length === 4 ? `${normalized}-01-01` : normalized)! : null, untrusted: { kind } };
}

function participant(
  personId: string,
  role: string,
  name: string,
  sex: string | null = null,
): PersonView['facts'][number]['participants'][number] {
  return { personId, role, sex, untrusted: { roleAsWritten: null, nameAsWritten: name } };
}

function relationship(
  id: string,
  role: string,
  other: { id: string; name: string; sex: string | null },
  overrides: Partial<PersonView['relationships'][number]> = {},
): PersonView['relationships'][number] {
  return {
    id,
    relationshipType: 'birth',
    status: null,
    role,
    otherPerson: { personId: other.id, sex: other.sex, untrusted: { nameAsWritten: other.name } },
    coParents: [],
    untrusted: { notes: null },
    order: 0,
    unsourced: false,
    citations: [],
    ...overrides,
  };
}

@Component({ template: 'People list' })
class PeopleStub {}

@Component({ template: 'Merge page' })
class MergeStub {}

describe('PersonPage', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([
          { path: 'persons/:personId', component: PersonPage },
          { path: 'persons/:personId/merge', component: MergeStub },
          { path: 'persons', component: PeopleStub },
        ]),
      ],
    });
    hostConfirmations();
    http = TestBed.inject(HttpTestingController);
    signInAs('editor');
  });

  afterEach(() => window.localStorage.clear());

  /** The harness of the page the last `open` drew. */
  let harness: RouterTestingHarness;

  /** Answers the page's read of the memos linked to the person, and draws them. */
  async function answerMemos(memos: MemoTableItem[]): Promise<void> {
    await answerLinkedMemos(http, memos);
    await harness.fixture.whenStable();
    harness.detectChanges();
  }

  /** Where the memos a row names lead. */
  const memosNamed = (row: ParentNode) =>
    Array.from(row.querySelectorAll('app-memo-line a')).map((a) => a.getAttribute('href'));

  /** The page's read of the issues that show on the record, from the last `open`. */
  let issuesRead: TestRequest;

  async function open(
    body: PersonView | null,
    address = '/persons/p1',
    memos: MemoTableItem[] = [],
    issues: IssueView[] = [],
  ): Promise<HTMLElement> {
    harness = await RouterTestingHarness.create(address);
    const request = await pendingRequest(http, url);
    if (body) {
      request.flush(body);
    } else {
      request.flush({ code: 'person_not_found', message: 'no' }, { status: 404, statusText: 'Not Found' });
    }
    await harness.fixture.whenStable();
    harness.detectChanges();
    if (body) {
      if (TestBed.inject(SessionService).canEdit()) {
        issuesRead = await answerRecordIssues(http, issues);
      }
      await answerMemos(memos);
    }
    return harness.routeNativeElement as HTMLElement;
  }

  /** The rail section with this heading, or undefined. */
  const sectionTitled = (el: Element, title: string) =>
    Array.from(el.querySelectorAll('.rail > section, .rail app-family-rail > section')).find(
      (c) => c.querySelector('h2')?.textContent?.trim() === title,
    );

  /** The Edit button of a fact's or relationship's row. */
  const rowAction = (row: ParentNode) => row.querySelector<HTMLButtonElement>('button.row-action')!;

  /** Opens a relationship's evidence, which the row's toggle holds closed. */
  function openEvidence(row: Element): void {
    row.querySelector<HTMLButtonElement>('button.evidence-toggle')!.click();
    TestBed.tick();
  }

  /** Opens the Add relative menu and chooses the item with this text. */
  function addRelative(el: Element, text: string): void {
    document.body.querySelectorAll('.cdk-overlay-container [data-slot="dropdown-menu"]').forEach((menu) => menu.remove());
    el.querySelector<HTMLButtonElement>('button.add-relative')!.click();
    Array.from(document.body.querySelectorAll<HTMLButtonElement>('button[hlmDropdownMenuItem]'))
      .find((item) => item.textContent?.trim() === text)!
      .click();
  }

  const hrefs = (el: Element) =>
    Array.from(el.querySelectorAll('a')).map((a) => a.getAttribute('href'));

  /** An element's text with its runs of white space made single spaces and its ends trimmed. */
  const textOf = (e: Element) => (e.textContent ?? '').replace(/\s+/g, ' ').trim();

  /** Presses a button with this text and waits for the page to draw what follows. */
  async function press(root: ParentNode, text: string): Promise<void> {
    findButton(root, text)!.click();
    await harness.fixture.whenStable();
    harness.detectChanges();
  }

  /** Opens the citations that only name the person, whose toggle's words carry their count. */
  async function pressNaming(root: ParentNode): Promise<void> {
    root.querySelector<HTMLButtonElement>('button.naming-toggle')!.click();
    await harness.fixture.whenStable();
    harness.detectChanges();
  }

  /** The Citations tab, whose words carry the count, so `press` cannot find it by them. */
  function citationsTab(root: ParentNode): HTMLButtonElement {
    return root.querySelector<HTMLButtonElement>('[role="tablist"] [role="tab"]:last-child')!;
  }

  async function pressCitations(root: ParentNode): Promise<void> {
    citationsTab(root).click();
    await harness.fixture.whenStable();
    harness.detectChanges();
  }

  it('shows the issues of the record', async () => {
    const issue = issueView('a', { ...namingPeople(['Ben Cruz']), kind: 'duplicate_relationship' });
    const el = await open(person(), '/persons/p1', [], [issue]);

    expectRecordIssues(issuesRead, { type: 'person', id: 'p1' }, el.querySelector('header + app-issue-notice'), 'Ben Cruz is recorded as a parent twice');
  });

  it('says it was opened, and offers a pin before its other buttons', async () => {
    const el = await open(person());
    expectKeptRecordPage(http, el, { type: 'person', id: 'p1' }, person().names[0].untrusted.nameAsWritten!);
  });

  it('shows a viewer the person with no control that changes it', async () => {
    signInAs('viewer');
    const withPhoto = person({ photo: { key: 'k1' } as unknown as PersonView['photo'] });
    const el = await open(withPhoto);
    expect(textOf(el.querySelector('h1')!)).toBe('Juan Cruz');
    expect(el.querySelector('app-life-list')!.textContent).toContain('Baptism');
    const labels = Array.from(el.querySelectorAll('button')).map((b) => `${textOf(b)} ${b.getAttribute('aria-label') ?? ''}`.trim());
    for (const banned of ['Edit', 'Add fact', 'Add name', 'Add ID', 'Delete', 'Add photo', 'Change photo']) {
      expect(labels.filter((l) => l.includes(banned)), banned).toEqual([]);
    }
    expect(el.querySelector('.row-menu')).toBeNull();
    expect(el.querySelector('app-row-menu')).toBeNull();
    expect(el.querySelector('img[alt="Photo of Juan Cruz"]')).not.toBeNull();
  });

  it('leads to the relationship page from the header, for a viewer too', async () => {
    signInAs('viewer');
    const el = await open(person());
    const link = Array.from(el.querySelectorAll('header a')).find((a) => textOf(a) === 'Relationship')!;
    expect(link?.getAttribute('href')).toBe('/persons/p1/relationship');
    expect(textOf(link.previousElementSibling!)).toBe('Tree');
  });

  it('leads to the map of the person from the header while maps are on, unless the person is masked', async () => {
    const el = await open(person());
    const mapLink = () => Array.from(el.querySelectorAll('header a')).find((a) => textOf(a) === 'Map');
    expect(mapLink()).toBeUndefined();

    TestBed.inject(Site).maps.set({ enabled: true, lightStyleUrl: '/light.json', darkStyleUrl: '/dark.json' });
    harness.detectChanges();
    expect(mapLink()!.getAttribute('href')).toBe('/persons/p1/map');
  });

  it('leads to no map of a masked person', async () => {
    TestBed.inject(Site).maps.set({ enabled: true, lightStyleUrl: '/light.json', darkStyleUrl: '/dark.json' });
    const el = await open(person({ masked: true, facts: [] }));
    const links = Array.from(el.querySelectorAll('header a'), (a) => textOf(a));
    expect(links).toContain('Tree');
    expect(links).not.toContain('Map');
  });

  /** Waits for the page's read of how the person shown is related to p9, whom the user has said they are. */
  const kinshipRead = (personId = 'p1') => pendingRequest(http, `/api/persons/p9/kinship?to=${personId}`);

  /** What the server answers when `kin` is the closest way the person is related to p9, and there is none for null. */
  const kinship = (kin: string | null, personId = 'p1'): KinshipView => ({
    personId: 'p9',
    otherPersonId: personId,
    people: [],
    connections: kin ? [{ kin, ancestorIds: [], toPerson: [], toOther: [], couple: null, kinOf: {}, shared: null, possibleMatchIds: [], alternativeMatchIds: [] }] : [],
    couples: [],
    possibleMatches: [],
    more: 0,
  });

  /** The part of the header that says what the person is to the user, or null. */
  const kinLine = () => harness.routeNativeElement!.querySelector('app-person-header .kin');

  async function draw(): Promise<void> {
    await harness.fixture.whenStable();
    harness.detectChanges();
  }

  it('says what the person is to the user who has said who they are', async () => {
    signInAs('editor', 'p9');
    const born = fact('b1', 'birth', 'event', { date: dated('1891-03-03', '1891-03-03') });
    const relationships = [relationship('r3', 'child', { id: 'p5', name: 'Agustin Alagon', sex: 'male' })];
    const el = await open(person({ facts: [born], relationships }));
    (await kinshipRead()).flush(kinship('great-grandfather'));
    await draw();

    expect(textOf(kinLine()!)).toBe('Your great-grandfather');
    const link = kinLine()!.querySelector('a')!;
    expect(textOf(link)).toBe('great-grandfather');
    expect(link.getAttribute('href')).toBe('/persons/p9/relationship?to=p1');
    const button = Array.from(el.querySelectorAll('header a')).find((a) => textOf(a) === 'Relationship')!;
    expect(button.getAttribute('href')).toBe('/persons/p9/relationship?to=p1');
    expect(textOf(kinLine()!.parentElement!)).toMatch(/^Born .*1891 · Your great-grandfather$/);

    findButton(el, 'Edit')!.click();
    await dialogDrawn('app-person-details-dialog');
    document.body.querySelector<HTMLButtonElement>('app-person-details-dialog button[type="submit"]')!.click();
    http.expectOne(url).flush(null, noContent);
    (await pendingRequest(http, url)).flush(person());
    (await kinshipRead()).flush(kinship('grandfather'));
    await vi.waitFor(() => {
      TestBed.tick();
      expect(textOf(kinLine()!)).toBe('Your grandfather');
    });
  });

  it('says possibly when what the person is to the reader rests on a match', async () => {
    signInAs('viewer', 'p9');
    await open(person());
    const view = kinship('great-grandfather');
    view.connections[0].possibleMatchIds = ['m1'];
    (await kinshipRead()).flush(view);
    await draw();

    expect(textOf(kinLine()!)).toBe('Possibly your great-grandfather');
    expect(textOf(kinLine()!.querySelector('a')!)).toBe('great-grandfather');
  });

  it('says that the person may be the reader', async () => {
    signInAs('viewer', 'p9');
    await open(person());
    (await kinshipRead()).flush({ ...kinship(null), possibleMatches: [{ possibleMatchId: 'm1', personId: 'p9', otherPersonId: 'p1' }] });
    await draw();

    expect(textOf(kinLine()!)).toBe('Possibly the same person as you');
    expect(kinLine()!.querySelector('a')).toBeNull();
  });

  it("keeps one person's relationship off the next person's page", async () => {
    signInAs('viewer', 'p9');
    await open(person());
    const first = await kinshipRead();

    const toSecond = harness.navigateByUrl('/persons/p2');
    (await pendingRequest(http, '/api/persons/p2')).flush(person({ id: 'p2' }));
    const second = await kinshipRead('p2');
    expect(first.cancelled).toBe(true);
    second.flush(kinship('aunt', 'p2'));
    await toSecond;
    await draw();
    await answerMemos([]);
    expect(textOf(kinLine()!)).toBe('Your aunt');

    const toThird = harness.navigateByUrl('/persons/p3');
    (await pendingRequest(http, '/api/persons/p3')).flush(person({ id: 'p3' }));
    const third = await kinshipRead('p3');
    harness.detectChanges();
    expect(kinLine()).toBeNull();
    third.flush(kinship(null, 'p3'));
    await toThird;
    await draw();
    await answerMemos([]);
    expect(kinLine()).toBeNull();
  });

  it("says This is you on the user's own page", async () => {
    signInAs('viewer', 'p1');
    await open(person());

    expect(textOf(kinLine()!)).toBe('This is you');
    expect(textOf(kinLine()!.parentElement!)).toBe('This is you');
    expect(kinLine()!.querySelector('a')).toBeNull();
    http.expectNone((r) => r.url.endsWith('/kinship'));
  });

  it.each([
    { outcome: 'no relationship is found', body: kinship(null), status: 200 },
    { outcome: 'the read fails', body: null, status: 500 },
  ])('leaves it out when $outcome', async ({ body, status }) => {
    signInAs('viewer', 'p9');
    const el = await open(person());
    (await kinshipRead()).flush(body, { status, statusText: 'Answered' });
    await draw();

    expect(kinLine()).toBeNull();
    expect(el.querySelector('[role="alert"]')).toBeNull();
  });

  it('asks for no relationship when the user has not said who they are', async () => {
    signInAs('viewer');
    await open(person());

    expect(kinLine()).toBeNull();
    http.expectNone((r) => r.url.endsWith('/kinship'));
  });

  it('shows an editor the Edit button of the person', async () => {
    const el = await open(person());
    expect(findButton(el, 'Edit')).toBeDefined();
  });

  it('offers an editor to merge the person into another', async () => {
    const el = await open(person());

    const items = openRowMenu(el);
    expect(items.map(textOf)).toEqual(['Merge into another person…', 'Delete person']);
    items[0].click();

    await vi.waitFor(() => expect(TestBed.inject(Router).url).toBe('/persons/p1/merge'));
  });

  it("goes to the kept person when a merged person's address is opened", async () => {
    harness = await RouterTestingHarness.create('/persons/p1?view=citations#name-n1');
    (await pendingRequest(http, url)).flush(person({ id: 'p7' }));

    await vi.waitFor(() => expect(TestBed.inject(Router).url).toBe('/persons/p7?view=citations#name-n1'));
    (await pendingRequest(http, '/api/persons/p7')).flush(person({ id: 'p7' }));
  });

  it('says when and where the person was born, leaving parents, spouses and children to the family rail', async () => {
    const birth = fact('b1', 'birth', 'event', {
      date: { normalized: 'abt 1891', sortDate: '1891-01-01', qualifier: 'about', calendar: 'gregorian' },
      place: { id: 'pl1', untrusted: { name: 'Maribojoc' } },
    });
    const marriage = fact('m1', 'marriage', 'event', {
      date: dated('1914-11-17', '1914-11-17'),
      participants: [participant('p1', 'spouse', 'Antonio Alagon', 'male'), participant('p7', 'spouse', 'Aleja Ramasola', 'female')],
    });
    const el = await open(
      person({
        sex: 'male',
        lifeStatus: { status: 'deceased', reason: 'death', year: null },
        facts: [birth, marriage],
        relationships: [
          relationship('r1', 'child', { id: 'p5', name: 'Agustin Alagon', sex: 'male' }),
          relationship('r2', 'child', { id: 'p6', name: 'Tomasa Molina', sex: 'female' }),
          relationship('r3', 'parent', { id: 'c1', name: 'Eleuterio Alagon', sex: 'male' }),
        ],
      }),
    );
    const lines = [...el.querySelectorAll<HTMLElement>('app-person-header p')].map(textOf);
    expect(lines).toEqual(['Born about 1891 in Maribojoc', 'Male · Deceased · death recorded']);
  });

  it.each([
    ['both dates', ['b1', 'd1'], /^\S.* – \S.*1930$/],
    ['a birth alone', ['b1'], /^Born .*1891$/],
    ['a death alone', ['d1'], /^Died .*1930$/],
    ['a birthplace alone', ['b2'], /^Born in Maribojoc$/],
    ['a death and an undated birthplace', ['b2', 'd1'], /^Died .*1930$/],
  ])('gives both life dates, or names the one it has (%s)', async (_, ids, line) => {
    const facts = [
      fact('b1', 'birth', 'event', { date: dated('1891-03-03', '1891-03-03') }),
      fact('b2', 'birth', 'event', { place: { id: 'pl1', untrusted: { name: 'Maribojoc' } } }),
      fact('d1', 'death', 'event', { date: dated('1930-06-12', '1930-06-12') }),
    ].filter((f) => ids.includes(f.id));
    const el = await open(person({ facts, relationships: [] }));
    expect(textOf(el.querySelector('app-person-header .life-line')!)).toMatch(line);
  });

  it.each([null, { status: 'unknown', reason: 'no_dates', year: null }, { status: 'deceased', reason: 'death', year: null }] as const)(
    'leaves out the life line when no life date is known, whatever the life status (%j)',
    async (lifeStatus) => {
      const el = await open(person({ lifeStatus, facts: [], relationships: [] }));
      expect(el.querySelector('app-person-header .life-line')).toBeNull();
    },
  );

  it('leaves out the life line when the birth and death facts have no normalised date', async () => {
    const el = await open(
      person({
        lifeStatus: { status: 'deceased', reason: 'death', year: null },
        facts: [fact('b1', 'birth', 'event'), fact('d1', 'death', 'event')],
        relationships: [],
      }),
    );
    expect(el.querySelector('app-person-header .life-line')).toBeNull();
  });

  it('lists a FamilySearch ID in the rail, linked to its FamilySearch page, and leaves it out of the header', async () => {
    const el = await open(person());
    const row = sectionTitled(el, 'External IDs')!.querySelector('li')!;
    const anchor = row.querySelector<HTMLAnchorElement>('a.external-id-value')!;
    expect(anchor.getAttribute('href')).toBe('https://www.familysearch.org/ark:/61903/4:1:ABCD-123');
    expect(anchor.getAttribute('target')).toBe('_blank');
    expect(anchor.getAttribute('rel')).toBe('noopener noreferrer');
    expect(textOf(anchor)).toBe('ABCD-123');
    expect(textOf(row.querySelector('.external-id-system')!)).toBe('FamilySearch');
    expect(textOf(el.querySelector('app-person-header .meta')!)).toBe('Male · Deceased · death recorded');
  });

  it('shows a viewer no External IDs section for a person with none', async () => {
    signInAs('viewer');
    const el = await open(person({ externalIds: [] }));
    expect(sectionTitled(el, 'External IDs')).toBeUndefined();
  });

  it('names each citation chip by its year, its source and the place in the source', async () => {
    const census: CitationLinkView = {
      ...link('l1', 'c1', { sourceTitle: 'Census of Calderwick, 1921: Ashmere' }),
      recordDate: dated('1921-06-19', '1921-06-19'),
      locator: {
        untrusted: { locator: 'Book 4, schedule 112' },
        repositories: [],
      },
    };
    const el = await open(person({ facts: [fact('f1', 'residence', 'state', { citations: [census] })], relationships: [] }));
    const chip = el.querySelector('app-life-list app-citation-chip a')!;
    expect(textOf(chip)).toBe('1921 · Census of Calderwick, 1921: Ashmere · Book 4, schedule 112');
    expect(chip.getAttribute('aria-label')).toBe('1921 · Census of Calderwick, 1921: Ashmere · Book 4, schedule 112, 19 June 1921');
    expect(chip.querySelector('svg')).not.toBeNull();
    expect(chip.getAttribute('href')).toBe('/citations/c1#link-l1');
  });

  it("opens a card with the citation's details when a chip is focused", async () => {
    const marriage: CitationLinkView = {
      ...link('l1', 'c1', { sourceTitle: 'Libro m' }),
      recordDate: dated('1914-11-17', '1914-11-17'),
      locator: {
        untrusted: { locator: 'f. 153, no. 85' },
        repositories: [],
      },
    };
    const again = { ...marriage, citationLinkId: 'l2' };
    const el = await open(
      person({
        facts: [
          fact('f1', 'marriage', 'event', { unsourced: false, citations: [marriage] }),
          fact('f2', 'birth', 'event', { unsourced: false, citations: [link('l9', 'c9')] }),
          fact('f3', 'death', 'event'),
        ],
        relationships: [relationship('r1', 'parent', { id: 'p2', name: 'Luis Cruz', sex: 'male' }, { citations: [again] })],
      }),
    );
    const chip = el.querySelector<HTMLAnchorElement>('app-life-list app-citation-chip a[href="/citations/c1#link-l1"]')!;
    const card = () => document.body.querySelector('[data-slot="hover-card-content"]');
    vi.useFakeTimers();
    try {
      chip.focus();
      vi.advanceTimersByTime(300);
      harness.detectChanges();
      const shown = card()!;
      expect(shown).not.toBeNull();
      const words = textOf(shown);
      expect(words).toContain('Libro m');
      expect(words).toContain('f. 153, no. 85');
      expect(words).toContain('17 November 1914');
      expect(words).toContain('Backs 1 fact and 1 relationship on this page');
      const open = Array.from(shown.querySelectorAll('a')).find((a) => textOf(a) === 'Open citation')!;
      expect(open.getAttribute('href')).toBe('/citations/c1#link-l1');

      chip.blur();
      vi.advanceTimersByTime(110);
      harness.detectChanges();
      expect(card()).toBeNull();
    } finally {
      vi.useRealTimers();
    }
  });

  it('counts on the Citations button the citations cited and those that only name the person, and lists none in the header', async () => {
    const named = {
      citationNameId: 'en1',
      citationId: 'c9',
      sourceId: 'src-c9',
      untrusted: { nameAsWritten: 'Juan', notes: null, sourceTitle: 'Libro c9' },
    };
    const el = await open(
      person({
        facts: [
          fact('f1', 'birth', 'event', { unsourced: false, citations: [link('l1', 'c1'), link('l2', 'c1')] }),
          fact('f2', 'residence', 'state'),
        ],
        relationships: [relationship('r1', 'child', { id: 'p2', name: 'Luis Cruz', sex: 'male' }, { citations: [link('l3', 'c2')] })],
        namedIn: [named, { ...named, citationNameId: 'en2', citationId: 'c1' }],
      }),
    );
    expect(textOf(citationsTab(el))).toBe('Citations (3)');
    expect(el.querySelector('app-person-header app-citation-chip')).toBeNull();
    expect(textOf(el.querySelector('app-person-header')!)).not.toContain('citation');
  });

  it('counts no citations on the Citations button when nothing names or is cited', async () => {
    const el = await open(person({ facts: [fact('f1', 'birth', 'event')], relationships: [], namedIn: [] }));
    expect(textOf(citationsTab(el))).toBe('Citations (0)');
  });

  it('marks an uncited relationship in the family rail with the words Life gives an uncited fact', async () => {
    const el = await open(
      person({
        facts: [],
        relationships: [
          relationship('r1', 'child', { id: 'p2', name: 'Luis Cruz', sex: 'male' }, { unsourced: true }),
          relationship('r2', 'child', { id: 'p3', name: 'Ana Cruz', sex: 'female' }, { citations: [link('l1', 'c1')] }),
        ],
      }),
    );
    expect(textOf(el.querySelector('#relationship-r1 .uncited')!)).toBe('no citation');
    expect(el.querySelector('#relationship-r1 [hlmBadge]')).toBeNull();
    expect(textOf(el.querySelector('#relationship-r2')!)).not.toContain('no citation');
    expect(textOf(el.querySelector('app-family-rail')!)).not.toContain('unsourced');
  });

  it('shows each fact and relationship with the citations it cites', async () => {
    const el = await open(person());
    const fact = el.querySelector('#fact-f1')!;
    expect(hrefs(fact)).toContain('/citations/cit1#link-l1');
    expect(hrefs(fact)).toContain('/citations/cit4#link-l2');
    expect(Array.from(fact.querySelectorAll('app-citation-chip a')).map((a) => a.getAttribute('aria-label'))).toEqual([
      'Libro cit1',
      'Libro cit4',
    ]);
    expect(fact.textContent).not.toContain('unsourced');
    openEvidence(el.querySelector('#relationship-r1')!);
    expect(hrefs(el.querySelector('#relationship-r1')!)).toContain('/citations/cit2#link-l3');

    const unsourced = el.querySelector('#fact-f2')!;
    expect(unsourced.textContent).toContain('no citation');
    expect(unsourced.querySelector('ul.citations')).toBeNull();
  });

  it('lists events and states in one list by date, events first on a day, undated last, with years and ages', async () => {
    const recorded = (id: string, citationId: string, normalized: string): CitationLinkView => ({
      ...link(id, citationId),
      recordDate: dated(normalized, normalized),
    });
    const facts = [
      fact('s0', 'burial', 'event'),
      fact('s2', 'residence', 'state', {
        placeName: 'Maribojoc',
        unsourced: false,
        citations: [recorded('l2', 'cit2', '1914-11-17'), recorded('l3', 'cit3', '1917-10-14')],
      }),
      fact('s1', 'occupation', 'state', { value: 'farmer', unsourced: false, citations: [recorded('l1', 'cit1', '1914-11-17')] }),
      fact('m1', 'marriage', 'event', { date: dated('1914-11-17', '1914-11-17') }),
      fact('b1', 'birth', 'event', {
        date: { normalized: 'abt 1891', sortDate: '1891-01-01', qualifier: 'about', calendar: 'gregorian' },
      }),
    ];
    const el = await open(person({ facts }));
    const rows = Array.from(el.querySelectorAll('section.life article.life-row'));
    expect(rows.map((r) => r.id)).toEqual(['fact-b1', 'fact-m1', 'fact-s1', 'fact-s2', 'fact-s0']);
    const year = (id: string, part: string) => textOf(el.querySelector(`#fact-${id} .life-year .${part}`) ?? document.createElement('i'));
    expect([year('b1', 'qualifier'), year('b1', 'year'), year('b1', 'age')]).toEqual(['about', '1891', '']);
    expect([year('m1', 'year'), year('m1', 'age')]).toEqual(['1914', 'age ~23']);
    expect([year('s2', 'year'), year('s2', 'to'), year('s2', 'age')]).toEqual(['1914', 'to 1917', 'age ~23']);
    expect(textOf(el.querySelector('#fact-s0 .life-year')!)).toBe('undated');
    expect(el.querySelector('#fact-b1 .life-year .undated')).toBeNull();
  });

  it('gives the age in whole years when both dates have a day, however they are written', async () => {
    const facts = [
      fact('b1', 'birth', 'event', { date: dated('1 Dec 1890', '1890-12-01') }),
      fact('m1', 'marriage', 'event', { date: dated('17 Nov 1914', '1914-11-17') }),
      fact('m2', 'marriage', 'event', { date: dated('Nov 1915', '1915-11-01') }),
    ];
    const el = await open(person({ facts }));
    const age = (id: string) => textOf(el.querySelector(`#fact-${id} .life-year .age`)!);
    expect(age('m1')).toBe('age 23');
    expect(age('m2')).toBe('age ~25');
  });

  it('nests a disagreeing birth under the preferred facts and makes one preferred', async () => {
    const marriage = (id: string, spouseId: string, spouse: string, normalized: string, sortDate: string) =>
      fact(id, 'marriage', 'event', {
        date: dated(normalized, sortDate),
        participants: [participant('p1', 'spouse', 'Juan Cruz'), participant(spouseId, 'spouse', spouse)],
      });
    const facts = [
      fact('b1', 'birth', 'event', {
        order: 0,
        date: { normalized: 'abt 1891', sortDate: '1891-01-01', qualifier: 'about', calendar: 'gregorian' },
      }),
      fact('b2', 'birth', 'event', {
        order: 1,
        date: { normalized: 'abt 1889', sortDate: '1889-01-01', qualifier: 'about', calendar: 'gregorian' },
      }),
      marriage('m1', 'a1', 'Aleja', '1914-11-17', '1914-11-17'),
      marriage('m2', 'a1', 'Aleja', '1914-11-18', '1914-11-18'),
      marriage('m3', 'r1', 'Rosa', '1925', '1925-01-01'),
      fact('s1', 'residence', 'state', { placeName: 'Maribojoc' }),
      fact('s2', 'residence', 'state', { placeName: 'Cebu' }),
    ];
    const el = await open(person({ facts }));

    const rows = Array.from(el.querySelectorAll('section.life > div > article.life-row')).map((r) => r.id);
    expect(rows).toEqual(['fact-b1', 'fact-m1', 'fact-m2', 'fact-m3', 'fact-s1', 'fact-s2']);
    const toggle = (id: string) => el.querySelector<HTMLButtonElement>(`#fact-${id} button.versions-toggle`);
    expect(textOf(toggle('b1')!)).toBe('2 versions of this birth');
    expect(toggle('b1')!.getAttribute('aria-expanded')).toBe('false');
    expect(toggle('m3')).toBeNull();
    expect(el.querySelector('#fact-b2')).toBeNull();

    toggle('b1')!.click();
    expect(toggle('m1')).toBeNull();
    TestBed.tick();
    expect(toggle('b1')!.getAttribute('aria-expanded')).toBe('true');
    const versions = Array.from(el.querySelectorAll('#fact-b1 .versions tr.version'));
    expect(versions.map((v) => v.id)).toEqual(['', 'fact-b2']);
    expect(textOf(versions[0])).toContain('Preferred');
    expect(textOf(versions[1])).not.toContain('Preferred');
    expect(textOf(versions[1])).toContain('not given');
    expect(el.querySelector('#fact-m2 .life-year')).not.toBeNull();
    expect(textOf(el.querySelector('app-person-header .life-line')!)).toBe('Born about 1891');
    expect(textOf(el.querySelector('#fact-m1 .life-year .age')!)).toBe('age ~23');

    expect(openRowMenu(versions[0]).map((item) => item.textContent?.trim())).toEqual(['Edit fact']);
    menuItem(el.querySelector('#fact-b2')!, 'Make preferred')!.click();
    const put = http.expectOne('/api/persons/p1/fact-order');
    expect(put.request.method).toBe('PUT');
    expect(put.request.body).toEqual({ factIds: ['b2', 'b1'] });
    put.flush(null, { status: 204, statusText: 'No Content' });
    await pendingRequest(http, url);
  });

  it('shows three citation chips until more are asked for', async () => {
    const cited = (n: number): CitationLinkView => ({
      ...link(`q${n}`, `c${n}`, { sourceTitle: `Libro ${n}` }),
      recordDate: n === 1 ? dated('1914-11-17', '1914-11-17') : undefined,
      locator:
        n === 1
          ? { untrusted: { locator: 'f. 153, no. 85' }, repositories: [] }
          : undefined,
    });
    const el = await open(
      person({ facts: [fact('f1', 'birth', 'event', { unsourced: false, citations: [1, 2, 3, 4, 5].map(cited) })] }),
    );
    const row = el.querySelector('#fact-f1')!;
    const chips = () => Array.from(row.querySelectorAll('ul.citations > li[data-link] > app-citation-chip'));
    expect(chips().length).toBe(3);
    expect(textOf(chips()[0])).toBe('1914 · Libro 1 · f. 153, no. 85');
    const more = findButton(row, '+2 more')!;
    expect(more).toBeDefined();
    more.click();
    TestBed.tick();
    expect(chips().length).toBe(5);
    expect(findButton(row, '+2 more')).toBeUndefined();
  });

  it('marks an uncited fact in muted words and says which of birth and death is not recorded', async () => {
    const uncited = fact('s1', 'residence', 'state', { value: 'Manila' });
    const el = await open(person({ lifeStatus: { status: 'deceased', reason: 'death', year: null }, facts: [uncited], relationships: [] }));
    const marker = el.querySelector('#fact-s1 .uncited')!;
    expect(textOf(marker)).toBe('no citation');
    expect(marker.closest('.text-muted-foreground')).not.toBeNull();
    expect(el.querySelector('#fact-s1 [hlmBadge]')).toBeNull();
    expect(textOf(el.querySelector('section.life')!)).not.toContain('unsourced');
    const gaps = Array.from(el.querySelectorAll('section.life .gap')).map(textOf);
    expect(gaps).toEqual(['No birth recorded', 'No death or burial recorded']);
    expect(el.querySelector('section.life .gap a, section.life .gap button')).toBeNull();
  });

  it('does not ask for a death or burial of a living person known from a birth date', async () => {
    const el = await open(person({ lifeStatus: { status: 'living', reason: 'birth', year: 1952 }, facts: [fact('s1', 'residence', 'state', { value: 'Manila' })], relationships: [] }));
    expect(Array.from(el.querySelectorAll('section.life .gap')).map(textOf)).toEqual(['No birth recorded']);
  });

  describe('family events', () => {
    const born = {
      normalized: 'abt 1891',
      sortDate: '1891-01-01',
      qualifier: 'about',
      calendar: 'gregorian',
    };
    const withFamilyEvents = (): PersonView =>
      person({
        sex: 'male',
        facts: [
          fact('b1', 'birth', 'event', { date: born }),
          fact('s1', 'residence', 'state', {
            value: 'Manila',
            unsourced: false,
            citations: [{ ...link('l1', 'cit1'), recordDate: dated('1917-10-14', '1917-10-14') }],
          }),
        ],
        relationships: [],
        familyEvents: [
          {
            factId: 'fb',
            type: 'birth',
            relation: 'child',
            person: { personId: 'c1', sex: 'male', untrusted: { nameAsWritten: 'Eleuterio Alagon' } },
            date: dated('1917-10-09', '1917-10-09')!,
          },
          {
            factId: 'fd',
            type: 'death',
            relation: 'parent',
            person: { personId: 'f9', sex: 'male', untrusted: { nameAsWritten: 'Agustin Alagon' } },
            date: dated('1930', '1930-01-01')!,
          },
        ],
      });

    it('shows close family events greyed in Life', async () => {
      const el = await open(withFamilyEvents());
      const rows = () => Array.from(el.querySelectorAll('section.life article.life-row'));
      expect(rows().map((r) => r.id)).toEqual(['fact-b1', 'family-fb', 'fact-s1', 'family-fd']);
      const son = el.querySelector('#family-fb')!;
      expect(son.classList.contains('family')).toBe(true);
      expect(textOf(son.querySelector('.life-line')!)).toBe('Son Eleuterio Alagon born, 9 October 1917');
      expect(textOf(son.querySelector('.age')!)).toBe('age ~26');
      expect(son.querySelector('a')!.getAttribute('href')).toBe('/persons/c1#fact-fb');
      expect(son.querySelector('button.row-action')).toBeNull();
      expect(textOf(el.querySelector('#family-fd .life-line')!)).toBe('Father Agustin Alagon died, 1930');
      expect(Array.from(el.querySelectorAll('button')).some((b) => textOf(b).startsWith('Family events'))).toBe(false);
    });

    it("shows a fact the person is on only as a parent as a child's event", async () => {
      const shown = withFamilyEvents();
      // The person is its only participant, as every write leaves a fact that is not a marriage.
      const childBirth = fact('pb', 'birth', 'event', {
        date: dated('1919-03-02', '1919-03-02'),
        placeName: 'Maribojoc',
        participants: [participant('p1', 'parent', 'Antonio Alagon')],
        unsourced: false,
        citations: [link('l9', 'c19')],
      });
      const el = await open({ ...shown, facts: [...shown.facts, childBirth] });
      const ids = () => Array.from(el.querySelectorAll('section.life article.life-row')).map((r) => r.id);
      expect(ids()).toEqual(['fact-b1', 'family-fb', 'fact-s1', 'fact-pb', 'family-fd']);
      const row = el.querySelector('#fact-pb')!;
      expect(textOf(row.querySelector('.life-line')!)).toContain('Birth of a child: 2 March 1919, Maribojoc');
      expect(textOf(row.querySelector('.age')!)).toBe('age ~28');
      expect(row.querySelector('.alternative')).toBeNull();
      expect(el.querySelector('#fact-b1 .alternative')).toBeNull();
      expect(row.querySelector('button.row-action')!.getAttribute('aria-label')).toBe('Edit Birth of a child, 1919');
      expect(row.querySelector('app-citation-chip a[href="/citations/c19#link-l9"]')).not.toBeNull();

      await pressCitations(el);
      const card = el.querySelector('#citation-c19')!;
      expect(textOf(card.querySelector('.support-line')!)).toBe('Birth of a child: 2 March 1919, Maribojoc');
    });

    it("titles the edit dialog of a fact the person is on only as a parent as a child's event", async () => {
      const childBirth = fact('pb', 'birth', 'event', { participants: [participant('p1', 'parent', 'Antonio Alagon')] });
      const el = await open(person({ facts: [childBirth] }));
      el.querySelector<HTMLButtonElement>('#fact-pb button.row-action')!.click();
      await dialogDrawn('app-fact-dialog');
      expect(textOf(document.body.querySelector('app-fact-dialog [hlmDialogTitle]')!)).toBe('Edit birth of a child');
      document.body.querySelectorAll('.cdk-overlay-container').forEach((c) => (c.innerHTML = ''));
    });

    it('words a state the person is on as a parent as their own', async () => {
      const occupation = fact('po', 'occupation', 'state', {
        value: 'labrador',
        participants: [participant('p1', 'parent', 'Antonio Alagon')],
      });
      const el = await open(person({ facts: [occupation] }));
      expect(textOf(el.querySelector('#fact-po .life-line')!)).toContain('Occupation: labrador');
    });
  });

  it('gives each fact and relationship one labelled Edit button and no row menu', async () => {
    const base = person();
    const birth = fact('f2', 'birth', 'event', {
      date: { normalized: 'abt 1891', sortDate: '1891-01-01', qualifier: 'about', calendar: 'gregorian' },
    });
    const el = await open(person({ facts: [base.facts[0], birth] }));
    const actions = (row: Element) => Array.from(row.querySelectorAll('button.row-action'));
    expect(actions(el.querySelector('#fact-f2')!).map((b) => b.getAttribute('aria-label'))).toEqual(['Edit Birth, about 1891']);
    expect(actions(el.querySelector('#fact-f1')!).map((b) => b.getAttribute('aria-label'))).toEqual(['Edit Baptism, undated']);
    expect(actions(el.querySelector('#relationship-r1')!).map((b) => b.getAttribute('aria-label'))).toEqual([
      'Edit relationship with Luis Cruz',
    ]);
    const menus = Array.from(el.querySelectorAll('button.row-menu')).filter(
      (b) => !b.closest('header') && !sectionTitled(el, 'Names')?.contains(b) && !sectionTitled(el, 'External IDs')?.contains(b),
    );
    expect(menus).toEqual([]);
  });

  it('names the memos linked to a fact and to a relationship on their rows', async () => {
    const el = await open(person(), '/persons/p1', [memo('nf', { factIds: ['f1'] }), memo('nr', { relationshipIds: ['r1'] }), memo('np')]);

    expect(memosNamed(el.querySelector('#fact-f1')!)).toEqual(['/memos/nf']);
    expect(textOf(el.querySelector('#fact-f1 app-memo-line')!)).toBe('Memos: Memo nf');
    expect(memosNamed(el.querySelector('#relationship-r1')!)).toEqual(['/memos/nr']);
    expect(memosNamed(el.querySelector('#fact-f2')!)).toEqual([]);
    expect(textOf(el.querySelector('#fact-f2')!)).not.toContain('Memos');
  });

  it("names a fact's memos on its row of the versions table", async () => {
    const el = await open(
      person({
        facts: [
          fact('b1', 'birth', 'event', { date: dated('1891-01-01', '1891-01-01') }),
          fact('b2', 'birth', 'event', { date: dated('1892-01-01', '1892-01-01'), order: 1 }),
        ],
      }),
      '/persons/p1',
      [memo('nb', { factIds: ['b2'] })],
    );
    el.querySelector<HTMLButtonElement>('button.versions-toggle')!.click();
    TestBed.tick();
    const versions = Array.from(el.querySelectorAll('.versions tr.version'));
    expect(versions.map(memosNamed)).toEqual([[], ['/memos/nb']]);
  });

  it("keeps one person's memos off the next person's rows while theirs are read", async () => {
    await open(person(), '/persons/p1', [memo('nf', { factIds: ['f1'] })]);
    const navigation = harness.navigateByUrl('/persons/p2');
    (await pendingRequest(http, '/api/persons/p2')).flush(person({ id: 'p2' }));
    await navigation;
    await harness.fixture.whenStable();
    harness.detectChanges();
    const el = harness.routeNativeElement as HTMLElement;
    expect(memosNamed(el.querySelector('#fact-f1')!)).toEqual([]);
    await answerMemos([]);
  });

  it('lays the person out as Life, then a flat rail of Family, Possibly the same person, Associations, Names, External IDs and Memos', async () => {
    const el = await open(person());
    const titles = Array.from(el.querySelectorAll('h2')).map((h) => h.textContent?.trim());
    expect(titles).toEqual(['Family', 'Possibly the same person', 'Associations', 'Names', 'External IDs', 'Memos']);
    expect(el.querySelectorAll('[hlmCard]').length).toBe(0);
    const grid = el.querySelector('.rail')!.parentElement!;
    expect(grid.className).toContain('lg:grid-cols-[minmax(0,1fr)_19rem]');
    expect(grid.children[0].querySelector('app-life-list')).not.toBeNull();
    expect(grid.children[1].classList.contains('rail')).toBe(true);
    expect(el.querySelector('section.life')!.closest('[hlmCard]')).toBeNull();
    expect(el.querySelector('#fact-f2 .uncited')?.textContent).toContain('no citation');
  });

  it('shows no stored term', async () => {
    const base = person();
    const el = await open(
      person({
        sex: 'male',
        lifeStatus: { status: 'unknown', reason: 'no_dates', year: null },
        names: [
          {
            ...base.names[0],
            parts: [
              { type: 'given', untrusted: { value: 'Juan' } },
              { type: 'paternal_surname', untrusted: { value: 'Cruz' } },
            ],
          },
        ],
        facts: [
          fact('f8', 'occupation', 'state', { value: 'labrador', date: dated('1914', '1914-01-01') }),
          fact('f9', 'baptism', 'event'),
        ],
        relationships: [relationship('r9', 'child', { id: 'p2', name: 'Luis Cruz', sex: 'male' })],
        externalIds: [{ id: 'x1', system: 'familysearch', untrusted: { value: 'ABCD-123' } }],
      }),
    );
    const text = el.textContent ?? '';
    expect(text).not.toMatch(/[a-z]_[a-z]/);
    expect(text).not.toContain('male,');
    expect(text).not.toContain('familysearch');
    expect(textOf(el.querySelector('app-person-header .meta')!)).toBe('Male · Life status unknown');
    expect(text).toContain('Given name');
    expect(text).toContain('Juan');
    expect(text).toContain('Paternal surname');
    expect(text).toContain('Cruz');
    expect(text).toContain('ABCD-123');
    expect(text).toContain('FamilySearch');
    expect(text).not.toContain('Preferred');
  });

  it('shows each name by its parts and the spellings the citations write', async () => {
    const named = (id: string, name: string) => ({
      citationNameId: id,
      citationId: `cit-${id}`,
      sourceId: `src-${id}`,
      untrusted: { nameAsWritten: name, notes: null, sourceTitle: `Libro ${id}` },
    });
    const el = await open(
      person({
        names: [
          {
            id: 'n1',
            order: 0,
            untrusted: { nameAsWritten: 'Tomasa Molina' },
            type: null,
            sortKey: 'molina tomasa',
            parts: [
              { type: 'given', untrusted: { value: 'Tomasa' } },
              { type: 'paternal_surname', untrusted: { value: 'Molina' } },
            ],
          },
        ],
        namedIn: [named('en1', 'Tomasa Molinsa'), named('en2', 'TOMASA MOLINSA'), named('en3', 'Tomasa Molina')],
      }),
    );
    const card = el.querySelector('section.names')!;
    const parts = Array.from(card.querySelectorAll('.name-part')).map((part) => ({
      value: textOf(part.querySelector('.part-value')!),
      label: textOf(part.querySelector('.part-label')!),
    }));
    expect(parts).toEqual([
      { value: 'Tomasa', label: 'Given name' },
      { value: 'Molina', label: 'Paternal surname' },
    ]);
    expect(textOf(card)).not.toContain('Preferred');
    const written = textOf(card.querySelector('p.written-as')!);
    expect(written).toContain('Written as');
    expect(written.match(/Tomasa Molinsa/gi)).toHaveLength(1);
    expect(written).not.toContain('Tomasa Molina ');
    expect(written).not.toMatch(/Tomasa Molina$/);
  });

  it('says how the citations write the name when every spelling is one of the names', async () => {
    const el = await open(
      person({
        namedIn: [
          { citationNameId: 'en1', citationId: 'cit1', sourceId: 'src-cit1', untrusted: { nameAsWritten: 'JUAN CRUZ', notes: null, sourceTitle: 'Libro cit1' } },
        ],
      }),
    );
    expect(textOf(el.querySelector('p.written-as')!)).toBe('Written as in the citations: Juan Cruz');
  });

  it('lists the citations that name the person', async () => {
    const el = await open(person());
    await pressCitations(el);
    expect(textOf(el.querySelector('#citation-cit1 .writes-name')!)).toBe('Writes the name as “Juan Krus”');
    expect(textOf(el.querySelector('#citation-cit1 app-clamped-notes .notes')!)).toBe('padrino');
    expect(el.querySelector('.named-in')).toBeNull();
    await pressNaming(el);
    const named = el.querySelector('.named-in')!;
    expect(named.textContent).toContain('Juan Cruz Sr');
    expect(named.textContent).toContain('Libro cit3');
    expect(named.textContent).not.toContain('Juan Krus');
    expect(hrefs(named)).toEqual(['/citations/cit3']);
  });

  it('says a naming citation does not transcribe the name and links it by its source', async () => {
    const citation = {
      citationNameId: 'en9',
      citationId: 'cit9',
      sourceId: 'src-cit9',
      untrusted: { nameAsWritten: null, notes: 'padrino', sourceTitle: 'Libro cit9' },
    };
    const el = await open(person({ namedIn: [citation] }));
    await pressCitations(el);
    await pressNaming(el);
    expect(textOf(el.querySelector('#citation-cit9 .writes-name')!)).toBe('Names the person, the name not transcribed');
    expect(textOf(el.querySelector('#citation-cit9 h3 a')!)).toBe('Libro cit9');
  });

  it('leaves "more" out of the naming toggle when no citation is cited above it', async () => {
    const named = {
      citationNameId: 'en9',
      citationId: 'cit9',
      sourceId: 'src-cit9',
      untrusted: { nameAsWritten: 'Juan', notes: null, sourceTitle: 'Libro cit9' },
    };
    const el = await open(person({ facts: [], relationships: [], namedIn: [named] }));
    await pressCitations(el);
    expect(textOf(el.querySelector('button.naming-toggle')!)).toBe('1 citation names this person and supports no fact or relationship');
  });

  it('says none yet when no citation names the person or is cited', async () => {
    const el = await open(person({ facts: [fact('f2', 'birth', 'event')], relationships: [], namedIn: [] }));
    await pressCitations(el);
    const citations = el.querySelector('app-citations-view')!;
    expect(textOf(citations)).toContain('none yet');
    expect(citations.querySelector('.named-in')).toBeNull();
    expect(citations.querySelector('.naming-toggle')).toBeNull();
  });

  it('regroups the facts and relationships under each citation when Citations is chosen and keeps the choice in the address', async () => {
    const recordOf1914 = { recordDate: dated('1914-11-17', '1914-11-17') };
    const birth = fact('b1', 'birth', 'event', {
      date: { normalized: 'abt 1891', sortDate: '1891-01-01', qualifier: 'about', calendar: 'gregorian' },
      unsourced: false,
      citations: [{ ...link('l1', 'c14'), ...recordOf1914 }],
    });
    const residence = fact('s1', 'residence', 'state', {
      placeName: 'Maribojoc',
      unsourced: false,
      citations: [link('l2', 'cu')],
    });
    const father = relationship('r1', 'child', { id: 'p2', name: 'Agustin Alagon', sex: 'male' }, {
      citations: [{ ...link('l3', 'c14'), ...recordOf1914 }],
    });
    const named = (id: string, citationId: string, name: string, notes: string | null) => ({
      citationNameId: id,
      citationId,
      sourceId: `src-${citationId}`,
      untrusted: { nameAsWritten: name, notes, sourceTitle: `Libro ${citationId}` },
    });
    const el = await open(
      person({
        facts: [birth, residence],
        relationships: [father],
        namedIn: [named('en1', 'c14', 'Antonio Alagon', 'soltero'), named('en2', 'c9', 'Antonio Alagon', 'padrino')],
      }),
    );

    await pressCitations(el);

    expect(TestBed.inject(Router).url).toBe('/persons/p1?view=citations');
    expect(textOf(citationsTab(el))).toBe('Citations (3)');
    expect(citationsTab(el).getAttribute('aria-selected')).toBe('true');
    expect(findButton(el, 'Life')!.getAttribute('aria-selected')).toBe('false');
    expect(el.querySelector('app-life-list')).toBeNull();
    const cards = Array.from(el.querySelectorAll('app-citations-view [id^="citation-"]')).map((c) => c.id);
    expect(cards).toEqual(['citation-c14', 'citation-cu']);
    const card = textOf(el.querySelector('#citation-c14')!);
    for (const said of [
      '17 November 1914',
      'Libro c14',
      'Birth: about 1891',
      'Son of Agustin Alagon',
      'Writes the name as “Antonio Alagon”',
      'soltero',
    ]) {
      expect(card).toContain(said);
    }
    expect(card).not.toContain('Residence');
    expect(textOf(el.querySelector('#citation-cu')!)).toContain('Residence: Maribojoc');
    expect(textOf(el.querySelector('app-citations-view')!)).toContain('1 more citation names this person and supports no fact or relationship');

    await press(el, 'Life');
    expect(TestBed.inject(Router).url).toBe('/persons/p1');
    expect(el.querySelector('app-life-list')).not.toBeNull();
    expect(el.querySelector('app-citations-view')).toBeNull();
  });

  it("words a citation's facts and relationships as Life does, with whom an event was, the written role and a tie's type and status", async () => {
    const cited = (id: string) => ({ unsourced: false, citations: [link(id, 'c20')] });
    const baptism = fact('f1', 'baptism', 'event', {
      ...cited('l1'),
      participants: [
        { ...participant('p1', 'parent', 'Juan Cruz'), untrusted: { roleAsWritten: 'padre', nameAsWritten: 'Juan Cruz' } },
        participant('p5', 'child', 'Pedro Cruz'),
      ],
    });
    const marriage = fact('f2', 'marriage', 'event', {
      ...cited('l2'),
      participants: [participant('p1', 'spouse', 'Juan Cruz'), participant('p7', 'spouse', 'Aleja Ramasola')],
    });
    const el = await open(
      person({
        facts: [baptism, marriage],
        relationships: [
          relationship('r1', 'child', { id: 'p2', name: 'Agustin Alagon', sex: 'male' }, { status: 'disproven', citations: [link('l3', 'c20')] }),
          relationship('r2', 'parent', { id: 'p5', name: 'Pedro Cruz', sex: 'male' }, { relationshipType: 'adopted', citations: [link('l4', 'c20')] }),
        ],
        namedIn: [],
      }),
    );
    await pressCitations(el);
    const lines = Array.from(el.querySelectorAll('#citation-c20 .support-line')).map(textOf);
    expect(lines).toEqual([
      'Baptism of a child "padre"',
      'Marriage with Aleja Ramasola',
      'Son of Agustin Alagon disproven',
      'Father of Pedro Cruz (adopted)',
    ]);
    expect(el.querySelector('#citation-c20 s')!.textContent).toBe('Agustin Alagon');
  });

  it('opens Life when the address names a fact', async () => {
    const el = await open(person(), '/persons/p1?view=citations#fact-f1');
    expect(el.querySelector('#fact-f1')).not.toBeNull();
    expect(el.querySelector('app-citations-view')).toBeNull();
    expect(findButton(el, 'Life')!.getAttribute('aria-selected')).toBe('true');
  });

  it('opens Citations when the address asks for it', async () => {
    const el = await open(person(), '/persons/p1?view=citations');
    expect(el.querySelector('app-citations-view')).not.toBeNull();
    expect(el.querySelector('app-life-list')).toBeNull();
  });

  it('shows a message for an unknown person', async () => {
    const el = await open(null);
    expect(missingRecordNotice(el)).toEqual({
      heading: 'No such person',
      words: 'They may have been deleted or merged.',
      link: ['See all people', '/persons'],
    });
  });

  it('links the spouse of a marriage fact and the other person of a relationship', async () => {
    const marriage = fact('f8', 'marriage', 'event', {
      participants: [participant('p1', 'spouse', 'Juan Cruz'), participant('p7', 'spouse', 'Aleja Ramasola')],
    });
    const el = await open(person({ facts: [marriage] }));
    expect(hrefs(el.querySelector('#fact-f8')!)).toContain('/persons/p7');
    expect(hrefs(el.querySelector('#relationship-r1')!)).toContain('/persons/p2');
  });

  it('still loads the next person after a load fails', async () => {
    const harness = await RouterTestingHarness.create('/persons/p1');
    (await pendingRequest(http, url)).flush('down', { status: 500, statusText: 'Server Error' });
    await harness.fixture.whenStable();

    await harness.navigateByUrl('/persons/p2');
    (await pendingRequest(http, '/api/persons/p2')).flush(person({ id: 'p2' }));
    await harness.fixture.whenStable();
    harness.detectChanges();
    expect((harness.routeNativeElement as HTMLElement).textContent).toContain('Juan Cruz');
  });

  it('loads the person when Try again is pressed after a failure', async () => {
    const harness = await RouterTestingHarness.create('/persons/p1');
    const el = await loadOnTryAgain(harness, http, url, person());
    expect(el.querySelector('h1')?.textContent).toContain('Juan Cruz');
  });

  it('says the page could not be loaded when the server fails', async () => {
    const harness = await RouterTestingHarness.create('/persons/p1');
    (await pendingRequest(http, url)).flush('down', { status: 500, statusText: 'Server Error' });
    await harness.fixture.whenStable();
    harness.detectChanges();
    const alert = (harness.routeNativeElement as HTMLElement).querySelector('[role="alert"]');
    expect(alert?.textContent).toContain('Could not load this page');
  });

  it('says none yet in each section that has nothing to show', async () => {
    const el = await open(person({ facts: [], relationships: [], externalIds: [], namedIn: [] }));
    const sections = Array.from(el.querySelectorAll('section.family, section.names'));
    const said = Object.fromEntries(
      sections.map((section) => [section.querySelector('h2')!.textContent!.trim(), section.textContent!.includes('none yet')]),
    );
    expect(said).toEqual({ Family: true, Names: false });
    // The Life list's gap lines already say what is missing, so it adds no "none yet" of its own.
    const life = el.querySelector('section.life')!;
    expect(life.textContent).not.toContain('none yet');
    expect(Array.from(life.querySelectorAll('.gap')).map(textOf)).toEqual(['No birth recorded', 'No death or burial recorded']);
    expect(el.querySelector('.life-row')).toBeNull();
  });

  it("shows the family with life years, siblings, each spouse with the children they share and each tie's evidence on request", async () => {
    const life = (birth?: string, death?: string): LifeDatesView => ({
      birth: birth ? dated(birth, `${birth}-01-01`)! : null,
      death: death ? dated(death, `${death}-01-01`)! : null,
    });
    const related = (id: string, name: string, sex: string, l?: LifeDatesView): RelatedPersonView => ({
      personId: id,
      sex,
      untrusted: { nameAsWritten: name },
      life: l ?? null,
    });
    const agustin = related('p2', 'Agustin Alagon', 'male', life('1870', '1930'));
    const tomasa = related('p3', 'Tomasa Molina', 'female');
    const aleja = related('p4', 'Aleja Ramasola', 'female', life('1892'));
    const rosa = related('p6', 'Rosa Cruz', 'female');
    const tie = (id: string, role: string, other: RelatedPersonView, overrides = {}) => ({
      ...relationship(id, role, { id: other.personId, name: other.untrusted.nameAsWritten ?? '', sex: other.sex }, overrides),
      otherPerson: other,
    });
    const el = await open(
      person({
        facts: [
          fact('m1', 'marriage', 'event', {
            date: dated('1914-11-17', '1914-11-17'),
            participants: [participant('p1', 'spouse', 'Juan Cruz', 'male'), { ...participant('p4', 'spouse', 'Aleja Ramasola', 'female'), life: life('1892') }],
          }),
        ],
        couples: [{ person: aleja, relation: 'spouse', marks: [mark('m1', 'marriage', '1914-11-17')], factIds: ['m1'] }],
        relationships: [
          tie('r1', 'child', agustin, {
            citations: [link('l1', 'cit1'), link('l2', 'cit1'), link('l3', 'cit2')],
          }),
          tie('r2', 'child', tomasa),
          tie('r3', 'child', rosa, { status: 'disproven' }),
          tie('r4', 'parent', related('c1', 'Ana Cruz', 'female', life('1915')), { coParents: [aleja] }),
          tie('r5', 'parent', related('c2', 'Ben Cruz', 'male', life(undefined, '1930')), { coParents: [rosa] }),
        ],
        siblings: [
          {
            person: related('s1', 'Ben Alagon', 'male', life('1895', '1960')),
            through: [
              { parent: agustin, relationshipType: 'birth', status: null },
              { parent: tomasa, relationshipType: 'birth', status: null },
            ],
          },
          { person: related('s2', 'Carla Alagon', 'female'), through: [{ parent: agustin, relationshipType: 'step', status: null }] },
        ],
      }),
    );
    const rail = el.querySelector('app-family-rail')!;
    const father = rail.querySelector('#relationship-r1')!;
    expect(textOf(father)).toContain('Agustin Alagon 1870 – 1930 Father · 2 citations');
    expect(father.querySelector('app-citation-chip')).toBeNull();
    expect(father.querySelector('button.row-action')!.getAttribute('aria-label')).toBe('Edit relationship with Agustin Alagon');

    const rosaRow = rail.querySelector('#relationship-r3')!;
    expect(textOf(rosaRow.querySelector('s')!)).toBe('Rosa Cruz');
    expect(textOf(rosaRow)).toContain('Mother · disproven');

    const siblings = Array.from(rail.querySelectorAll('section')).find((g) => g.querySelector('h3')?.textContent?.trim() === 'Siblings')!;
    const rows = Array.from(siblings.querySelectorAll('article')).map(textOf);
    expect(rows).toHaveLength(2);
    expect(rows[0]).toBe('Ben Alagon 1895 – 1960 Brother');
    expect(rows[1]).toBe('Carla Alagon Sister · through Agustin Alagon · step');

    const families = Array.from(rail.querySelectorAll('section')).find((g) => g.querySelector('h3')?.textContent?.trim() === 'Spouses and children')!;
    const units = Array.from(families.querySelectorAll('.family-unit'));
    expect(units).toHaveLength(2);
    const spouse = units[0].querySelector('article.spouse-row')!;
    expect(textOf(spouse)).toBe('Aleja Ramasola b. 1892 Wife · m. 17 November 1914');
    expect(spouse.querySelector('button.row-action')).toBeNull();
    expect(Array.from(units[0].querySelectorAll('.children article')).map((a) => a.id)).toEqual(['relationship-r4']);
    expect(textOf(rail.querySelector('#relationship-r4')!)).toContain('Ana Cruz b. 1915 Daughter');

    expect(textOf(units[1].querySelector('.co-parents a')!)).toBe('Rosa Cruz');
    expect(textOf(units[1].querySelector('.co-parents .meta')!)).toBe('No marriage recorded');
    expect(Array.from(units[1].querySelectorAll('.children article')).map((a) => a.id)).toEqual(['relationship-r5']);
    expect(textOf(rail.querySelector('#relationship-r5')!)).toContain('Ben Cruz d. 1930 Son');

    const toggle = father.querySelector<HTMLButtonElement>('button.evidence-toggle')!;
    expect(toggle.getAttribute('aria-expanded')).toBe('false');
    toggle.click();
    TestBed.tick();
    expect(toggle.getAttribute('aria-expanded')).toBe('true');
    expect(father.querySelectorAll('app-citation-chip').length).toBe(3);
  });

  it('says who is the father, the mother, the wife and the child', async () => {
    const el = await open(
      person({
        facts: [fact('f8', 'marriage', 'event', { participants: [participant('p1', 'spouse', 'Juan Cruz', 'male'), participant('p4', 'spouse', 'Aleja Ramasola', 'female')] })],
        couples: [{ person: { personId: 'p4', sex: 'female', untrusted: { nameAsWritten: 'Aleja Ramasola' } }, relation: 'spouse', marks: [], factIds: ['f8'] }],
        relationships: [
          relationship('r1', 'child', { id: 'p2', name: 'Agustin Alagon', sex: 'male' }),
          relationship('r2', 'child', { id: 'p3', name: 'Tomasa Molina', sex: 'female' }, { relationshipType: 'adopted', status: 'challenged' }),
          relationship('r4', 'parent', { id: 'p5', name: 'Eleuterio Alagon', sex: 'unknown' }),
        ],
      }),
    );
    const family = el.querySelector('section.family')!;
    const groups = Array.from(family.querySelectorAll('section'));
    const group = (heading: string) => groups.find((g) => g.querySelector('h3')?.textContent?.trim() === heading)!;
    const text = (e: Element) => (e.textContent ?? '').replace(/\s+/g, ' ');

    expect(text(group('Parents'))).toContain('Agustin Alagon Father ');
    expect(text(group('Parents'))).toContain('Tomasa Molina Mother · adopted Challenged');
    expect(text(group('Spouses and children'))).toContain('Aleja Ramasola Wife');
    expect(text(family.querySelector('.unrecorded')!)).toBe('Other parent not recorded');
    expect(text(el.querySelector('#relationship-r4')!)).toContain('Eleuterio Alagon Child');
    const agustin = text(el.querySelector('#relationship-r1')!);
    expect(agustin).not.toContain('(birth)');
    expect(agustin).not.toContain('Proven');
    const page = text(el);
    expect(page).not.toContain('child:');
    expect(page).not.toContain('parent:');
    expect(page).not.toContain('parent_child');
  });

  it('lists each couple once with how it began and ended under Spouses and partners', async () => {
    const aleja: RelatedPersonView = { personId: 'p4', sex: 'female', untrusted: { nameAsWritten: 'Aleja Ramasola' }, life: null };
    const lia: RelatedPersonView = { personId: 'p9', sex: 'female', untrusted: { nameAsWritten: 'Lia Soriano' }, life: null };
    const on = (id: string, type: string, normalized: string, citationId: string, notes: string | null = null) =>
      fact(id, type, 'event', {
        date: dated(normalized, normalized.length === 4 ? `${normalized}-01-01` : normalized),
        notes,
        unsourced: false,
        participants: [participant('p1', 'spouse', 'Juan Cruz', 'male'), participant('p4', 'spouse', 'Aleja Ramasola', 'female')],
        citations: [link(`k-${id}`, citationId)],
      });
    const el = await open(
      person({
        facts: [
          on('m1', 'marriage', '1914-11-17', 'cit1', 'Civil ceremony'),
          on('m2', 'marriage', '1915', 'cit2'),
          on('d1', 'divorce', '1930', 'cit1'),
          fact('pt1', 'partnership', 'state', { value: 'common law', date: dated('1920', '1920-01-01'), participants: [participant('p1', 'partner', 'Juan Cruz'), participant('p9', 'partner', 'Lia Soriano')] }),
        ],
        couples: [
          {
            person: aleja,
            relation: 'spouse',
            marks: [mark('m1', 'marriage', '1914-11-17', 'civil'), mark('m2', 'marriage', '1915', 'religious'), mark('d1', 'divorce', '1930')],
            factIds: ['m1', 'm2', 'd1'],
          },
          { person: lia, relation: 'partner', marks: [mark('pt1', 'partnership', '1920', 'common law')], factIds: ['pt1'] },
        ],
        relationships: [relationship('r4', 'parent', { id: 'c1', name: 'Ana Cruz', sex: 'female' }, { coParents: [aleja] })],
      }),
    );
    const rail = el.querySelector('app-family-rail')!;
    const group = Array.from(rail.querySelectorAll('section')).find((g) => g.querySelector('h3')?.textContent?.trim() === 'Spouses and partners and children')!;
    const units = Array.from(group.querySelectorAll('.family-unit'));
    expect(units).toHaveLength(2);
    expect(textOf(units[0].querySelector('article.spouse-row')!)).toContain('Aleja Ramasola Wife · m. 17 November 1914 (civil) · m. 1915 (religious) · div. 1930');
    expect(Array.from(units[0].querySelectorAll('.children article')).map((a) => a.id)).toEqual(['relationship-r4']);
    expect(textOf(units[1].querySelector('article.spouse-row')!)).toContain('Lia Soriano Partner · partner 1920 (common law)');
    expect(units[0].querySelector('.co-parents')).toBeNull();

    const toggle = units[0].querySelector<HTMLButtonElement>('button.evidence-toggle')!;
    expect(textOf(toggle)).toBe('2 citations');
    toggle.click();
    TestBed.tick();
    expect(units[0].querySelectorAll('app-citation-chip').length).toBe(2);
    expect(textOf(units[0].querySelector('.evidence .notes')!)).toBe('Civil ceremony');
  });

  it('heads the family Spouses or Partners when only one kind is present', async () => {
    const other = (id: string, name: string): RelatedPersonView => ({ personId: id, sex: 'female', untrusted: { nameAsWritten: name }, life: null });
    const couples = (relation: 'spouse' | 'partner') => [{ person: other('p4', 'Aleja Ramasola'), relation, marks: [], factIds: [] }];
    const el = await open(person({ relationships: [], couples: couples('spouse') }));
    const headings = () => Array.from(el.querySelectorAll('section.family h3')).map(textOf);
    expect(headings()).toEqual(['Spouses']);

    await harness.navigateByUrl('/persons/p2');
    (await pendingRequest(http, '/api/persons/p2')).flush(person({ id: 'p2', relationships: [], couples: couples('partner') }));
    await harness.fixture.whenStable();
    harness.detectChanges();
    expect(headings()).toEqual(['Partners']);
  });

  it('lists each spouse once from the couples and by their sex', async () => {
    const el = await open(
      person({
        couples: [
          { person: { personId: 'p7', sex: 'female', untrusted: { nameAsWritten: 'Aleja Ramasola' } }, relation: 'spouse', marks: [], factIds: ['m1', 'm3'] },
          { person: { personId: 'p8', sex: null, untrusted: { nameAsWritten: 'Pat Cruz' } }, relation: 'spouse', marks: [], factIds: ['m2'] },
        ],
        relationships: [],
      }),
    );
    const spouses = Array.from(el.querySelectorAll('section.family section')).find((g) => g.querySelector('h3')?.textContent?.trim() === 'Spouses')!;
    const lines = Array.from(spouses.querySelectorAll('article')).map(textOf);
    expect(lines).toEqual(['Aleja Ramasola Wife', 'Pat Cruz Spouse']);
    expect(hrefs(spouses)).toEqual(['/persons/p7', '/persons/p8']);
    expect(el.querySelector('section.family')!.textContent).not.toContain('none yet');

  });

  it('shows no Spouses group and says none yet when the person has no marriage fact and no relationship', async () => {
    const none = await open(person({ facts: [], relationships: [] }));
    expect(Array.from(none.querySelectorAll('section.family h3'))).toEqual([]);
    expect(none.querySelector('section.family')!.textContent).toContain('none yet');
  });

  it('groups children under their other parents', async () => {
    const aleja = { personId: 'p4', sex: 'female', untrusted: { nameAsWritten: 'Aleja Ramasola' } };
    const maria = { personId: 'p5', sex: 'female', untrusted: { nameAsWritten: 'Maria Lopez' } };
    const child = (id: string, name: string, coParents: PersonView['relationships'][number]['coParents']) =>
      relationship(id, 'parent', { id: `c-${id}`, name, sex: 'male' }, { coParents });
    const text = (e: Element) => (e.textContent ?? '').replace(/\s+/g, ' ').trim();
    const el = await open(
      person({
        relationships: [child('r1', 'Ana', [aleja]), child('r2', 'Ben', [aleja]), child('r3', 'Cho', []), child('r4', 'Dan', [maria])],
      }),
    );
    const children = el.querySelector('section.family section')!;
    expect(text(children.querySelector('h3')!)).toBe('Children');
    const units = Array.from(children.querySelectorAll('.family-unit')).map((unit) => [
      Array.from(unit.querySelectorAll('.co-parents a, .co-parents .meta, .unrecorded')).map(text).join(' / '),
      ...Array.from(unit.querySelectorAll('.children article')).map((a) => a.id),
    ]);
    expect(units).toEqual([
      ['Aleja Ramasola / No marriage recorded', 'relationship-r1', 'relationship-r2'],
      ['Maria Lopez / No marriage recorded', 'relationship-r4'],
      ['Other parent not recorded', 'relationship-r3'],
    ]);
  });

  it('gives children who have no other parent no heading', async () => {
    const child = (id: string, name: string) => relationship(id, 'parent', { id: `c-${id}`, name, sex: 'male' });
    const plain = await open(person({ relationships: [child('r1', 'Ana'), child('r2', 'Ben')] }));
    expect(plain.querySelectorAll('section.family article').length).toBe(2);
    expect(plain.querySelector('section.family .family-unit')).toBeNull();
    expect(plain.querySelector('section.family')!.textContent).not.toContain('Other parent not recorded');
  });

  it('leaves out a group that has no rows', async () => {
    const el = await open(person({ relationships: [] }));
    expect(Array.from(el.querySelectorAll('section.family h3'))).toEqual([]);
  });

  it('words a state as of its date and an event by its date', async () => {
    const facts = [
      fact('s1', 'occupation', 'state', { value: 'carpintero', date: dated('1914-11-17', '1914-11-17') }),
      fact('s2', 'residence', 'state', { placeName: 'Maribojoc', date: dated('1914-11-17', '1914-11-17') }),
      fact('s3', 'occupation', 'state', { value: 'Fiscal', placeName: 'Jandig', date: dated('1914', '1914-01-01') }),
      fact('e1', 'death', 'event', { value: 'fiebre', date: dated('abt 1950', '1950-01-01') }),
      fact('e2', 'baptism', 'event', { date: dated('1917-10-14', '1917-10-14') }),
      fact('e3', 'birth', 'event'),
    ];
    const el = await open(person({ facts }));
    const text = (id: string) => (el.querySelector(`#fact-${id}`)!.textContent ?? '').replace(/\s+/g, ' ');

    expect(text('s1')).toContain('Occupation: carpintero, as of 17 November 1914');
    expect(text('s2')).toContain('Residence: Maribojoc, as of 17 November 1914');
    expect(text('s3')).toContain('Occupation: Fiscal, Jandig, as of 1914');
    expect(text('e1')).toContain('Death: about 1950, fiebre');
    expect(text('e1')).not.toContain('as of');
    expect(text('e2')).toContain('Baptism: 14 October 1917');
    expect(text('e3')).toContain('Birth');

    const order = Array.from(el.querySelectorAll('.life-row')).map((a) => a.id);
    expect(order).toEqual(['fact-s3', 'fact-s1', 'fact-s2', 'fact-e2', 'fact-e1', 'fact-e3']);

    const page = el.textContent ?? '';
    expect(page).not.toContain('subject');
  });

  it('says who a marriage was with', async () => {
    const marriage = fact('f8', 'marriage', 'event', {
      participants: [participant('p1', 'spouse', 'Juan Cruz'), participant('p7', 'spouse', 'Aleja Ramasola')],
    });
    const el = await open(person({ facts: [marriage] }));
    const row = el.querySelector('#fact-f8')!;
    expect((row.textContent ?? '').replace(/\s+/g, ' ')).toContain('with Aleja Ramasola');
    expect(hrefs(row)).toContain('/persons/p7');
    expect(hrefs(row)).not.toContain('/persons/p1');
  });

  it('keeps a space between who a marriage was with and the role the record writes', async () => {
    const marriage = fact('f8', 'marriage', 'event', {
      participants: [
        { personId: 'p1', role: 'spouse', sex: 'male', untrusted: { roleAsWritten: 'contrayente', nameAsWritten: 'Juan Cruz' } },
        participant('p7', 'spouse', 'Aleja Ramasola'),
      ],
    });
    const el = await open(person({ facts: [marriage] }));
    expect(el.querySelector('#fact-f8 .life-line')!.textContent!.replace(/\s+/g, ' ')).toContain('with Aleja Ramasola "contrayente"');
  });

  it('keeps the role the record writes for the viewed person, in quotes', async () => {
    const el = await open(person());
    expect(el.querySelector('#fact-f1')!.textContent).toContain('"bautizado"');
  });

  it("links a fact's place to the place's page", async () => {
    const place = { id: 'pl4', untrusted: { name: 'Maribojoc' } } as NonNullable<PersonView['facts'][number]['place']>;
    const facts = [
      fact('e1', 'baptism', 'event', { place, date: dated('1914-11-17', '1914-11-17') }),
      fact('s1', 'residence', 'state', { place, date: dated('1914', '1914-01-01') }),
      fact('e2', 'burial', 'event'),
    ];
    const el = await open(person({ facts }));
    const text = (e: Element) => (e.textContent ?? '').replace(/\s+/g, ' ');
    for (const id of ['e1', 's1']) {
      const link = el.querySelector(`#fact-${id} a[href="/places/pl4"]`)!;
      expect(link.textContent).toBe('Maribojoc');
    }
    expect(text(el.querySelector('#fact-e1 .life-line')!)).toContain('Baptism: 17 November 1914, Maribojoc');
    expect(el.querySelector('#fact-e2 a[href^="/places/"]')).toBeNull();
    expect(text(el.querySelector('#fact-e2 .life-line')!)).toContain('Burial');
  });

  it('keeps two places of one name on separate lines', async () => {
    const place = (id: string) => ({ id, untrusted: { name: 'San Isidro' } }) as NonNullable<PersonView['facts'][number]['place']>;
    const facts = [
      fact('h1', 'residence', 'state', { place: place('pl1'), date: dated('1914', '1914-01-01') }),
      fact('h2', 'residence', 'state', { place: place('pl2'), date: dated('1920', '1920-01-01') }),
      fact('h3', 'residence', 'state', { place: place('pl1'), date: dated('1922', '1922-01-01') }),
    ];
    const el = await open(person({ facts }));
    const text = (e: Element) => (e.textContent ?? '').replace(/\s+/g, ' ');

    const articles = Array.from(el.querySelectorAll('.life-row'));
    expect(articles.map((a) => a.id)).toEqual(['fact-h1', 'fact-h2', 'fact-h3']);
    expect(text(articles[0])).toContain('Residence: San Isidro, as of 1914');
    expect(text(articles[1])).toContain('Residence: San Isidro, as of 1920');
    expect(text(articles[2])).toContain('Residence: San Isidro, as of 1922');
  });

  it('says no citation only of an unsourced fact', async () => {
    const el = await open(
      person({
        facts: [
          fact('f1', 'birth', 'event', { date: dated('1890', '1890-01-01'), unsourced: false }),
          fact('f2', 'birth', 'event', { date: dated('1892', '1892-01-01'), order: 1, unsourced: true }),
        ],
      }),
    );
    el.querySelector<HTMLButtonElement>('#fact-f1 .versions-toggle')!.click();
    TestBed.tick();
    const versions = Array.from(el.querySelectorAll('#versions-f1 .version')).map((v) => v.textContent!.replace(/\s+/g, ' '));
    expect(versions.map((v) => [v.includes('1892'), v.includes('no citation')])).toEqual([
      [false, false],
      [true, true],
    ]);
  });

  it('leaves the record dates of its citations out of an undated state line', async () => {
    const recorded = (id: string, citationId: string, normalized: string | null): CitationLinkView => ({
      ...link(id, citationId),
      recordDate: normalized ? dated(normalized, normalized) : null,
    });
    const facts = [
      fact('o1', 'occupation', 'state', {
        value: 'Cura Párroco',
        notes: 'in both records',
        unsourced: false,
        citations: [recorded('l1', 'cit1', '1917-10-14'), recorded('l2', 'cit2', '1914-11-17')],
      }),
      fact('r1', 'residence', 'state', {
        placeName: 'Jandig',
        date: dated('1900', '1900-01-01'),
        unsourced: false,
        citations: [recorded('l3', 'cit3', '1917-10-14')],
      }),
      fact('b1', 'burial', 'state', { value: 'x', unsourced: false, citations: [recorded('l4', 'cit4', null)] }),
      fact('u1', 'education', 'state', { value: 'y' }),
    ];
    const el = await open(person({ facts }));
    const text = (e: Element) => (e.textContent ?? '').replace(/\s+/g, ' ');

    const occupation = el.querySelector('#fact-o1')!;
    const line = text(occupation.querySelector('.life-line')!);
    expect(line).toContain('Occupation: Cura Párroco');
    expect(line).not.toContain('as of');
    expect(line).not.toContain('1914');
    expect(occupation.querySelectorAll('.life-line a').length).toBe(0);
    expect(occupation.closest('article')).toBe(occupation);
    expect(occupation.querySelectorAll('p.notes').length).toBe(1);
    expect(occupation.querySelector('p.notes')!.textContent).toContain('in both records');
    expect(text(occupation)).not.toContain('unsourced');

    const residence = el.querySelector('#fact-r1')!;
    expect(text(residence.querySelector('.life-line')!)).toContain('Residence: Jandig, as of 1900');
    expect(text(residence.querySelector('.life-line')!)).not.toContain('1917');

    expect(text(el.querySelector('#fact-b1')!)).not.toContain('as of');
    const unsourced = el.querySelector('#fact-u1')!;
    expect(unsourced.querySelectorAll('[hlmBadge], span').length).toBeGreaterThan(0);
    expect(text(unsourced)).toContain('no citation');
    expect(text(unsourced)).not.toContain('as of');

    const order = Array.from(el.querySelectorAll('.life-row')).map((a) => a.id);
    expect(order).toEqual(['fact-r1', 'fact-o1', 'fact-b1', 'fact-u1']);
  });

  it('words a military service by its rank, unit and force, each service on its own row by date', async () => {
    const facts = [
      fact('m1', 'military_service', 'state', { unit: 'Company K', date: dated('1950', '1950-01-01') }),
      fact('m2', 'military_service', 'state', {
        militaryForce: 'Luzon Guerrilla Army Forces',
        unit: 'Squadron 203',
        rank: 'Private',
        placeName: 'Laur',
        date: dated('bet 1 Nov 1943 and 15 Jan 1945', '1943-11-01'),
        order: 1,
      }),
      fact('m3', 'military_service', 'state', { order: 2, unsourced: false }),
    ];
    const el = await open(person({ facts }));
    const line = (id: string) => textOf(el.querySelector(`#fact-${id} .life-line`)!);

    expect(line('m2')).toContain('Military service: Private, Squadron 203, Luzon Guerrilla Army Forces, Laur, as of between 1 November 1943 and 15 January 1945');
    expect(line('m1')).toContain('Military service: Company K, as of 1950');
    expect(line('m3')).toBe('Military service');
    expect(Array.from(el.querySelectorAll('.life-row')).map((row) => row.id)).toEqual(['fact-m2', 'fact-m1', 'fact-m3']);
    expect(el.querySelector('button.versions-toggle')).toBeNull();
  });

  it('gives every state fact its own line', async () => {
    const citation = (id: string, citationId: string) => link(id, citationId);
    const facts = [
      fact('s1', 'residence', 'state', { placeName: 'Maribojoc', unsourced: false, citations: [citation('l1', 'cit1')] }),
      fact('s2', 'residence', 'state', { placeName: 'Maribojoc', unsourced: false, citations: [citation('l2', 'cit2')] }),
    ];
    const el = await open(person({ facts }));
    const articles = Array.from(el.querySelectorAll('.life-row'));
    expect(articles.map((a) => a.id)).toEqual(['fact-s1', 'fact-s2']);
    expect(hrefs(articles[0].querySelector('app-citation-chip')!)).toEqual(['/citations/cit1#link-l1']);
    expect(hrefs(articles[1].querySelector('app-citation-chip')!)).toEqual(['/citations/cit2#link-l2']);
  });

  it('dates a naming citation by its record date, in its heading and the year column', async () => {
    const named = (id: string, recordDate: ReturnType<typeof dated> | null) => ({
      citationNameId: `en${id}`,
      citationId: `cit${id}`,
      sourceId: `src-cit${id}`,
      recordDate,
      untrusted: { nameAsWritten: 'Juan', notes: null, sourceTitle: 'Maribojoc marriages' },
    });
    const el = await open(person({ namedIn: [named('7', dated('1914-11-17', '1914-11-17')), named('8', null)] }));
    await pressCitations(el);
    await pressNaming(el);
    const rows = Array.from(el.querySelectorAll('.named-in article'));
    expect(rows.map((row) => textOf(row.querySelector('h3')!))).toEqual(['17 November 1914, Maribojoc marriages', 'Maribojoc marriages']);
    expect(rows.map((row) => textOf(row.querySelector('.citation-year')!))).toEqual(['1914', 'undated']);
  });

  it('puts a naming citation’s notes under how it writes the name', async () => {
    const el = await open(
      person({
        namedIn: [
          {
            citationNameId: 'en7',
            citationId: 'cit7',
            sourceId: 'src-cit7',
            recordDate: dated('1914-11-17', '1914-11-17'),
            untrusted: { nameAsWritten: 'Juan', notes: 'Groom’s father. "del Barrio de Jandig"', sourceTitle: 'Maribojoc marriages' },
          },
        ],
      }),
    );
    await pressCitations(el);
    await pressNaming(el);
    expect(textOf(el.querySelector('#citation-cit7 .writes-name')!)).toBe('Writes the name as “Juan”');
    expect(textOf(el.querySelector('#citation-cit7 app-clamped-notes .notes')!)).toBe('Groom’s father. "del Barrio de Jandig"');
  });

  it('lists the records a person was godparent in and the godparents of their baptism under Associations', async () => {
    const juan = { personId: 'p9', sex: 'male', untrusted: { nameAsWritten: 'Juan Cruz' } };
    const maria = { personId: 'p7', sex: 'female', untrusted: { nameAsWritten: 'Maria Cruz' } };
    const el = await open(
      person({
        associations: [
          {
            kind: 'citation_role',
            role: 'godparent',
            side: 'held',
            citationId: 'c1',
            citationNameId: 'n1',
            associationId: null,
            eventType: 'baptism',
            about: [juan],
            names: [],
            otherPerson: null,
            citations: [],
            date: dated('1914', '1914-01-01')!,
            untrusted: { sourceTitle: 'Libro 1', notes: null },
          },
          {
            kind: 'citation_role',
            role: 'godparent',
            side: 'about',
            citationId: 'c2',
            citationNameId: null,
            associationId: null,
            eventType: 'baptism',
            about: [{ personId: 'p1', sex: 'male', untrusted: { nameAsWritten: 'Antonio' } }],
            names: [
              { citationNameId: 'n2', person: maria, untrusted: { nameAsWritten: 'Maria Cruz' } },
              { citationNameId: 'n3', person: null, untrusted: { nameAsWritten: 'Pedro Santos' } },
            ],
            otherPerson: null,
            citations: [],
            date: dated('1890', '1890-01-01')!,
            untrusted: { sourceTitle: 'Libro 2', notes: null },
          },
        ],
      }),
    );
    const section = el.querySelector('app-associations-rail')!;
    expect(section.querySelector('h2')!.textContent!.trim()).toBe('Associations');
    const lines = Array.from(section.querySelectorAll('li'));
    expect(lines.map(textOf)).toEqual(['Godparent at the baptism of Juan Cruz, 1914', 'Godparents: Maria Cruz, Pedro Santos']);
    expect(hrefs(lines[0])).toContain('/citations/c1');
    expect(hrefs(lines[1])).toContain('/citations/c2');
    expect(hrefs(lines[1])).toContain('/persons/p7');
    expect(lines[1].querySelectorAll('a[href="/persons/p7"]')).toHaveLength(1);
  });

  it('shows an editor an empty Associations section and a viewer none when there are no lines', async () => {
    const el = await open(person());
    expect(textOf(el.querySelector('app-associations-rail')!)).toContain('None recorded');
  });

  it('leaves the Associations section out for a viewer when there are no lines', async () => {
    signInAs('viewer');
    const el = await open(person());
    expect(el.querySelector('app-associations-rail section')).toBeNull();
  });

  it('lists whom the person may be the same as', async () => {
    const other = (personId: string, nameAsWritten: string, life: LifeDatesView | null = null): RelatedPersonView =>
      ({ personId, sex: 'male', untrusted: { nameAsWritten }, life });
    const born = { birth: dated('1891', '1891-01-01')!, death: null };
    const el = await open(
      person({
        possibleMatches: [
          possibleMatchView('m1', other('p5', 'Juan Reyes', born), { untrusted: { notes: 'Same trade and village.' } }),
          possibleMatchView('m2', other('p6', 'Juan Lim'), { followed: false }),
          possibleMatchView('m3', other('p7', 'Juan Santos', born), { status: 'disproven', followed: false }),
        ],
      }),
    );
    const section = el.querySelector('app-possible-matches-rail')!;
    expect(textOf(section.querySelector('h2')!)).toBe('Possibly the same person');
    const rows = Array.from(section.querySelectorAll('li'));
    expect(rows.map((row) => textOf(row.querySelector('a')!))).toEqual(['Juan Reyes', 'Juan Lim', 'Juan Santos']);
    expect(rows.flatMap(hrefs)).toEqual(['/persons/p5', '/persons/p6', '/persons/p7']);
    expect(rows.map((row) => textOf(row.querySelector('.meta') ?? document.createElement('p')))).toEqual([
      'b. 1891 · Notes',
      'not followed in the Tree',
      'b. 1891 · disproven',
    ]);
    expect(rows.map((row) => row.querySelector('a s') !== null)).toEqual([false, false, true]);

    expect(rows[0].querySelector('.evidence')).toBeNull();
    openEvidence(rows[0]);
    expect(textOf(rows[0].querySelector('.evidence .notes')!)).toBe('Same trade and village.');
  });

  it('offers an editor to add a possible match where there is none, and leaves the section out for a viewer', async () => {
    const el = await open(person());
    const section = el.querySelector('app-possible-matches-rail section')!;
    expect(textOf(section)).toContain('None recorded');
    expect(findButton(section, 'Add')).toBeTruthy();

    signInAs('viewer');
    harness.detectChanges();
    expect(el.querySelector('app-possible-matches-rail section')).toBeNull();
  });

  it('shows a viewer a possible match with no way to change it', async () => {
    signInAs('viewer');
    const el = await open(person({ possibleMatches: [possibleMatchView('m1', { personId: 'p5', sex: 'male', untrusted: { nameAsWritten: 'Juan Reyes' } })] }));
    const section = el.querySelector('app-possible-matches-rail section')!;
    expect(textOf(section.querySelector('li')!)).toBe('Juan Reyes');
    expect(section.querySelectorAll('button')).toHaveLength(0);
  });

  describe('editing', () => {
    const twoNames = (): PersonView => {
      const base = person();
      return person({
        names: [
          base.names[0],
          { id: 'n2', order: 1, untrusted: { nameAsWritten: 'Juanito' }, type: null, sortKey: 'juanito', parts: [] },
        ],
      });
    };

    const buttonIn = (root: ParentNode, text: string): HTMLButtonElement => findButton(root, text)!;

    const dialogs = `app-person-details-dialog, app-person-name-dialog, app-external-id-dialog, ${confirmDialog}, app-relative-dialog, app-couple-fact-dialog, app-add-fact-dialog, app-fact-dialog, app-relationship-dialog, app-citation-link-dialog, app-association-dialog, app-possible-match-dialog`;
    const dialog = () => document.body.querySelector(dialogs);

    const saveIn = (dialogTag: string) =>
      document.body.querySelector<HTMLButtonElement>(`${dialogTag} button[type="submit"]`)!;

    const type = typeInto;

    const place = (id: string, name: string) => ({ id, untrusted: { name } });

    /** Waits for the dialog the click opened and lets it draw. */
    const settle = (_page: HTMLElement): Promise<void> => dialogDrawn(dialogs);

    function choose(selector: string, value: string): void {
      const select = document.body.querySelector<HTMLSelectElement>(selector)!;
      select.value = value;
      select.dispatchEvent(new Event('change'));
    }

    afterEach(() => {
      document.body.querySelectorAll('.cdk-overlay-container').forEach((c) => (c.innerHTML = ''));
    });

    it("saves the person's sex and shows them without leaving the page", async () => {
      const el = await open(person());
      buttonIn(el, 'Edit').click();
      await settle(el);
      choose('#person-sex', 'female');
      document.body.querySelector<HTMLButtonElement>('app-person-details-dialog button[type="submit"]')!.click();

      const put = http.expectOne(url);
      expect(put.request.method).toBe('PUT');
      expect(put.request.body).toEqual({ sex: 'female', notes: null });
      put.flush(null, { status: 204, statusText: 'No Content' });
      const reload = await pendingRequest(http, url);
      expect(el.textContent).not.toContain('No such person');
      expect(el.textContent).toContain('Male · Deceased · death recorded');
      reload.flush(person({ sex: 'female' }));
      await vi.waitFor(() => {
        TestBed.tick();
        expect(el.querySelector('app-person-header .meta')!.textContent).toContain('Female · Deceased · death recorded');
      });
      expect(el.textContent).not.toContain('No such person');
    });

    it("edits the person's notes, sending them trimmed and none when the box is emptied", async () => {
      const el = await open(person({ untrusted: { notes: 'Two Juan Cruz in the parish' } }));
      expect(textOf(sectionTitled(el, 'Notes')!.querySelector('p')!)).toBe('Two Juan Cruz in the parish');
      buttonIn(el, 'Edit').click();
      await settle(el);
      const box = document.body.querySelector<HTMLTextAreaElement>('app-person-details-dialog #person-notes')!;
      expect(box.value).toBe('Two Juan Cruz in the parish');
      type('app-person-details-dialog #person-notes', '  Only one Juan Cruz  ');
      document.body.querySelector<HTMLButtonElement>('app-person-details-dialog button[type="submit"]')!.click();
      const put = http.expectOne(url);
      expect(put.request.body).toEqual({ sex: 'male', notes: 'Only one Juan Cruz' });
      put.flush(null, { status: 204, statusText: 'No Content' });
      (await pendingRequest(http, url)).flush(person());
      await vi.waitFor(() => {
        TestBed.tick();
        expect(sectionTitled(el, 'Notes')).toBeUndefined();
      });

      buttonIn(el, 'Edit').click();
      await settle(el);
      expect(document.body.querySelector<HTMLTextAreaElement>('app-person-details-dialog #person-notes')!.value).toBe('');
      type('app-person-details-dialog #person-notes', '   ');
      document.body.querySelector<HTMLButtonElement>('app-person-details-dialog button[type="submit"]')!.click();
      expect(http.expectOne(url).request.body).toEqual({ sex: 'male', notes: null });
    });

    it('shows the derived life status and its reason in the header only when the read carries one', async () => {
      const el = await open(person({ lifeStatus: { status: 'living', reason: 'birth', year: 1952 } }));
      expect(el.querySelector('app-person-header .meta')!.textContent).toContain('Male · Living · born 1952');
      buttonIn(el, 'Edit').click();
      await settle(el);
      expect(document.body.querySelector('app-person-details-dialog #person-sex')).not.toBeNull();
      expect(document.body.querySelector('app-person-details-dialog #person-living-status')).toBeNull();
      expect(document.body.querySelector('app-person-details-dialog')!.textContent).not.toContain('Living status');
    });

    it('shows the sex alone in the header when the read carries no life status', async () => {
      const el = await open(person({ lifeStatus: null, externalIds: [] }));
      expect(textOf(el.querySelector('app-person-header .meta')!)).toBe('Male');
    });

    it('edits sex with no photo choice and sends no photo', async () => {
      const el = await open(person());
      buttonIn(el, 'Edit').click();
      await settle(el);
      expect(document.body.querySelector('app-person-details-dialog')).not.toBeNull();
      expect(document.body.querySelectorAll('app-person-details-dialog input[name="portrait"]').length).toBe(0);
      expect(document.body.querySelector('app-person-details-dialog')!.textContent).not.toContain('Photo');
      http.expectNone(`${url}/images`);
      choose('#person-sex', 'female');
      document.body.querySelector<HTMLButtonElement>('app-person-details-dialog button[type="submit"]')!.click();

      const put = http.expectOne(url);
      expect(put.request.method).toBe('PUT');
      expect(put.request.body).toEqual({ sex: 'female', notes: null });
    });

    it('makes a name the preferred one', async () => {
      const el = await open(twoNames());
      const names = sectionTitled(el, 'Names')!.querySelectorAll('li');
      expect(textOf(names[0])).toContain('Preferred');
      expect(textOf(names[1])).not.toContain('Preferred');
      expect(openRowMenu(names[0]).map((item) => item.textContent?.trim())).toEqual(['Edit name', 'Remove name']);
      menuItem(names[1], 'Make preferred')!.click();
      const put = http.expectOne('/api/persons/p1/name-order');
      expect(put.request.method).toBe('PUT');
      expect(put.request.body).toEqual({ nameIds: ['n2', 'n1'] });
    });

    it('edits a name and its parts with the existing values filled in', async () => {
      const el = await open(person());
      menuItem(sectionTitled(el, 'Names')!.querySelector('li')!, 'Edit name')!.click();
      await settle(el);
      const written = document.body.querySelector<HTMLInputElement>('#person-name')!;
      expect(written.value).toBe('Juan Cruz');
      written.value = 'Juan de la Cruz';
      written.dispatchEvent(new Event('input'));
      document.body.querySelector<HTMLButtonElement>('app-person-name-dialog button[type="submit"]')!.click();
      const put = http.expectOne('/api/person-names/n1');
      expect(put.request.method).toBe('PUT');
      expect(put.request.body).toEqual({ nameAsWritten: 'Juan de la Cruz', nameParts: [{ type: 'given', value: 'Juan' }], type: null });
    });

    it('edits a name that says which surname it holds in a row, with no plain surname, and sets its type', async () => {
      const base = person();
      const parts = [
        { type: 'given', untrusted: { value: 'Juan' } },
        { type: 'paternal_surname', untrusted: { value: 'Cruz' } },
      ];
      const el = await open(person({ names: [{ ...base.names[0], type: 'birth', parts }] }));
      expect(textOf(sectionTitled(el, 'Names')!.querySelector('.name-type')!)).toBe('Birth name');
      menuItem(sectionTitled(el, 'Names')!.querySelector('li')!, 'Edit name')!.click();
      await settle(el);
      expect(document.body.querySelector('#person-surname')).toBeNull();
      expect(document.body.querySelector<HTMLSelectElement>('#person-part-type-0')!.value).toBe('paternal_surname');
      const type = document.body.querySelector<HTMLSelectElement>('#person-name-type')!;
      expect(type.value).toBe('birth');
      type.value = 'also_known_as';
      type.dispatchEvent(new Event('change'));
      document.body.querySelector<HTMLButtonElement>('app-person-name-dialog button[type="submit"]')!.click();
      expect(http.expectOne('/api/person-names/n1').request.body).toEqual({
        nameAsWritten: 'Juan Cruz',
        nameParts: parts.map((p) => ({ type: p.type, value: p.untrusted.value })),
        type: 'also_known_as',
      });
    });

    it('adds an external ID, offering the ID inside a pasted link and putting it in the field when taken', async () => {
      const el = await open(person({ externalIds: [] }));
      buttonIn(sectionTitled(el, 'External IDs')!, 'Add ID').click();
      await settle(el);
      const box = document.body.querySelector<HTMLInputElement>('app-external-id-dialog #external-id-value')!;
      expect(box.value).toBe('');
      type('app-external-id-dialog #external-id-value', 'https://www.familysearch.org/tree/person/details/lz6m-qx4');
      TestBed.tick();
      const suggestion = document.body.querySelector('app-external-id-dialog .suggestion')!;
      expect(textOf(suggestion)).toBe('Did you mean LZ6M-QX4?');
      buttonIn(suggestion, 'LZ6M-QX4').click();
      TestBed.tick();
      expect(box.value).toBe('LZ6M-QX4');
      expect(document.body.querySelector('app-external-id-dialog .suggestion')).toBeNull();
      saveIn('app-external-id-dialog').click();
      const post = http.expectOne('/api/persons/p1/external-ids');
      expect(post.request.body).toEqual({ system: 'familysearch', value: 'LZ6M-QX4' });
    });

    it('says under the box what is wrong with a blank ID, a word or a link, sends none of them, and keeps the suggestion', async () => {
      const el = await open(person({ externalIds: [] }));
      buttonIn(sectionTitled(el, 'External IDs')!, 'Add ID').click();
      await settle(el);
      const problem = () => document.body.querySelector('app-external-id-dialog .problem')?.textContent?.trim();
      expect(problem()).toBeUndefined();

      saveIn('app-external-id-dialog').click();
      TestBed.tick();
      expect(problem()).toBe('Enter the ID.');

      type('app-external-id-dialog #external-id-value', 'gffg');
      TestBed.tick();
      expect(problem()).toBe('A FamilySearch ID looks like LZ6M-QX4: four capital letters or digits, a hyphen and three more.');
      expect(document.body.querySelector('app-external-id-dialog .suggestion')).toBeNull();

      type('app-external-id-dialog #external-id-value', 'familysearch.org/ark:/61903/4:1:LZ6M-QX4');
      saveIn('app-external-id-dialog').click();
      TestBed.tick();
      expect(problem()).toBe('A FamilySearch ID looks like LZ6M-QX4: four capital letters or digits, a hyphen and three more.');
      expect(textOf(document.body.querySelector('app-external-id-dialog .suggestion')!)).toBe('Did you mean LZ6M-QX4?');
      http.expectNone('/api/persons/p1/external-ids');

      buttonIn(document.body.querySelector('app-external-id-dialog .suggestion')!, 'LZ6M-QX4').click();
      TestBed.tick();
      expect(problem()).toBeUndefined();
      saveIn('app-external-id-dialog').click();
      expect(http.expectOne('/api/persons/p1/external-ids').request.body).toEqual({ system: 'familysearch', value: 'LZ6M-QX4' });
    });

    it('shows why an external ID was refused and searches for nobody', async () => {
      const el = await open(person({ externalIds: [] }));
      buttonIn(sectionTitled(el, 'External IDs')!, 'Add ID').click();
      await settle(el);
      type('app-external-id-dialog #external-id-value', 'LZ6M-QX4');
      saveIn('app-external-id-dialog').click();
      http
        .expectOne('/api/persons/p1/external-ids')
        .flush({ code: 'external_id_exists', message: 'This person already has this external ID.' }, { status: 400, statusText: 'Bad Request' });
      http.expectNone((request) => request.url === '/api/search');
      await vi.waitFor(() => {
        TestBed.tick();
        expect(textOf(document.body.querySelector('app-external-id-dialog [role="alert"]')!)).toBe('This person already has this external ID.');
      });
      expect(document.body.querySelector<HTMLButtonElement>('app-external-id-dialog button[type="submit"]')!.disabled).toBe(false);
    });

    it('edits an external ID with its value filled in, and removes one after a confirmation', async () => {
      const el = await open(person());
      const row = () => sectionTitled(el, 'External IDs')!.querySelector('li')!;
      menuItem(row(), 'Edit ID')!.click();
      await settle(el);
      const box = document.body.querySelector<HTMLInputElement>('app-external-id-dialog #external-id-value')!;
      expect(box.value).toBe('ABCD-123');
      type('app-external-id-dialog #external-id-value', 'ABCD-124');
      saveIn('app-external-id-dialog').click();
      const put = http.expectOne('/api/external-ids/x1');
      expect(put.request.method).toBe('PUT');
      expect(put.request.body).toEqual({ system: 'familysearch', value: 'ABCD-124' });
      put.flush(null, { status: 204, statusText: 'No Content' });
      (await pendingRequest(http, url)).flush(person());
      await vi.waitFor(() => {
        TestBed.tick();
        expect(document.body.querySelector('app-external-id-dialog')).toBeNull();
      });

      menuItem(row(), 'Remove ID')!.click();
      await settle(el);
      http.expectNone('/api/external-ids/x1');
      buttonIn(document.body.querySelector(confirmDialog)!, 'Remove').click();
      const del = await pendingRequest(http, '/api/external-ids/x1');
      expect(del.request.method).toBe('DELETE');
    });

    it("offers no remove on a person's only name", async () => {
      const el = await open(person());
      const items = openRowMenu(sectionTitled(el, 'Names')!.querySelector('li')!);
      expect(items.map((item) => item.textContent?.trim())).toEqual(['Edit name']);
    });

    it('deletes the person after a confirmation and opens the list', async () => {
      const el = await open(person());
      expect(findButton(el, 'Delete person')).toBeUndefined();
      menuItem(el.querySelector('header')!, 'Delete person')!.click();
      await settle(el);
      http.expectNone(url);
      expect(textOf(document.body.querySelector(confirmDialog)!)).toContain(
        "with their names, external IDs and possible matches, the facts, relationships and associations they are on and those rows' citation links",
      );
      buttonIn(document.body.querySelector(confirmDialog)!, 'Delete person').click();
      const del = await pendingRequest(http, url);
      expect(del.request.method).toBe('DELETE');
      del.flush(null, { status: 204, statusText: 'No Content' });
      await vi.waitFor(() => expect(TestBed.inject(Router).url).toBe('/persons'));
    });

    it('says in a toast why deleting the person was refused, and stays on the page', async () => {
      const shown = vi.spyOn(TestBed.inject(Toasts), 'error').mockImplementation(() => undefined);
      const el = await open(person());
      menuItem(el.querySelector('header')!, 'Delete person')!.click();
      await settle(el);
      buttonIn(document.body.querySelector(confirmDialog)!, 'Delete person').click();
      (await pendingRequest(http, url)).flush({ code: 'conflict', message: 'The person changed.' }, { status: 409, statusText: 'Conflict' });
      expect(shown).toHaveBeenCalledExactlyOnceWith('Could not delete the person', 'The person changed.');
      expect(el.querySelector('[role="alert"]')).toBeNull();
      expect(TestBed.inject(Router).url).toBe('/persons/p1');
    });

    it("keeps the dialog open with the server's message when a save is refused", async () => {
      const el = await open(person());
      buttonIn(el, 'Edit').click();
      await settle(el);
      document.body.querySelector<HTMLButtonElement>('app-person-details-dialog button[type="submit"]')!.click();
      http.expectOne(url).flush({ code: 'invalid_value', message: 'No such sex.' }, { status: 400, statusText: 'Bad Request' });
      await vi.waitFor(() => {
        TestBed.tick();
        expect(document.body.querySelector('app-person-details-dialog [role="alert"]')?.textContent).toContain('No such sex.');
      });
      expect(document.body.querySelector<HTMLButtonElement>('app-person-details-dialog button[type="submit"]')!.disabled).toBe(false);
    });

    it('adds an existing person as a parent', async () => {
      const el = await open(person());
      addRelative(el, 'Add parent');
      await settle(el);
      const relative = document.body.querySelector('app-relative-dialog')!;
      await searchPeople(http, relative, 'luis', [
        personHit('p9', 'Other'),
        personHit('p2', 'Luis Cruz'),
      ]);
      await choosePersonOption(relative, 'Luis Cruz');
      saveIn('app-relative-dialog').click();
      const post = http.expectOne('/api/persons/p1/relatives');
      expect(post.request.method).toBe('POST');
      expect(post.request.body).toEqual({ relation: 'parent', personId: 'p2', relationshipType: 'birth' });
      post.flush({ relationshipId: 'r9', personId: 'p2' });
      const reload = await pendingRequest(http, url);
      reload.flush(person());
    });

    it('adds a parent with the status, notes and citation chosen', async () => {
      const el = await open(
        person({ names: [{ id: 'n1', order: 0, untrusted: { nameAsWritten: 'Eleuterio Alagon' }, type: null, sortKey: 'alagon eleuterio', parts: [] }] }),
      );
      addRelative(el, 'Add parent');
      await settle(el);
      const dialog = () => document.body.querySelector('app-relative-dialog')!;
      expect(dialog().querySelector('h2')!.textContent!.trim()).toBe('Add parent of Eleuterio Alagon');
      const status = () => dialog().querySelector<HTMLSelectElement>('#relative-status')!;
      expect(status().value).toBe('');
      expect(Array.from(status().options).map((o) => o.textContent!.trim())).toEqual(['Not in doubt', 'Challenged', 'Disproven']);
      expect(dialog().querySelector('app-citation-chooser label')!.textContent!.trim()).toBe('Citations');

      await pickPerson(http, dialog(), 'luis', personHit('p2', 'Luis Cruz'));
      type('#relative-notes', ' Named as father in the margin only. ');
      type('app-citation-chooser input[role="combobox"]', 'Maribojoc');
      const found = await vi.waitFor(() => http.expectOne('/api/citations?q=Maribojoc&limit=8'));
      found.flush({
        truncated: false,
        results: [
          {
            citationId: 'c1',
            sourceId: 's1',
            createdAt: '2026-01-01T00:00:00Z',
            date: null,
            personIds: ['p1'],
            untrusted: { sourceTitle: 'Maribojoc baptisms', locator: 'no. 12', names: ['Juan Alag'] },
          },
        ],
      });
      (await vi.waitFor(() => http.expectOne('/api/search?q=Maribojoc&kind=source&limit=3'))).flush({ kind: 'source', truncated: false, results: [] });
      await vi.waitFor(() => {
        TestBed.tick();
        expect(document.body.querySelectorAll('[role="option"]').length).toBe(2);
      });
      expect(document.body.querySelector('[role="option"]')!.textContent).toContain('names Eleuterio Alagon');
      document.body.querySelector<HTMLElement>('[role="option"]')!.click();
      TestBed.tick();
      // The citation names the person whose page this is, but not the parent chosen.
      expect(dialog().querySelectorAll('[data-chosen-citation]').length).toBe(1);
      expect(dialog().querySelector('[data-chosen-citation]')!.textContent).toContain("This citation doesn't name Luis Cruz.");
      expect(dialog().querySelector('[data-chosen-citation]')!.textContent).not.toContain('Eleuterio Alagon.');
      expect(dialog().querySelector('app-citation-chooser textarea')).toBeNull();
      // What disproven does is said only while it is chosen, and Not in doubt leaves the tie with no status.
      choose('#relative-status', 'disproven');
      TestBed.tick();
      expect(dialog().querySelector('app-relationship-status-field')!.textContent).toContain('Stays on record but out of the tree.');
      choose('#relative-status', '');
      TestBed.tick();
      expect(dialog().querySelector('app-relationship-status-field')!.textContent).not.toContain('Stays on record');
      choose('#relative-status', 'challenged');
      TestBed.tick();
      saveIn('app-relative-dialog').click();
      const post = http.expectOne('/api/persons/p1/relatives');
      expect(post.request.body).toEqual({
        relation: 'parent',
        personId: 'p2',
        notes: 'Named as father in the margin only.',
        relationshipType: 'birth',
        status: 'challenged',
        citations: [{ citationId: 'c1' }],
      });
      post.flush({ relationshipId: 'r9', personId: 'p2' });
      const reload = await pendingRequest(http, url);
      reload.flush(person());
    });

    it('offers a spouse notes but neither a status nor citations', async () => {
      const el = await open(person());
      addRelative(el, 'Add spouse or partner');
      await settle(el);
      const dialog = document.body.querySelector('app-relative-dialog')!;
      expect(dialog.querySelector('h2')!.textContent!.trim()).toBe('Add spouse or partner');
      expect(dialog.textContent).not.toContain('Status');
      expect(dialog.querySelector('app-citation-chooser')).toBeNull();
      expect(dialog.querySelector('#relative-notes')).not.toBeNull();
    });

    it('leaves the type and status out when a spouse is added', async () => {
      const el = await open(person());
      addRelative(el, 'Add spouse or partner');
      await settle(el);
      const relative = document.body.querySelector('app-relative-dialog')!;
      await searchPeople(http, relative, 'Maria Santos', []);
      await choosePersonOption(relative, 'Add “Maria Santos” as a new person');
      await vi.waitFor(() => expect(document.body.querySelector<HTMLInputElement>('#person-name')?.value).toBe('Maria Santos'));
      type('#relative-notes', 'Called husband and wife in the census.');
      saveIn('app-relative-dialog').click();
      const post = http.expectOne('/api/persons/p1/relatives');
      expect(post.request.body).toEqual({
        relation: 'spouse',
        person: { nameAsWritten: 'Maria Santos', sex: 'unknown' },
        notes: 'Called husband and wife in the census.',
      });
    });

    it('adds a partner from Add spouse or partner', async () => {
      const el = await open(person());
      addRelative(el, 'Add spouse or partner');
      await settle(el);
      const dialog = document.body.querySelector('app-relative-dialog')!;
      const [marriage, partnership] = Array.from(dialog.querySelectorAll<HTMLInputElement>('input[type="radio"]'));
      expect(marriage.checked).toBe(true);
      partnership.click();
      TestBed.tick();
      await searchPeople(http, dialog, 'Pedro Santos', []);
      await choosePersonOption(dialog, 'Add “Pedro Santos” as a new person');
      await vi.waitFor(() => expect(document.body.querySelector<HTMLInputElement>('#person-name')?.value).toBe('Pedro Santos'));
      saveIn('app-relative-dialog').click();
      const post = http.expectOne('/api/persons/p1/relatives');
      expect(post.request.body).toEqual({
        relation: 'spouse',
        person: { nameAsWritten: 'Pedro Santos', sex: 'unknown' },
        factType: 'partnership',
      });
    });

    describe('possible matches', () => {
      const reyes: RelatedPersonView = { personId: 'p5', sex: 'male', untrusted: { nameAsWritten: 'Juan Reyes' }, life: null };
      const matched = (): PersonView => person({ possibleMatches: [possibleMatchView('m1', reyes, { untrusted: { notes: 'Same trade.' } })] });
      const matchDialog = () => document.body.querySelector('app-possible-match-dialog')!;

      it('adds a possible match', async () => {
        const el = await open(person());
        findButton(el.querySelector('app-possible-matches-rail')!, 'Add')!.click();
        await settle(el);
        expect(textOf(matchDialog().querySelector('h2')!)).toBe('Add possible match');
        await pickPerson(http, matchDialog(), 'juan', personHit('p5', 'Juan Reyes'));
        saveIn('app-possible-match-dialog').click();
        const post = http.expectOne('/api/persons/p1/possible-matches');
        expect(post.request.body).toEqual({ otherPersonId: 'p5', status: null, notes: null });
        post.flush({ id: 'm1' });
        (await pendingRequest(http, url)).flush(matched());
        await vi.waitFor(() => {
          TestBed.tick();
          expect(el.querySelector('app-possible-matches-rail li')).not.toBeNull();
        });
      });

      it('edits, merges and deletes a possible match from its menu', async () => {
        const el = await open(matched());
        const row = () => el.querySelector('app-possible-matches-rail li')!;
        const items = openRowMenu(row());
        expect(items.map(textOf)).toEqual(['Edit', 'Merge into this person…', 'Delete']);
        items[0].click();
        await settle(el);
        expect(textOf(matchDialog().querySelector('h2')!)).toBe('Edit possible match');
        choose('#possible-match-status', 'disproven');
        saveIn('app-possible-match-dialog').click();
        const put = http.expectOne('/api/possible-matches/m1');
        expect(put.request.method).toBe('PUT');
        expect(put.request.body).toEqual({ status: 'disproven', notes: 'Same trade.' });
        put.flush(null, noContent);
        (await pendingRequest(http, url)).flush(matched());
        await vi.waitFor(() => {
          TestBed.tick();
          expect(matchDialog()).toBeNull();
        });

        menuItem(row(), 'Delete')!.click();
        await settle(el);
        http.expectNone('/api/possible-matches/m1');
        buttonIn(document.body.querySelector(confirmDialog)!, 'Delete').click();
        const del = await pendingRequest(http, '/api/possible-matches/m1');
        expect(del.request.method).toBe('DELETE');
        del.flush(null, noContent);
        (await pendingRequest(http, url)).flush(matched());
        await harness.fixture.whenStable();
        harness.detectChanges();

        // The other person is the one removed, and the one whose page this is stays.
        menuItem(row(), 'Merge into this person…')!.click();
        await vi.waitFor(() => expect(TestBed.inject(Router).url).toBe('/persons/p5/merge?into=p1'));
      });
    });

    describe('associations', () => {
      const juan: RelatedPersonView = { personId: 'p9', sex: 'male', untrusted: { nameAsWritten: 'Juan Cruz' }, life: null };
      const pedro: RelatedPersonView = { personId: 'p5', sex: 'male', untrusted: { nameAsWritten: 'Pedro Santos' }, life: null };

      const record = (id: string, role: string, side: 'held' | 'about', other: RelatedPersonView, notes: string | null = null): AssociationView => ({
        kind: 'association',
        role,
        side,
        citationId: null,
        citationNameId: null,
        associationId: id,
        eventType: null,
        about: [],
        names: [],
        otherPerson: other,
        citations: [],
        date: null,
        untrusted: { sourceTitle: null, notes },
      });

      const associationDialog = () => document.body.querySelector('app-association-dialog')!;

      const findPerson = (text: string, hit: { id: string; name: string }) => pickPerson(http, associationDialog(), text, personHit(hit.id, hit.name));

      function chooseSide(text: string): void {
        const option = Array.from(associationDialog().querySelectorAll('hlm-field')).find((f) => textOf(f) === text)!;
        option.querySelector<HTMLInputElement>('input[type="radio"]')!.click();
        TestBed.tick();
      }

      it('adds an association and words it from each side', async () => {
        const el = await open(person({ associations: [record('a1', 'enslaver', 'about', pedro), record('a2', 'employer', 'held', juan)] }));
        const lines = Array.from(el.querySelectorAll('app-associations-rail .association-record .association-text')).map(textOf);
        expect(lines).toEqual(['Enslaved by Pedro Santos', 'Employer of Juan Cruz']);
        expect(hrefs(el.querySelector('app-associations-rail .association-record')!)).toContain('/persons/p5');

        findButton(el.querySelector('app-associations-rail')!, 'Add association')!.click();
        await settle(el);
        expect(associationDialog().querySelector('h2')!.textContent!.trim()).toBe('Add association');
        expect(Array.from(associationDialog().querySelectorAll<HTMLOptionElement>('#association-role option')).map(textOf)).toEqual([
          'Choose a role',
          'Friend',
          'Neighbour',
          'Employer',
          'Enslaver',
          'Relative',
          'Other',
        ]);
        choose('#association-role', 'employer');
        TestBed.tick();
        await findPerson('juan', { id: 'p9', name: 'Juan Cruz' });
        chooseSide('Employer of Juan Cruz');
        type('#association-notes', 'Hired him as a farmhand.');
        saveIn('app-association-dialog').click();
        const post = http.expectOne('/api/persons/p1/associations');
        expect(post.request.method).toBe('POST');
        expect(post.request.body).toEqual({ toPersonId: 'p9', role: 'employer', notes: 'Hired him as a farmhand.' });
        post.flush({ id: 'a3' });
        (await pendingRequest(http, url)).flush(person());
      });

      it('adds an association the other person held, from their side', async () => {
        const el = await open(person());
        findButton(el.querySelector('app-associations-rail')!, 'Add association')!.click();
        await settle(el);
        choose('#association-role', 'enslaver');
        TestBed.tick();
        await findPerson('pedro', { id: 'p5', name: 'Pedro Santos' });
        chooseSide('Enslaved by Pedro Santos');
        saveIn('app-association-dialog').click();
        const post = http.expectOne('/api/persons/p5/associations');
        expect(post.request.body).toEqual({ toPersonId: 'p1', role: 'enslaver' });
      });

      it('asks no side for a role that reads the same both ways', async () => {
        const el = await open(person());
        findButton(el.querySelector('app-associations-rail')!, 'Add association')!.click();
        await settle(el);
        expect((associationDialog().querySelector<HTMLSelectElement>('#association-role'))!.value).toBe('');
        choose('#association-role', 'friend');
        TestBed.tick();
        expect(associationDialog().querySelectorAll('input[type="radio"]').length).toBe(0);
        // Only a person in the tree is offered, never a new one.
        await searchPeople(http, associationDialog(), 'juan', [personHit('p9', 'Juan Cruz')]);
        expect(personOptions(associationDialog())).toEqual(['Juan Cruz']);
        choose('#association-role', 'employer');
        TestBed.tick();
        expect(associationDialog().querySelectorAll('input[type="radio"]').length).toBe(2);
      });

      it('edits and deletes an association from its row menu', async () => {
        const el = await open(person({ associations: [record('a1', 'employer', 'about', pedro, 'On the hacienda.')] }));
        const row = () => el.querySelector('app-associations-rail .association-record')!;
        const items = openRowMenu(row());
        expect(items.map(textOf)).toEqual(['Edit association', 'Delete association']);
        items[0].click();
        await settle(el);
        expect(associationDialog().querySelector('h2')!.textContent!.trim()).toBe('Edit association');
        expect(textOf(associationDialog().querySelector('.association-people')!)).toBe('Employed by Pedro Santos');
        expect(associationDialog().querySelector('app-person-picker')).toBeNull();
        choose('#association-role', 'other');
        saveIn('app-association-dialog').click();
        const put = http.expectOne('/api/associations/a1');
        expect(put.request.method).toBe('PUT');
        expect(put.request.body).toEqual({ role: 'other', notes: 'On the hacienda.', addCitations: [], removeCitationLinkIds: [] });
        put.flush(null, noContent);
        (await pendingRequest(http, url)).flush(person({ associations: [record('a1', 'employer', 'about', pedro, 'On the hacienda.')] }));
        await vi.waitFor(() => {
          TestBed.tick();
          expect(associationDialog()).toBeNull();
        });

        menuItem(row(), 'Delete association')!.click();
        await settle(el);
        http.expectNone('/api/associations/a1');
        buttonIn(document.body.querySelector(confirmDialog)!, 'Delete').click();
        const del = await pendingRequest(http, '/api/associations/a1');
        expect(del.request.method).toBe('DELETE');
      });

      it('does not leave the next association expanded after deleting an expanded one', async () => {
        const maria: RelatedPersonView = { personId: 'p6', sex: 'female', untrusted: { nameAsWritten: 'Maria Lopez' }, life: null };
        const a1 = record('a1', 'employer', 'about', pedro, 'First note.');
        const a2 = record('a2', 'employer', 'held', maria, 'Second note.');
        const el = await open(person({ associations: [a1, a2] }));
        const rows = () => Array.from(el.querySelectorAll('app-associations-rail .association-record'));
        expect(rows()).toHaveLength(2);

        rows()[0].querySelector<HTMLButtonElement>('button.evidence-toggle')!.click();
        TestBed.tick();
        expect(rows()[0].querySelector('.evidence .notes')?.textContent?.trim()).toBe('First note.');
        expect(rows()[1].querySelector('.evidence .notes')).toBeNull();

        menuItem(rows()[0], 'Delete association')!.click();
        await settle(el);
        buttonIn(document.body.querySelector(confirmDialog)!, 'Delete').click();
        const del = await pendingRequest(http, '/api/associations/a1');
        del.flush(null, noContent);
        (await pendingRequest(http, url)).flush(person({ associations: [a2] }));
        await harness.fixture.whenStable();
        harness.detectChanges();

        expect(rows()).toHaveLength(1);
        expect(rows()[0].querySelector('button.evidence-toggle')?.getAttribute('aria-expanded')).toBe('false');
        expect(rows()[0].querySelector('.evidence .notes')).toBeNull();
      });
    });

    it('adds a divorce to a couple from its line', async () => {
      const aleja: RelatedPersonView = { personId: 'p4', sex: 'female', untrusted: { nameAsWritten: 'Aleja Ramasola' }, life: null };
      const el = await open(
        person({
          facts: [fact('m1', 'marriage', 'event', { participants: [participant('p1', 'spouse', 'Juan Cruz', 'male'), participant('p4', 'spouse', 'Aleja Ramasola', 'female')] })],
          couples: [{ person: aleja, relation: 'spouse', marks: [mark('m1', 'marriage', '1914')], factIds: ['m1'] }],
        }),
      );
      document.body.querySelectorAll('.cdk-overlay-container [data-slot="dropdown-menu"]').forEach((menu) => menu.remove());
      el.querySelector<HTMLButtonElement>('.spouse-row button.row-menu')!.click();
      expect(Array.from(document.body.querySelectorAll('button[hlmDropdownMenuItem]')).map(textOf)).toEqual([
        'Marriage',
        'Engagement',
        'Intention to marry',
        'Separation',
        'Divorce',
        'Annulment',
      ]);
      Array.from(document.body.querySelectorAll<HTMLButtonElement>('button[hlmDropdownMenuItem]'))
        .find((item) => textOf(item) === 'Divorce')!
        .click();
      await settle(el);
      const dialog = document.body.querySelector('app-couple-fact-dialog')!;
      expect(textOf(dialog.querySelector('h2')!)).toBe('Add divorce for Juan Cruz and Aleja Ramasola');
      expect(dialog.querySelector('#fact-value')).toBeNull();
      type('#fact-date', '1930');
      type('#fact-notes', 'decree');
      saveIn('app-couple-fact-dialog').click();
      const post = http.expectOne('/api/persons/p1/facts');
      expect(post.request.body).toEqual({ type: 'divorce', value: null, date: '1930', placeId: null, notes: 'decree', otherPersonId: 'p4' });
      post.flush({ factId: 'f9', citationLinkIds: [] });
      (await pendingRequest(http, url)).flush(person());
    });

    it('does not leave the next couple expanded after removing an expanded couple on reload', async () => {
      const aleja: RelatedPersonView = { personId: 'p4', sex: 'female', untrusted: { nameAsWritten: 'Aleja Ramasola' }, life: null };
      const lia: RelatedPersonView = { personId: 'p9', sex: 'female', untrusted: { nameAsWritten: 'Lia Soriano' }, life: null };
      const marriage = fact('m1', 'marriage', 'event', {
        notes: 'First ceremony.',
        participants: [participant('p1', 'spouse', 'Juan Cruz', 'male'), participant('p4', 'spouse', 'Aleja Ramasola', 'female')],
      });
      const partnership = fact('pt1', 'partnership', 'state', {
        notes: 'Second union.',
        participants: [participant('p1', 'partner', 'Juan Cruz', 'male'), participant('p9', 'partner', 'Lia Soriano', 'female')],
      });
      const liaCouple = { person: lia, relation: 'partner' as const, marks: [mark('pt1', 'partnership', '1920')], factIds: ['pt1'] };
      const el = await open(
        person({
          facts: [marriage, partnership],
          couples: [{ person: aleja, relation: 'spouse', marks: [mark('m1', 'marriage', '1914')], factIds: ['m1'] }, liaCouple],
        }),
      );
      const spouses = () => Array.from(el.querySelectorAll('app-family-rail article.spouse-row'));
      expect(spouses()).toHaveLength(2);

      spouses()[0].querySelector<HTMLButtonElement>('button.evidence-toggle')!.click();
      TestBed.tick();
      expect(spouses()[0].querySelector('.evidence .notes')?.textContent?.trim()).toBe('First ceremony.');
      expect(spouses()[1].querySelector('.evidence .notes')).toBeNull();

      rowAction(el.querySelector('#fact-m1')!).click();
      await settle(el);
      buttonIn(document.body.querySelector('app-fact-dialog')!, 'Delete fact').click();
      await dialogDrawn(confirmDialog);
      buttonIn(document.body.querySelector(confirmDialog)!, 'Delete').click();
      const del = await pendingRequest(http, '/api/facts/m1');
      del.flush(null, noContent);
      (await pendingRequest(http, url)).flush(person({ facts: [partnership], couples: [liaCouple] }));
      await harness.fixture.whenStable();
      harness.detectChanges();

      expect(spouses()).toHaveLength(1);
      expect(spouses()[0].querySelector('button.evidence-toggle')?.getAttribute('aria-expanded')).toBe('false');
      expect(spouses()[0].querySelector('.evidence .notes')).toBeNull();
    });

    it('offers Add parent, Add spouse or partner and Add child in the Add relative menu and nowhere in the groups', async () => {
      const el = await open(person());
      const family = el.querySelector('.family')!;
      expect(family.querySelector('header')!.textContent).toContain('Add relative');
      document.body.querySelectorAll('.cdk-overlay-container [data-slot="dropdown-menu"]').forEach((menu) => menu.remove());
      family.querySelector<HTMLButtonElement>('button.add-relative')!.click();
      expect(Array.from(document.body.querySelectorAll('button[hlmDropdownMenuItem]')).map(textOf)).toEqual([
        'Add parent',
        'Add spouse or partner',
        'Add child',
      ]);
      expect(family.querySelector('section')!.textContent).not.toContain('Add');
    });

    it("edits a fact's date and place", async () => {
      const el = await open(
        person({
          facts: [
            fact('f1', 'residence', 'event', {
              value: 'Calle Real',
              date: dated('1914', '1914-01-01')!,
              place: place('pl1', 'Manila'),
            }),
          ],
        }),
      );
      rowAction(el.querySelector('#fact-f1')!).click();
      await settle(el);
      expect(document.body.querySelector<HTMLInputElement>('#fact-date')!.value).toBe('1914');
      type('#fact-date', '17 Nov 1914');
      document.body.querySelector<HTMLButtonElement>('app-fact-dialog app-place-picker button.clear')!.click();
      TestBed.tick();
      type('app-fact-dialog app-place-picker input', 'cebu');
      (await pendingRequest(http, '/api/search?q=cebu&kind=place')).flush({
        kind: 'place',
        truncated: false,
        results: [{ id: 'pl2', sex: null, lifeStatus: null, parentPlaceId: null, untrusted: { nameAsWritten: 'Cebu', writtenAs: null, writtenInSourceTitle: null, parentNames: [] } }],
      });
      await vi.waitFor(() => {
        TestBed.tick();
        expect(document.body.querySelector('[role="option"]')).not.toBeNull();
      });
      document.body.querySelector<HTMLElement>('[role="option"]')!.click();
      saveIn('app-fact-dialog').click();
      const put = http.expectOne('/api/facts/f1');
      expect(put.request.method).toBe('PUT');
      expect(put.request.body).toEqual({
        value: 'Calle Real',
        date: '17 Nov 1914',
        placeId: 'pl2',
        notes: null,
        addCitations: [],
        removeCitationLinkIds: [],
      });
      put.flush(null, noContent);
      (await pendingRequest(http, url)).flush(person());
    });

    it('creates the places of a typed path before it saves the fact', async () => {
      const el = await open(person({ facts: [fact('f1', 'residence', 'event', { date: dated('1914', '1914-01-01') })] }));
      rowAction(el.querySelector('#fact-f1')!).click();
      await settle(el);
      type('app-fact-dialog app-place-picker input', 'Tinago, Maribojoc');
      (await pendingRequest(http, '/api/places/match?q=Tinago,%20Maribojoc')).flush({
        matches: [{ placeId: 'pl3', untrusted: { placeNames: ['Maribojoc', 'Bohol'], newNames: ['Tinago'] } }],
      });
      await vi.waitFor(() => {
        TestBed.tick();
        expect(document.body.querySelector('[role="option"]')).not.toBeNull();
      });
      document.body.querySelector<HTMLElement>('[role="option"]')!.click();
      saveIn('app-fact-dialog').click();
      const post = http.expectOne('/api/places/path');
      expect(post.request.body).toEqual({ names: ['Tinago'], parentPlaceId: 'pl3' });
      http.expectNone('/api/facts/f1');
      post.flush({ id: 'pl9' });
      const put = http.expectOne('/api/facts/f1');
      expect(put.request.body.placeId).toBe('pl9');
      put.flush(null, noContent);
      (await pendingRequest(http, url)).flush(person());
    });

    it('sends a blank date as null', async () => {
      const el = await open(
        person({ facts: [fact('f1', 'residence', 'event', { date: dated('1914', '1914-01-01') })] }),
      );
      rowAction(el.querySelector('#fact-f1')!).click();
      await settle(el);
      type('#fact-date', '');
      saveIn('app-fact-dialog').click();
      const put = http.expectOne('/api/facts/f1');
      expect(put.request.body.date).toBeNull();
      expect(put.request.body.value).toBeNull();
    });

    it('blocks saving an incomplete date and reveals the inline error', async () => {
      const el = await open(
        person({ facts: [fact('f1', 'residence', 'event', { date: dated('1914', '1914-01-01') })] }),
      );
      rowAction(el.querySelector('#fact-f1')!).click();
      await settle(el);
      const input = document.body.querySelector<HTMLInputElement>('#fact-date')!;
      input.dispatchEvent(new FocusEvent('focusin', { bubbles: true }));
      type('#fact-date', '191');
      expect(document.body.querySelector('app-fact-dialog [data-date-error]')).toBeNull();
      saveIn('app-fact-dialog').click();
      TestBed.tick();
      http.expectNone('/api/facts/f1');
      expect(document.body.querySelector('app-fact-dialog [data-date-error]')!.textContent).toContain('Use a date like');
    });

    describe("a fact's boxes", () => {
      const inDialog = (id: string) => document.body.querySelector<HTMLInputElement>(`app-fact-dialog #${id}`);

      it("shows only the boxes a fact's type uses", async () => {
        const el = await open(
          person({ facts: [fact('f1', 'birth', 'event', { date: dated('1914', '1914-01-01') })] }),
        );
        rowAction(el.querySelector('#fact-f1')!).click();
        await settle(el);
        expect(inDialog('fact-date')).not.toBeNull();
        expect(inDialog('fact-value')).toBeNull();
      });

      it("labels an occupation's value and hides a box it does not use", async () => {
        const el = await open(person({ facts: [fact('f1', 'occupation', 'state', { value: 'labrador' })] }));
        rowAction(el.querySelector('#fact-f1')!).click();
        await settle(el);
        expect(inDialog('fact-value')!.value).toBe('labrador');
        expect(document.body.querySelector('app-fact-dialog label[for="fact-value"]')!.textContent).toBe('Occupation');
        expect(document.body.querySelector('app-fact-dialog app-place-picker')).toBeNull();
      });

    it('lists two marriages of one couple as two facts and edits a marriage kind from a list', async () => {
      const marriage = (id: string, normalized: string, value: string | null) =>
        fact(id, 'marriage', 'event', {
          value,
          date: dated(normalized, normalized),
          participants: [participant('p1', 'spouse', 'Juan Cruz'), participant('a1', 'spouse', 'Aleja')],
        });
      const el = await open(person({ facts: [marriage('m1', '1914-11-17', null), marriage('m2', '1930-05-01', 'civil_union')] }));
      expect(Array.from(el.querySelectorAll('section.life > div > article.life-row')).map((r) => r.id)).toEqual(['fact-m1', 'fact-m2']);
      expect(el.querySelector('button.versions-toggle')).toBeNull();
      expect(textOf(el.querySelector('#fact-m2')!)).toContain('Civil union');
      expect(textOf(el.querySelector('#fact-m2')!)).not.toContain('civil_union');

      rowAction(el.querySelector('#fact-m1')!).click();
      await settle(el);
      const kind = document.body.querySelector<HTMLSelectElement>('app-fact-dialog select#fact-value')!;
      expect(Array.from(kind.options).map((o) => o.textContent!.trim())).toEqual(['', 'Civil', 'Religious', 'Customary', 'Civil union']);
      expect(kind.value).toBe('');
      kind.value = 'religious';
      kind.dispatchEvent(new Event('change'));
      saveIn('app-fact-dialog').click();
      expect(http.expectOne('/api/facts/m1').request.body.value).toBe('religious');
    });

      it("edits a military service's force, unit and rank", async () => {
        const service = fact('f1', 'military_service', 'state', { militaryForce: 'Union Army', unit: 'Company K', rank: 'Private' });
        const el = await open(person({ facts: [service] }));
        rowAction(el.querySelector('#fact-f1')!).click();
        await settle(el);
        expect(['fact-militaryForce', 'fact-unit', 'fact-rank'].map((id) => inDialog(id)!.value)).toEqual(['Union Army', 'Company K', 'Private']);
        expect(inDialog('fact-value')).toBeNull();

        type('#fact-rank', 'Corporal');
        type('#fact-unit', '');
        saveIn('app-fact-dialog').click();

        expect(http.expectOne('/api/facts/f1').request.body).toEqual({
          value: null,
          militaryForce: 'Union Army',
          unit: null,
          rank: 'Corporal',
          date: null,
          placeId: null,
          notes: null,
          addCitations: [],
          removeCitationLinkIds: [],
        });
      });

      it('shows a box the fact holds something in, so it can be cleared', async () => {
        const el = await open(person({ facts: [fact('f1', 'birth', 'event', { value: 'x' })] }));
        rowAction(el.querySelector('#fact-f1')!).click();
        await settle(el);
        expect(inDialog('fact-value')!.value).toBe('x');
        type('#fact-value', '');
        saveIn('app-fact-dialog').click();
        expect(http.expectOne('/api/facts/f1').request.body.value).toBeNull();
      });
    });

    describe('Add fact', () => {
      const addFactIn = (selector: string) => document.body.querySelector<HTMLElement>(`app-add-fact-dialog ${selector}`);

      /** Opens the menu of the Add fact button and presses the type, which opens the dialog on it. */
      async function addFact(el: HTMLElement, type: string): Promise<void> {
        openMenuFrom(buttonIn(el, 'Add fact'))
          .find((item) => item.textContent!.trim() === type)!
          .click();
        await settle(el);
      }

      it('opens Add fact on the type chosen in its menu', async () => {
        const el = await open(person());
        const items = openMenuFrom(buttonIn(el, 'Add fact'));
        expect(items.map(textOf)).toEqual(['Baptism', 'Birth', 'Confirmation', 'Residence', 'Occupation', 'Classification', 'Military service', 'Death', 'Burial']);
        items[4].click();
        await settle(el);
        expect(document.body.querySelector<HTMLSelectElement>('app-add-fact-dialog #add-fact-type')!.value).toBe('occupation');
        expect(addFactIn('label[for="fact-value"]')!.textContent).toBe('Occupation');
        expect(addFactIn('app-place-picker')).toBeNull();

        type('#fact-date', '1950');
        type('#fact-notes', 'from the parish book');
        choose('#add-fact-type', 'residence');
        await vi.waitFor(() => {
          TestBed.tick();
          expect(addFactIn('app-place-picker')).not.toBeNull();
        });
        expect((addFactIn('#fact-date') as HTMLInputElement).value).toBe('1950');
        expect((addFactIn('#fact-notes') as HTMLTextAreaElement).value).toBe('from the parish book');
      });

      it('offers every fact type but marriage in Add fact, titled by the person', async () => {
        const el = await open(person());
        await addFact(el, 'Baptism');
        expect(addFactIn('h2')!.textContent!.trim()).toBe('Add fact to Juan Cruz');
        const options = Array.from(document.body.querySelectorAll('app-add-fact-dialog #add-fact-type option')).map((o) => o.textContent!.trim());
        expect(options).toEqual(['Baptism', 'Birth', 'Confirmation', 'Residence', 'Occupation', 'Classification', 'Military service', 'Death', 'Burial']);
      });

      it('shows the boxes of the chosen type', async () => {
        const el = await open(person());
        await addFact(el, 'Baptism');
        choose('#add-fact-type', 'birth');
        await vi.waitFor(() => {
          TestBed.tick();
          expect(addFactIn('#fact-date')).not.toBeNull();
          expect(addFactIn('app-place-picker')).not.toBeNull();
          expect(addFactIn('#fact-value')).toBeNull();
        });
        choose('#add-fact-type', 'occupation');
        await vi.waitFor(() => {
          TestBed.tick();
          const value = addFactIn('#fact-value');
          expect(value).toBeInstanceOf(HTMLInputElement);
          expect(addFactIn('label[for="fact-value"]')!.textContent).toBe('Occupation');
          expect(addFactIn('app-place-picker')).toBeNull();
        });
      });

      it('adds an unsourced fact and reloads the page', async () => {
        const el = await open(person());
        await addFact(el, 'Baptism');
        choose('#add-fact-type', 'death');
        await vi.waitFor(() => {
          TestBed.tick();
          expect(addFactIn('#fact-value')).not.toBeNull();
        });
        type('#fact-value', 'fever');
        type('#fact-date', '1950');
        type('#fact-notes', 'from the parish book');
        choose('#add-fact-type', 'burial');
        await vi.waitFor(() => {
          TestBed.tick();
          expect(addFactIn('#fact-value')).toBeNull();
        });
        saveIn('app-add-fact-dialog').click();
        const post = http.expectOne('/api/persons/p1/facts');
        expect(post.request.method).toBe('POST');
        expect(post.request.body).toEqual({ type: 'burial', value: null, date: '1950', placeId: null, notes: 'from the parish book' });
        post.flush({ factId: 'f9', citationLinkIds: [] });
        (await pendingRequest(http, url)).flush(person());
      });

      /** Waits until the Add fact dialog has drawn the boxes of a military service, or drawn none of them. */
      async function serviceBoxes(shown: boolean): Promise<void> {
        await vi.waitFor(() => {
          TestBed.tick();
          expect(['#fact-militaryForce', '#fact-unit', '#fact-rank'].map((id) => addFactIn(id) !== null)).toEqual([shown, shown, shown]);
        });
      }

      it('adds a military service with its force, unit and rank', async () => {
        const el = await open(person());
        await addFact(el, 'Military service');
        await serviceBoxes(true);
        const labels = Array.from(document.body.querySelectorAll('app-add-fact-dialog app-fact-fields label')).map(textOf);
        expect(labels.slice(0, 4)).toEqual(['Military force', 'Unit', 'Rank', 'Date']);
        expect(addFactIn('app-fact-fields')!.textContent).toContain('Such as Royal Navy or Union Army.');
        expect(addFactIn('app-place-picker')).not.toBeNull();
        expect(addFactIn('#fact-value')).toBeNull();

        type('#fact-militaryForce', ' Luzon Guerrilla Army Forces ');
        type('#fact-unit', 'Squadron 203');
        type('#fact-rank', 'Private');
        saveIn('app-add-fact-dialog').click();

        const post = http.expectOne('/api/persons/p1/facts');
        expect(post.request.body).toEqual({
          type: 'military_service',
          value: null,
          militaryForce: 'Luzon Guerrilla Army Forces',
          unit: 'Squadron 203',
          rank: 'Private',
          date: null,
          placeId: null,
          notes: null,
        });
        post.flush({ factId: 'f9', citationLinkIds: [] });
        (await pendingRequest(http, url)).flush(person());
      });

      it('forgets a force, unit and rank when the type changes', async () => {
        const el = await open(person());
        await addFact(el, 'Military service');
        await serviceBoxes(true);
        type('#fact-rank', 'Private');
        choose('#add-fact-type', 'residence');
        await serviceBoxes(false);
        choose('#add-fact-type', 'military_service');
        await serviceBoxes(true);
        expect((addFactIn('#fact-rank') as HTMLInputElement).value).toBe('');
      });

      it("keeps the Add fact dialog open with the server's message when the save is refused", async () => {
        const el = await open(person());
        await addFact(el, 'Baptism');
        saveIn('app-add-fact-dialog').click();
        http
          .expectOne('/api/persons/p1/facts')
          .flush({ code: 'invalid_value', message: 'A birth fact takes no value.' }, { status: 400, statusText: 'Bad Request' });
        await vi.waitFor(() => {
          TestBed.tick();
          expect(addFactIn('[role="alert"]')?.textContent).toContain('A birth fact takes no value.');
        });
        expect(document.body.querySelector('app-add-fact-dialog')).not.toBeNull();
      });

      it('cites the fact added in Add fact by the citations chosen', async () => {
        const el = await open(person());
        await addFact(el, 'Baptism');
        choose('#add-fact-type', 'occupation');
        await vi.waitFor(() => {
          TestBed.tick();
          expect(addFactIn('#fact-value')).not.toBeNull();
        });
        type('#fact-value', 'farmer');

        type('app-citation-chooser input[role="combobox"]', 'Maribojoc');
        const found = await vi.waitFor(() => http.expectOne('/api/citations?q=Maribojoc&limit=8'));
        found.flush({
          truncated: false,
          results: [
            {
              citationId: 'c1',
              sourceId: 's1',
              createdAt: '2026-01-01T00:00:00Z',
              date: null,
              personIds: ['p1'],
              untrusted: { sourceTitle: 'Maribojoc baptisms', locator: 'no. 12', names: ['Juan Alag'] },
            },
          ],
        });
        (await vi.waitFor(() => http.expectOne('/api/search?q=Maribojoc&kind=source&limit=3'))).flush({ kind: 'source', truncated: false, results: [] });
        await vi.waitFor(() => {
          TestBed.tick();
          expect(document.body.querySelectorAll('[role="option"]').length).toBe(2);
        });
        document.body.querySelector<HTMLElement>('[role="option"]')!.click();
        TestBed.tick();
        expect(dialog()!.querySelector('[data-chosen-citation]')!.textContent).toContain('Maribojoc baptisms');
        expect(dialog()!.textContent).not.toContain("doesn't name");

        saveIn('app-add-fact-dialog').click();
        const post = http.expectOne('/api/persons/p1/facts');
        expect(post.request.body).toEqual({
          type: 'occupation',
          value: 'farmer',
          date: null,
          placeId: null,
          notes: null,
          citations: [{ citationId: 'c1' }],
        });
        post.flush({ factId: 'f9', citationLinkIds: ['l9'] });
        (await pendingRequest(http, url)).flush(person());
      });
    });

    const closed = (): Promise<void> =>
      vi.waitFor(() => {
        TestBed.tick();
        expect(document.body.querySelector('app-fact-dialog, app-relationship-dialog')).toBeNull();
      });

    const chosenIn = (root: ParentNode): (string | null)[] =>
      Array.from(root.querySelectorAll('[data-chosen-citation]')).map((c) => c.getAttribute('data-chosen-citation'));

    it("removes a citation in a fact's dialog and saves the change only with the fact", async () => {
      const el = await open(person());
      rowAction(el.querySelector('#fact-f1')!).click();
      await settle(el);
      const factDialog = () => document.body.querySelector('app-fact-dialog')!;
      expect(chosenIn(factDialog())).toEqual(['cit1', 'cit4']);
      type('#fact-date', '17 Nov 1914');
      factDialog().querySelector<HTMLButtonElement>('[data-chosen-citation="cit4"] button[aria-label="Remove Libro cit4"]')!.click();
      TestBed.tick();
      expect(chosenIn(factDialog())).toEqual(['cit1']);
      http.expectNone('/api/citation-links/l2');

      saveIn('app-fact-dialog').click();
      const put = http.expectOne('/api/facts/f1');
      expect(put.request.body).toEqual({ value: null, date: '17 Nov 1914', placeId: null, notes: null, addCitations: [], removeCitationLinkIds: ['l2'] });
      put.flush(null, noContent);
      (await pendingRequest(http, url)).flush(person());
      await closed();
    });

    it("leaves a fact's citations as they were when its dialog is cancelled", async () => {
      const el = await open(person());
      rowAction(el.querySelector('#fact-f1')!).click();
      await settle(el);
      const factDialog = document.body.querySelector('app-fact-dialog')!;
      factDialog.querySelector<HTMLButtonElement>('[data-chosen-citation="cit4"] button[aria-label="Remove Libro cit4"]')!.click();
      TestBed.tick();
      cancelDialog('app-fact-dialog');
      await answerDiscardQuestion('Discard');
      await closed();
      http.expectNone('/api/facts/f1');
      http.expectNone('/api/citation-links/l2');
      http.expectNone(url);
    });

    /** Waits until no dialog that edits or adds a fact or relationship is left, nor a question about one. */
    const allClosed = (): Promise<void> =>
      vi.waitFor(() => {
        TestBed.tick();
        expect(
          document.body.querySelector(`app-fact-dialog, app-add-fact-dialog, app-couple-fact-dialog, app-relationship-dialog, ${confirmDialog}`),
        ).toBeNull();
      });

    const inOpenDialog = (name: string, selector: string) => document.body.querySelector<HTMLElement>(`${name} ${selector}`)!;

    it('asks before closing a fact dialog only when something was entered or picked', async () => {
      const residence = fact('f1', 'residence', 'event', {
        date: dated('1914', '1914-01-01')!,
        place: place('pl1', 'Manila'),
        citations: [link('l1', 'cit1'), link('l2', 'cit4')],
      });
      const born = fact('f2', 'birth', 'event', { date: dated('about 1880', '1880-01-01')! });
      const el = await open(person({ facts: [born, residence] }));
      const openFact = async (id: string) => {
        rowAction(el.querySelector(`#fact-${id}`)!).click();
        await settle(el);
      };

      await openFact('f1');
      cancelDialog('app-fact-dialog');
      await allClosed();

      await openFact('f1');
      type('#fact-notes', 'seen twice');
      clickOutside();
      await answerDiscardQuestion('Keep editing');
      expect((inOpenDialog('app-fact-dialog', '#fact-notes') as HTMLTextAreaElement).value).toBe('seen twice');
      cancelDialog('app-fact-dialog');
      await answerDiscardQuestion('Discard');
      await allClosed();

      await openFact('f1');
      type('app-citation-chooser input[role="combobox"]', 'Maribojoc');
      cancelDialog('app-fact-dialog');
      await allClosed();

      openMenuFrom(buttonIn(el, 'Add fact'))
        .find((item) => item.textContent!.trim() === 'Baptism')!
        .click();
      await settle(el);
      type('app-add-fact-dialog app-place-picker input', 'c');
      cancelDialog('app-add-fact-dialog');
      await answerDiscardQuestion('Keep editing');
      type('app-add-fact-dialog app-place-picker input', '');
      cancelDialog('app-add-fact-dialog');
      await allClosed();

      await openFact('f2');
      type('#fact-date', '1881');
      cancelDialog('app-fact-dialog');
      await answerDiscardQuestion('Keep editing');
      type('#fact-date', '1880');
      cancelDialog('app-fact-dialog');
      await allClosed();
      http.expectNone('/api/facts/f1');
      http.expectNone('/api/facts/f2');
    });

    it('asks before closing a relationship or couple fact dialog once something changed, and not while it saves', async () => {
      const aleja: RelatedPersonView = { personId: 'p4', sex: 'female', untrusted: { nameAsWritten: 'Aleja Ramasola' }, life: null };
      const el = await open(person({ couples: [{ person: aleja, relation: 'spouse', marks: [], factIds: [] }] }));
      const openRelationship = async () => {
        rowAction(el.querySelector('#relationship-r1')!).click();
        await settle(el);
      };

      await openRelationship();
      cancelDialog('app-relationship-dialog');
      await allClosed();

      await openRelationship();
      choose('#relationship-status', 'challenged');
      pressEscape();
      await answerDiscardQuestion('Discard');
      await allClosed();

      openRowMenu(el.querySelector('.spouse-row')!)
        .find((item) => textOf(item) === 'Divorce')!
        .click();
      await settle(el);
      type('#fact-date', '1930');
      cancelDialog('app-couple-fact-dialog');
      await answerDiscardQuestion('Keep editing');
      saveIn('app-couple-fact-dialog').click();
      TestBed.tick();
      expect(buttonIn(document.body.querySelector('app-couple-fact-dialog')!, 'Cancel').disabled).toBe(true);
      http.expectOne('/api/persons/p1/facts').flush({ factId: 'f9', citationLinkIds: [] });
      (await pendingRequest(http, url)).flush(person());
      await allClosed();
    });

    it('loads the page again when a dialog closed with Cancel added a person to a citation', async () => {
      const el = await open(person());
      rowAction(el.querySelector('#relationship-r1')!).click();
      await settle(el);
      const card = document.body.querySelector('app-relationship-dialog [data-chosen-citation="cit2"]')!;
      Array.from(card.querySelectorAll('button')).find((b) => b.textContent?.trim() === 'Add Luis Cruz to it')!.click();
      (await pendingRequest(http, '/api/citations/cit2/names')).flush({ id: 'n9', personId: 'p2' });
      buttonIn(document.body.querySelector('app-relationship-dialog')!, 'Cancel').click();
      (await pendingRequest(http, url)).flush(person());
      await closed();
      http.expectNone('/api/relationships/r1');
    });

    it('says in the edit dialog how many citations support what it changes', async () => {
      const el = await open(person());
      rowAction(el.querySelector('#fact-f1')!).click();
      await settle(el);
      expect(document.body.querySelector('app-fact-dialog')!.textContent).toContain(
        'This fact belongs to the tree. 2 citations support it, and changes show under each of them.',
      );
      buttonIn(document.body.querySelector('app-fact-dialog')!, 'Cancel').click();
      await closed();

      rowAction(el.querySelector('#relationship-r1')!).click();
      await settle(el);
      expect(document.body.querySelector('app-relationship-dialog')!.textContent).toContain(
        'This relationship belongs to the tree. Changes show everywhere it appears.',
      );
    });

    it('asks before deleting a fact two citations support, saying so', async () => {
      const el = await open(person());
      rowAction(el.querySelector('#fact-f1')!).click();
      await settle(el);
      expect(chosenIn(document.body.querySelector('app-fact-dialog')!)).toEqual(['cit1', 'cit4']);
      buttonIn(document.body.querySelector('app-fact-dialog')!, 'Delete fact').click();
      await dialogDrawn(confirmDialog);
      expect(document.body.querySelector(confirmDialog)!.textContent).toContain(
        'Delete this fact? 2 citations support it, and it is deleted for all of them.',
      );
      http.expectNone('/api/facts/f1');
      buttonIn(document.body.querySelector(confirmDialog)!, 'Delete').click();
      const del = await pendingRequest(http, '/api/facts/f1');
      expect(del.request.method).toBe('DELETE');
      del.flush(null, noContent);
      (await pendingRequest(http, url)).flush(person());
      await closed();

      rowAction(el.querySelector('#relationship-r1')!).click();
      await settle(el);
      buttonIn(document.body.querySelector('app-relationship-dialog')!, 'Delete relationship').click();
      await dialogDrawn(confirmDialog);
      expect(document.body.querySelector(confirmDialog)!.textContent).toContain(
        'Delete this relationship? Its citation links are deleted with it.',
      );
      http.expectNone('/api/relationships/r1');
      buttonIn(document.body.querySelector(confirmDialog)!, 'Delete').click();
      const delRelationship = await pendingRequest(http, '/api/relationships/r1');
      expect(delRelationship.request.method).toBe('DELETE');
      delRelationship.flush(null, noContent);
      (await pendingRequest(http, url)).flush(person());
    });

    it('edits a relationship and deletes one after a confirmation', async () => {
      const el = await open(person());
      rowAction(el.querySelector('#relationship-r1')!).click();
      await settle(el);
      // The citations should name both people the relationship joins.
      expect(document.body.querySelector('app-relationship-dialog [data-chosen-citation="cit2"]')!.textContent).toContain("This citation doesn't name Luis Cruz.");
      choose('#relationship-type', 'adopted');
      choose('#relationship-status', 'disproven');
      TestBed.tick();
      choose('#relationship-status', 'challenged');
      TestBed.tick();
      saveIn('app-relationship-dialog').click();
      const put = http.expectOne('/api/relationships/r1');
      expect(put.request.method).toBe('PUT');
      expect(put.request.body).toEqual({ relationshipType: 'adopted', status: 'challenged', notes: null, addCitations: [], removeCitationLinkIds: [] });
      put.flush(null, noContent);
      (await pendingRequest(http, url)).flush(person());
      await closed();

      rowAction(el.querySelector('#relationship-r1')!).click();
      await settle(el);
      buttonIn(document.body.querySelector('app-relationship-dialog')!, 'Delete relationship').click();
      await dialogDrawn(confirmDialog);
      buttonIn(document.body.querySelector(confirmDialog)!, 'Delete').click();
      const del = await pendingRequest(http, '/api/relationships/r1');
      expect(del.request.method).toBe('DELETE');
    });

    it('reads the memos again after a fact is deleted, keeping those drawn until the new ones land', async () => {
      const el = await open(person(), '/persons/p1', [memo('nf', { factIds: ['f1'] }), memo('gone', { factIds: ['f1'] })]);
      const listed = () => Array.from(el.querySelectorAll('section.memos li a')).map((a) => a.getAttribute('href'));

      rowAction(el.querySelector('#fact-f1')!).click();
      await settle(el);
      buttonIn(document.body.querySelector('app-fact-dialog')!, 'Delete fact').click();
      await dialogDrawn(confirmDialog);
      buttonIn(document.body.querySelector(confirmDialog)!, 'Delete').click();
      (await pendingRequest(http, '/api/facts/f1')).flush(null, noContent);
      (await pendingRequest(http, url)).flush(person());
      await closed();
      harness.detectChanges();
      expect(listed()).toEqual(['/memos/nf', '/memos/gone']);
      expect(memosNamed(el.querySelector('#fact-f1')!)).toEqual(['/memos/nf', '/memos/gone']);

      await answerMemos([memo('nf', { factIds: ['f1'] })]);
      expect(listed()).toEqual(['/memos/nf']);
      expect(memosNamed(el.querySelector('#fact-f1')!)).toEqual(['/memos/nf']);
    });

    it('deletes a relationship and its citation links from inside its edit dialog', async () => {
      const el = await open(
        person({
          relationships: [
            relationship('r1', 'parent', { id: 'p2', name: 'Luis Cruz', sex: 'male' }, { citations: [link('l3', 'cit2'), link('l4', 'cit5')] }),
          ],
        }),
      );
      rowAction(el.querySelector('#relationship-r1')!).click();
      await settle(el);
      const relationshipDialog = () => document.body.querySelector('app-relationship-dialog')!;
      expect(chosenIn(relationshipDialog())).toEqual(['cit2', 'cit5']);

      buttonIn(relationshipDialog(), 'Delete relationship').click();
      await dialogDrawn(confirmDialog);
      buttonIn(document.body.querySelector(confirmDialog)!, 'Delete').click();
      const del = await pendingRequest(http, '/api/relationships/r1');
      expect(del.request.method).toBe('DELETE');
      del.flush(null, noContent);
      (await pendingRequest(http, url)).flush(person());
      await closed();
    });

    it("keeps the fact's dialog open with the server's message when its deletion is refused", async () => {
      const el = await open(person());
      rowAction(el.querySelector('#fact-f1')!).click();
      await settle(el);
      buttonIn(document.body.querySelector('app-fact-dialog')!, 'Delete fact').click();
      await dialogDrawn(confirmDialog);
      buttonIn(document.body.querySelector(confirmDialog)!, 'Delete').click();
      const del = await pendingRequest(http, '/api/facts/f1');
      TestBed.tick();
      expect(saveIn('app-fact-dialog').disabled).toBe(true);
      expect(buttonIn(document.body.querySelector('app-fact-dialog')!, 'Delete fact').disabled).toBe(true);
      del.flush({ code: 'conflict', message: 'The fact changed.' }, { status: 409, statusText: 'Conflict' });
      await vi.waitFor(() => {
        TestBed.tick();
        expect(document.body.querySelector('app-fact-dialog [role="alert"]')?.textContent).toContain('The fact changed.');
      });
      expect(saveIn('app-fact-dialog').disabled).toBe(false);
      http.expectNone(url);
    });

    it("edits a fact's notes and a relationship's notes, and sends a blank box as null", async () => {
      const el = await open(
        person({
          facts: [fact('f1', 'residence', 'event', { notes: 'seen twice' })],
          relationships: [relationship('r1', 'parent', { id: 'p2', name: 'Luis Cruz', sex: 'male' }, { untrusted: { notes: 'named in will' } })],
        }),
      );
      rowAction(el.querySelector('#fact-f1')!).click();
      await settle(el);
      expect(document.body.querySelector<HTMLTextAreaElement>('#fact-notes')!.value).toBe('seen twice');
      type('#fact-notes', 'seen three times');
      saveIn('app-fact-dialog').click();
      const factPut = http.expectOne('/api/facts/f1');
      expect(factPut.request.body.notes).toBe('seen three times');
      factPut.flush(null, noContent);
      (await pendingRequest(http, url)).flush(
        person({ facts: [fact('f1', 'residence', 'event', { notes: 'seen three times' })], relationships: [relationship('r1', 'parent', { id: 'p2', name: 'Luis Cruz', sex: 'male' }, { untrusted: { notes: 'named in will' } })] }),
      );
      await closed();
      rowAction(el.querySelector('#fact-f1')!).click();
      await settle(el);
      type('#fact-notes', '');
      saveIn('app-fact-dialog').click();
      const blankFact = http.expectOne('/api/facts/f1');
      expect(blankFact.request.body.notes).toBeNull();
      blankFact.flush(null, noContent);
      (await pendingRequest(http, url)).flush(
        person({ facts: [fact('f1', 'residence', 'event')], relationships: [relationship('r1', 'parent', { id: 'p2', name: 'Luis Cruz', sex: 'male' }, { untrusted: { notes: 'named in will' } })] }),
      );
      await closed();

      rowAction(el.querySelector('#relationship-r1')!).click();
      await settle(el);
      expect(document.body.querySelector<HTMLTextAreaElement>('#relationship-notes')!.value).toBe('named in will');
      type('#relationship-notes', 'confirmed');
      saveIn('app-relationship-dialog').click();
      const relationshipPut = http.expectOne('/api/relationships/r1');
      expect(relationshipPut.request.body.notes).toBe('confirmed');
      relationshipPut.flush(null, noContent);
      (await pendingRequest(http, url)).flush(
        person({ facts: [fact('f1', 'residence', 'event')], relationships: [relationship('r1', 'parent', { id: 'p2', name: 'Luis Cruz', sex: 'male' }, { untrusted: { notes: 'confirmed' } })] }),
      );
      await closed();
      rowAction(el.querySelector('#relationship-r1')!).click();
      await settle(el);
      type('#relationship-notes', '');
      saveIn('app-relationship-dialog').click();
      expect(http.expectOne('/api/relationships/r1').request.body.notes).toBeNull();
    });

    it("shows a fact's notes and a relationship's notes under their lines and nothing when there are none", async () => {
      const el = await open(
        person({
          facts: [fact('f1', 'residence', 'event', { notes: 'seen twice' }), fact('f2', 'baptism', 'event')],
          relationships: [relationship('r1', 'parent', { id: 'p2', name: 'Luis Cruz', sex: 'male' }, { untrusted: { notes: 'named in will' } })],
        }),
      );
      const factNotes = el.querySelectorAll('#fact-f1 p.notes');
      expect(factNotes.length).toBe(1);
      expect(factNotes[0].textContent).toContain('seen twice');
      expect(el.querySelector('#fact-f2 p.notes')).toBeNull();
      openEvidence(el.querySelector('#relationship-r1')!);
      const relationshipNotes = el.querySelectorAll('#relationship-r1 p.notes');
      expect(relationshipNotes.length).toBe(1);
      expect(relationshipNotes[0].textContent).toContain('named in will');
    });

    it("keeps the dialog open with the server's message when a fact edit is refused", async () => {
      const el = await open(person({ facts: [fact('f1', 'residence', 'event', { date: dated('1914', '1914-01-01') })] }));
      rowAction(el.querySelector('#fact-f1')!).click();
      await settle(el);
      saveIn('app-fact-dialog').click();
      http.expectOne('/api/facts/f1').flush({ code: 'invalid_value', message: 'Bad date.' }, { status: 400, statusText: 'Bad Request' });
      await vi.waitFor(() => {
        TestBed.tick();
        expect(document.body.querySelector('app-fact-dialog [role="alert"]')?.textContent).toContain('Bad date.');
      });
      expect(saveIn('app-fact-dialog').disabled).toBe(false);
    });
  });

  describe('photo', () => {
    afterEach(() => {
      document.body.querySelectorAll('.cdk-overlay-container').forEach((c) => (c.innerHTML = ''));
    });

    it('shows the photo by its key as a round button, or an empty avatar to add one', async () => {
      const photo = { key: 'k1', fromMediaId: 'm1', fromCitationImageId: null, originalRemoved: false, frame: { left: 0, top: 0, width: 1, height: 1 } };
      const el = await open(person({ photo }));
      const change = el.querySelector<HTMLButtonElement>('button[aria-label="Change photo"]')!;
      expect(change.querySelector('img')!.getAttribute('src')).toBe('/api/persons/p1/photo/k1');
      expect(change.querySelector('img')!.getAttribute('alt')).toBe('Photo of Juan Cruz');
      expect(el.querySelector('button[aria-label="Add photo"]')).toBeNull();
    });

    it('shows an empty avatar to add a photo, which opens the photo dialog', async () => {
      const bare = await open(person());
      const add = bare.querySelector<HTMLButtonElement>('button[aria-label="Add photo"]')!;
      expect(add.querySelector('img')).toBeNull();
      expect(bare.querySelector('button[aria-label="Change photo"]')).toBeNull();
      add.click();
      await dialogDrawn('app-photo-dialog');
      expect(document.body.querySelector('app-photo-dialog [hlmDialogTitle]')!.textContent!.trim()).toBe('Photo');
    });

    const frame = { left: 0.1, top: 0.2, width: 0.375, height: 0.5 };
    const savedPhoto = (overrides: Partial<NonNullable<PersonView['photo']>> = {}) => ({
      key: 'k1',
      fromMediaId: 'm1',
      fromCitationImageId: null,
      originalRemoved: false,
      frame,
      ...overrides,
    });
    const choice = (id: string, sourceTitle: string, name: string | null, kind = 'file') => ({
      kind,
      id,
      sourceId: `s-${id}`,
      citationId: null,
      contentType: 'image/jpeg',
      byteSize: 10,
      sha256: `sha-${id}`,
      untrusted: { name, sourceTitle, locator: null },
    });
    const choicesUrl = (r: { url: string; params: { get(name: string): string | null } }, q: string | null) =>
      r.url === '/api/persons/p1/photo-choices' && r.params.get('q') === q;
    const dialogButton = (text: string) => findButton(document.body.querySelector('app-photo-dialog')!, text);

    it('lists the photo choices as tiles titled by name over their source, and searches them', async () => {
      const el = await open(person());
      el.querySelector<HTMLButtonElement>('button[aria-label="Add photo"]')!.click();
      await dialogDrawn('app-photo-dialog');
      http
        .expectOne((r) => choicesUrl(r, null))
        .flush({
          truncated: true,
          choices: [
            choice('c1', 'Reyes album', 'Wedding, 1952', 'citation_image'),
            choice('m2', 'Photo of Ana Reyes', 'IMG_2034.jpg'),
          ],
        });
      TestBed.tick();
      const tiles = Array.from(document.body.querySelectorAll<HTMLButtonElement>('app-photo-dialog button[data-photo-tile]'));
      expect(tiles.map((t) => t.querySelector('[data-tile-title]')!.textContent!.trim())).toEqual(['Wedding, 1952', 'IMG_2034.jpg']);
      expect(tiles.map((t) => t.querySelector('[data-tile-source]')!.textContent!.trim())).toEqual(['Reyes album', 'Photo of Ana Reyes']);
      expect(tiles[0].querySelector('img')!.getAttribute('src')).toBe('/api/media/c1/thumbnail/small');
      expect(tiles[0].querySelector('img')!.getAttribute('loading')).toBe('lazy');
      expect(document.body.querySelector('app-photo-dialog')!.textContent).toContain('There are more images than shown. Search to find the others.');

      typeInto('app-photo-dialog input[type="search"]', 'wedd');
      const search = await vi.waitFor(() => http.expectOne((r) => choicesUrl(r, 'wedd')));
      search.flush({ truncated: false, choices: [] });
      TestBed.tick();
      expect(document.body.querySelector('app-photo-dialog')!.textContent).toContain('No images match.');
    });

    it('shows each photo choice as a small thumbnail and an icon when it fails', async () => {
      fakeImaging();
      const el = await open(person());
      el.querySelector<HTMLButtonElement>('button[aria-label="Add photo"]')!.click();
      await dialogDrawn('app-photo-dialog');
      http
        .expectOne((r) => choicesUrl(r, null))
        .flush({ truncated: false, choices: [choice('c1', 'Reyes album', 'Wedding, 1952', 'citation_image')] });
      TestBed.tick();
      const tile = document.body.querySelector<HTMLButtonElement>('app-photo-dialog button[data-photo-tile]')!;
      const thumbnail = tile.querySelector('img')!;
      expect(thumbnail.getAttribute('src')).toBe('/api/media/c1/thumbnail/small');

      thumbnail.dispatchEvent(new Event('error'));
      TestBed.tick();
      expect(tile.querySelector('img')).toBeNull();
      expect(tile.querySelector('ng-icon')).not.toBeNull();

      tile.click();
      await vi.waitFor(() => {
        TestBed.tick();
        expect(document.body.querySelector('app-photo-dialog [data-photo-stage] img')).not.toBeNull();
      });
      expect(document.body.querySelector('app-photo-dialog [data-photo-stage] img')!.getAttribute('src')).toBe('/api/media/c1');
    });

    it('says when the images could not be loaded', async () => {
      const el = await open(person());
      el.querySelector<HTMLButtonElement>('button[aria-label="Add photo"]')!.click();
      await dialogDrawn('app-photo-dialog');
      http.expectOne((r) => choicesUrl(r, null)).flush({ code: 'x', message: 'no' }, { status: 500, statusText: 'Error' });
      TestBed.tick();
      expect(document.body.querySelector('app-photo-dialog')!.textContent).toContain('Could not load the images. Try again.');
    });

    it('removes the photo after asking', async () => {
      const el = await open(person({ photo: savedPhoto() }));
      el.querySelector<HTMLButtonElement>('button[aria-label="Change photo"]')!.click();
      await dialogDrawn('app-photo-dialog');
      http.expectOne((r) => choicesUrl(r, null)).flush({ truncated: false, choices: [] });
      expect(dialogButton('Adjust framing')).toBeDefined();
      dialogButton('Remove photo')!.click();
      await dialogDrawn(confirmDialog);
      http.expectNone('/api/persons/p1/photo');
      expect(document.body.querySelector(confirmDialog)!.textContent).toContain("Remove this person's photo?");
      findButton(document.body.querySelector(confirmDialog)!, 'Remove photo')!.click();
      const del = await pendingRequest(http, '/api/persons/p1/photo');
      expect(del.request.method).toBe('DELETE');
      del.flush(null, noContent);
      const reload = await pendingRequest(http, url);
      reload.flush(person());
    });

    /** Replaces the browser's imaging with one that answers a 4000 by 3000 image and records the frames it is asked to crop. */
    function fakeImaging(): { frames: { left: number; top: number; size: number }[] } {
      const imaging = TestBed.inject(PhotoImaging);
      const frames: { left: number; top: number; size: number }[] = [];
      vi.spyOn(imaging, 'load').mockResolvedValue({ width: 4000, height: 3000, bitmap: { close: () => {} } as ImageBitmap });
      vi.spyOn(imaging, 'crop').mockImplementation(async (_bitmap, frame) => {
        frames.push({ left: frame.left, top: frame.top, size: frame.size });
        return new Blob(['jpeg'], { type: 'image/jpeg' });
      });
      return { frames };
    }

    it('frames a chosen image and saves the cropped photo taken from it', async () => {
      const { frames } = fakeImaging();
      const el = await open(person());
      el.querySelector<HTMLButtonElement>('button[aria-label="Add photo"]')!.click();
      await dialogDrawn('app-photo-dialog');
      http
        .expectOne((r) => choicesUrl(r, null))
        .flush({ truncated: false, choices: [choice('c1', 'Reyes album', 'Wedding, 1952', 'citation_image')] });
      TestBed.tick();
      document.body.querySelector<HTMLButtonElement>('app-photo-dialog button[data-photo-tile]')!.click();
      await vi.waitFor(() => {
        TestBed.tick();
        expect(document.body.querySelector('app-photo-dialog [data-photo-frame]')).not.toBeNull();
      });
      const dialog = document.body.querySelector('app-photo-dialog')!;
      expect(dialog.querySelector('button[data-photo-tile]')).toBeNull();
      expect(dialog.querySelector('[role="slider"]')!.getAttribute('aria-label')).toBe('Zoom');
      await vi.waitFor(() => {
        TestBed.tick();
        expect(dialogButton('Save photo')!.disabled).toBe(false);
      });
      dialogButton('Save photo')!.click();
      const post = await vi.waitFor(() => http.expectOne('/api/persons/p1/photo'));
      expect(frames).toEqual([{ left: 500, top: 0, size: 3000 }]);
      expect(post.request.method).toBe('POST');
      const form = post.request.body as FormData;
      expect(form.get('photo')).toBeInstanceOf(Blob);
      expect(form.get('fromCitationImageId')).toBe('c1');
      expect(form.has('fromMediaId')).toBe(false);
      expect(form.get('frameLeft')).toBe('0.125');
      expect(form.get('frameTop')).toBe('0');
      expect(form.get('frameWidth')).toBe('0.75');
      expect(form.get('frameHeight')).toBe('1');
      TestBed.tick();
      expect(dialogButton('Saving…')).toBeDefined();
      post.flush({ key: 'k2', sourceId: null });
      const reload = await pendingRequest(http, url);
      reload.flush(person());
    });

    it('goes back from the frame to the tiles', async () => {
      fakeImaging();
      const el = await open(person());
      el.querySelector<HTMLButtonElement>('button[aria-label="Add photo"]')!.click();
      await dialogDrawn('app-photo-dialog');
      http.expectOne((r) => choicesUrl(r, null)).flush({ truncated: false, choices: [choice('m2', 'Reyes album', 'a.jpg')] });
      TestBed.tick();
      document.body.querySelector<HTMLButtonElement>('app-photo-dialog button[data-photo-tile]')!.click();
      await vi.waitFor(() => {
        TestBed.tick();
        expect(dialogButton('Back')).toBeDefined();
      });
      dialogButton('Back')!.click();
      TestBed.tick();
      expect(document.body.querySelectorAll('app-photo-dialog button[data-photo-tile]').length).toBe(1);
      expect(document.body.querySelector('app-photo-dialog [data-photo-frame]')).toBeNull();
    });

    it('starts Adjust framing from the saved frame', async () => {
      const { frames } = fakeImaging();
      const el = await open(person({ photo: savedPhoto() }));
      el.querySelector<HTMLButtonElement>('button[aria-label="Change photo"]')!.click();
      await dialogDrawn('app-photo-dialog');
      http.expectOne((r) => choicesUrl(r, null)).flush({ truncated: false, choices: [] });
      TestBed.tick();
      dialogButton('Adjust framing')!.click();
      await vi.waitFor(() => {
        TestBed.tick();
        expect(dialogButton('Save photo')!.disabled).toBe(false);
      });
      dialogButton('Save photo')!.click();
      const post = await vi.waitFor(() => http.expectOne('/api/persons/p1/photo'));
      expect(frames).toEqual([{ left: 400, top: 600, size: 1500 }]);
      const form = post.request.body as FormData;
      expect(form.get('fromMediaId')).toBe('m1');
      expect(form.has('fromCitationImageId')).toBe(false);
    });

    it('says when the chosen image cannot be loaded and keeps Back', async () => {
      vi.spyOn(TestBed.inject(PhotoImaging), 'load').mockRejectedValue(new Error('bad'));
      const el = await open(person());
      el.querySelector<HTMLButtonElement>('button[aria-label="Add photo"]')!.click();
      await dialogDrawn('app-photo-dialog');
      http.expectOne((r) => choicesUrl(r, null)).flush({ truncated: false, choices: [choice('m2', 'Reyes album', 'a.jpg')] });
      TestBed.tick();
      document.body.querySelector<HTMLButtonElement>('app-photo-dialog button[data-photo-tile]')!.click();
      await vi.waitFor(() => {
        TestBed.tick();
        expect(document.body.querySelector('app-photo-dialog')!.textContent).toContain('Could not load this image.');
      });
      expect(dialogButton('Back')).toBeDefined();
      expect(dialogButton('Save photo')!.disabled).toBe(true);
    });

    it('asks before closing a dialog about the person only when something in it changed', async () => {
      let cropped: (photo: Blob) => void = () => {};
      let failCrop = true;
      fakeImaging();
      vi.spyOn(TestBed.inject(PhotoImaging), 'crop').mockImplementation(() => {
        if (failCrop) {
          failCrop = false;
          return Promise.reject(new Error('no canvas'));
        }
        return new Promise<Blob>((resolve) => (cropped = resolve));
      });
      const el = await open(person({ untrusted: { notes: 'Two of the name' }, photo: savedPhoto() }));
      const section = (title: string) =>
        Array.from(el.querySelectorAll('section')).find((s) => s.querySelector('h2')?.textContent?.trim() === title)!;

      const boxes = [
        {
          name: 'app-person-name-dialog',
          open: () => menuItem(section('Names').querySelector('li')!, 'Edit name')!.click(),
          box: '#person-name',
        },
        { name: 'app-person-details-dialog', open: () => findButton(el, 'Edit')!.click(), box: '#person-notes' },
        {
          name: 'app-external-id-dialog',
          open: () => menuItem(section('External IDs').querySelector('li')!, 'Edit ID')!.click(),
          box: '#external-id-value',
        },
      ];
      for (const { name, open: openDialog, box } of boxes) {
        openDialog();
        await dialogDrawn(name);
        cancelDialog(name);
        await dialogGone(name);

        openDialog();
        await dialogDrawn(name);
        typeInto(`${name} ${box}`, 'Changed');
        cancelDialog(name);
        await answerDiscardQuestion('Discard');
        await dialogGone(name);
      }

      const openRelative = async () => {
        addRelative(el, 'Add parent');
        await dialogDrawn('app-relative-dialog');
      };
      const relative = () => document.body.querySelector('app-relative-dialog')!;
      const searchLuis = () => searchPeople(http, relative(), 'luis', [sourceHit('p9', 'Luis Cruz')]);

      await openRelative();
      await searchLuis();
      cancelDialog('app-relative-dialog');
      await dialogGone('app-relative-dialog');

      // A new person starts with the name typed, so it is already something to lose.
      await openRelative();
      await searchLuis();
      await choosePersonOption(relative(), 'Add “luis” as a new person');
      await vi.waitFor(() => expect(document.body.querySelector<HTMLInputElement>('#person-name')?.value).toBe('luis'));
      cancelDialog('app-relative-dialog');
      await answerDiscardQuestion('Discard');
      await dialogGone('app-relative-dialog');

      await openRelative();
      await searchLuis();
      await choosePersonOption(relative(), 'Luis Cruz');
      cancelDialog('app-relative-dialog');
      await answerDiscardQuestion('Discard');
      await dialogGone('app-relative-dialog');

      const openFraming = async () => {
        el.querySelector<HTMLButtonElement>('button[aria-label="Change photo"]')!.click();
        await dialogDrawn('app-photo-dialog');
        http.expectOne((r) => choicesUrl(r, null)).flush({ truncated: false, choices: [] });
        TestBed.tick();
        dialogButton('Adjust framing')!.click();
        await framed();
      };

      await openFraming();
      cancelDialog('app-photo-dialog');
      await dialogGone('app-photo-dialog');

      await openFraming();
      document.body
        .querySelector('app-photo-dialog [role="slider"]')!
        .dispatchEvent(new KeyboardEvent('keydown', { key: 'End', bubbles: true }));
      TestBed.tick();
      cancelDialog('app-photo-dialog');
      await answerDiscardQuestion('Keep editing');

      dialogButton('Save photo')!.click();
      await vi.waitFor(() => {
        TestBed.tick();
        expect(dialogText()).toContain('Could not prepare the photo.');
      });
      cancelDialog('app-photo-dialog');
      await answerDiscardQuestion('Keep editing');

      dialogButton('Save photo')!.click();
      TestBed.tick();
      expect(dialogButton('Cancel')!.disabled).toBe(true);
      expect(dialogButton('Back')!.disabled).toBe(true);
      pressEscape();
      expect(document.body.querySelector(confirmDialog)).toBeNull();
      expect(document.body.querySelector('app-photo-dialog')).not.toBeNull();
      http.expectNone('/api/persons/p1/photo');

      cropped(new Blob(['jpeg'], { type: 'image/jpeg' }));
      const post = await vi.waitFor(() => http.expectOne('/api/persons/p1/photo'));
      post.flush({ key: 'k2', sourceId: null });
      (await pendingRequest(http, url)).flush(person());
      await dialogGone('app-photo-dialog');
    });

    const ana = () => {
      const base = person();
      return person({ names: [{ ...base.names[0], untrusted: { nameAsWritten: 'Ana Reyes' } }] });
    };
    const exactTitle = 'Photo of Ana Reyes';
    const sourceHit = (id: string, title: string) => ({
      id,
      sex: null,
      lifeStatus: null,
      parentPlaceId: null,
      untrusted: { nameAsWritten: title, writtenAs: null, writtenInSourceTitle: null },
    });
    const searchFor = (r: { url: string; params: { get(name: string): string | null } }, q: string) =>
      r.url === '/api/search' && r.params.get('q') === q && r.params.get('kind') === 'source';
    const sourcePage = (title: string, contentTypes: string[]) => ({
      id: 'x',
      version: 1,
      untrusted: { title, notes: null },
      holdings: [],
      citations: [],
      files: contentTypes.map((contentType, i) => ({
        mediaId: `f${i}`,
        citationId: null,
        citationHoldingId: null,
        sourceId: 'x',
        holdingIds: [],
        contentType,
        byteSize: 1,
        sha256: `h${i}`,
        untrusted: { name: null, originalFileName: null, notes: null },
      })),
    });
    const sourceUrl = (id: string) => `/api/sources/${id}`;

    async function openPhotoDialog(): Promise<void> {
      const el = await open(ana());
      el.querySelector<HTMLButtonElement>('button[aria-label="Add photo"]')!.click();
      await dialogDrawn('app-photo-dialog');
      http.expectOne((r) => choicesUrl(r, null)).flush({ truncated: false, choices: [] });
      TestBed.tick();
    }

    function dropFile(file: File, target = '[data-drop-area]'): void {
      const area = document.body.querySelector<HTMLElement>(`app-photo-dialog ${target}`)!;
      const event = new Event('drop', { bubbles: true, cancelable: true });
      Object.defineProperty(event, 'dataTransfer', { value: { files: [file] } });
      area.dispatchEvent(event);
    }

    const answerHash = async (hash: string, choices: ReturnType<typeof choice>[]) => {
      const request = await vi.waitFor(() =>
        http.expectOne((r) => r.url === '/api/persons/p1/photo-choices' && r.params.get('sha256') === hash),
      );
      request.flush({ truncated: false, choices });
      TestBed.tick();
    };
    const answer = async (url: string, body: object) => {
      const request = await vi.waitFor(() => http.expectOne(url));
      request.flush(body);
      TestBed.tick();
    };
    const dialogText = () => document.body.querySelector('app-photo-dialog')!.textContent!;
    const framed = () =>
      vi.waitFor(() => {
        TestBed.tick();
        expect(dialogButton('Save photo')!.disabled).toBe(false);
      });
    const sourceLink = (text: string) => dialogButton(text);
    const titleBox = () => document.body.querySelector<HTMLInputElement>('app-photo-dialog input[aria-label="Source title"]')!;

    it('uploads a dropped photo to a new source named for the person unless a suggestion is taken', async () => {
      fakeImaging();
      const imaging = TestBed.inject(PhotoImaging);
      vi.spyOn(imaging, 'hash').mockResolvedValue('h1');
      window.localStorage.setItem('kapwa.photo.lastSourceId', 's2');
      await openPhotoDialog();

      /** Drops ana.jpg and answers the reads it starts; `exact` is the source titled as the default, if any. */
      const dropAna = async (exact: string | null) => {
        dropFile(new File(['x'], 'ana.jpg', { type: 'image/jpeg' }));
        await answerHash('h1', []);
        await answer(
          `/api/search?q=${encodeURIComponent(exactTitle)}&kind=source`,
          { kind: 'source', truncated: false, results: exact ? [sourceHit(exact, exactTitle), sourceHit('s9', `${exactTitle} (copy)`)] : [] },
        );
        if (exact) {
          await answer(sourceUrl(exact), sourcePage(exactTitle, ['image/jpeg', 'image/png', 'image/webp', 'application/pdf']));
        }
        if (exact !== 's2') {
          await answer(sourceUrl('s2'), sourcePage('Reyes album', []));
        }
        await framed();
      };

      await dropAna('s1');
      expect(titleBox().value).toBe(exactTitle);
      expect(dialogText()).toContain('The original is saved to the new source');
      expect(sourceLink(`or add to ${exactTitle} (has 3 photos)`)).toBeDefined();
      expect(sourceLink('or use Reyes album (used last)')).toBeDefined();
      expect(dialogText()).toContain('A source with this title exists');

      // The default: a new source titled for the person.
      dialogButton('Save photo')!.click();
      let post = await vi.waitFor(() => http.expectOne('/api/persons/p1/photo'));
      let form = post.request.body as FormData;
      expect((form.get('original') as File).name).toBe('ana.jpg');
      expect(form.get('sourceTitle')).toBe(exactTitle);
      expect(form.has('sourceId')).toBe(false);
      expect(form.has('fromMediaId')).toBe(false);
      post.flush({ key: 'k2', sourceId: 's7' }, { status: 500, statusText: 'Error' });
      TestBed.tick();
      expect(window.localStorage.getItem('kapwa.photo.lastSourceId')).toBe('s2');

      // A suggestion: the line names that source and a link goes back to a new one.
      dialogButton('Back')!.click();
      TestBed.tick();
      await dropAna('s1');
      sourceLink('or use Reyes album (used last)')!.click();
      TestBed.tick();
      expect(dialogText()).toContain('The original is saved to Reyes album');
      expect(titleBox()).toBeNull();
      dialogButton('Save photo')!.click();
      post = await vi.waitFor(() => http.expectOne('/api/persons/p1/photo'));
      form = post.request.body as FormData;
      expect(form.get('sourceId')).toBe('s2');
      expect(form.has('sourceTitle')).toBe(false);
      post.flush({ key: 'k3', sourceId: 's2' });
      expect(window.localStorage.getItem('kapwa.photo.lastSourceId')).toBe('s2');
      const reload = await pendingRequest(http, url);
      reload.flush(ana());
    });

    it('offers one suggestion when the source used last is the one titled for the person, and notes a typed title that exists', async () => {
      fakeImaging();
      vi.spyOn(TestBed.inject(PhotoImaging), 'hash').mockResolvedValue('h1');
      window.localStorage.setItem('kapwa.photo.lastSourceId', 's1');
      await openPhotoDialog();
      dropFile(new File(['x'], 'ana.jpg', { type: 'image/jpeg' }));
      await answerHash('h1', []);
      await answer(`/api/search?q=${encodeURIComponent(exactTitle)}&kind=source`, { kind: 'source', truncated: false, results: [sourceHit('s1', exactTitle)] });
      await answer(sourceUrl('s1'), sourcePage(exactTitle, ['image/png']));
      await framed();
      expect(dialogText()).toContain(`or add to ${exactTitle} (has 1 photos)`);
      expect(dialogText()).not.toContain('(used last)');

      const textDrop = new Event('drop', { bubbles: true, cancelable: true });
      Object.defineProperty(textDrop, 'dataTransfer', { value: { files: [] } });
      titleBox().dispatchEvent(textDrop);
      expect(textDrop.defaultPrevented).toBe(false);
      const fileDrop = new Event('drop', { bubbles: true, cancelable: true });
      Object.defineProperty(fileDrop, 'dataTransfer', { value: { files: [new File(['x'], 'scan.pdf', { type: 'application/pdf' })] } });
      titleBox().dispatchEvent(fileDrop);
      TestBed.tick();
      expect(fileDrop.defaultPrevented).toBe(true);
      expect(dialogText()).toContain('Use a JPEG, PNG or WebP image.');

      typeInto('app-photo-dialog input[aria-label="Source title"]', 'Reyes album');
      const found = await vi.waitFor(() => http.expectOne((r) => searchFor(r, 'Reyes album')));
      found.flush({ kind: 'source', truncated: false, results: [sourceHit('s2', 'Reyes album'), sourceHit('s3', 'Reyes album 2')] });
      TestBed.tick();
      expect(dialogText()).toContain('A source with this title exists');
      expect(dialogButton('Save photo')!.disabled).toBe(false);
      dialogButton('Save photo')!.click();
      const post = await vi.waitFor(() => http.expectOne('/api/persons/p1/photo'));
      expect((post.request.body as FormData).get('sourceTitle')).toBe('Reyes album');
    });

    it.each([
      { status: 'living', reason: 'birth', year: 1952 },
      { status: 'unknown', reason: 'no_dates', year: null },
      { status: 'deceased', reason: 'child', year: 1925 },
    ] as const)(
      "leaves the new source's title blank for a photo of someone not known to be dead: $status",
      async (lifeStatus) => {
        fakeImaging();
        vi.spyOn(TestBed.inject(PhotoImaging), 'hash').mockResolvedValue('h1');
        window.localStorage.setItem('kapwa.photo.lastSourceId', 's2');
        const el = await open({ ...ana(), lifeStatus });
        el.querySelector<HTMLButtonElement>('button[aria-label="Add photo"]')!.click();
        await dialogDrawn('app-photo-dialog');
        http.expectOne((r) => choicesUrl(r, null)).flush({ truncated: false, choices: [] });
        TestBed.tick();
        dropFile(new File(['x'], 'ana.jpg', { type: 'image/jpeg' }));
        await answerHash('h1', []);
        // The source used last is read after any search for the default title would have been sent.
        await answer(sourceUrl('s2'), sourcePage('Reyes album', []));
        http.expectNone((r) => r.url === '/api/search');
        await vi.waitFor(() => {
          TestBed.tick();
          expect(sourceLink('or use Reyes album (used last)')).toBeDefined();
        });
        expect(titleBox().value).toBe('');
        expect(dialogText()).not.toContain('or add to');

        typeInto('app-photo-dialog input[aria-label="Source title"]', 'At home');
        await framed();
        typeInto('app-photo-dialog input[aria-label="Source title"]', '');
        TestBed.tick();
        expect(dialogButton('Save photo')!.disabled).toBe(true);
      },
    );

    it('keeps a tile picked while a dropped photo is still being checked', async () => {
      fakeImaging();
      let finishHash: (hash: string) => void = () => undefined;
      vi.spyOn(TestBed.inject(PhotoImaging), 'hash').mockReturnValue(new Promise((resolve) => (finishHash = resolve)));
      const el = await open(ana());
      el.querySelector<HTMLButtonElement>('button[aria-label="Add photo"]')!.click();
      await dialogDrawn('app-photo-dialog');
      http.expectOne((r) => choicesUrl(r, null)).flush({ truncated: false, choices: [choice('m4', 'Reyes album', 'wedding.jpg')] });
      TestBed.tick();

      dropFile(new File(['x'], 'ana.jpg', { type: 'image/jpeg' }));
      document.body.querySelector<HTMLButtonElement>('app-photo-dialog [data-photo-tile]')!.click();
      TestBed.tick();
      finishHash('h1');
      await framed();
      http.expectNone((r) => r.params.has('sha256'));

      dialogButton('Save photo')!.click();
      const post = await vi.waitFor(() => http.expectOne('/api/persons/p1/photo'));
      const form = post.request.body as FormData;
      expect(form.get('fromMediaId')).toBe('m4');
      expect(form.has('original')).toBe(false);
    });

    it('says when a dropped photo is already saved and uses it', async () => {
      fakeImaging();
      vi.spyOn(TestBed.inject(PhotoImaging), 'hash').mockResolvedValue('h1');
      await openPhotoDialog();
      dropFile(new File(['x'], 'ana.jpg', { type: 'image/jpeg' }));
      await answerHash('h1', [choice('m3', 'Reyes album', 'ana.jpg')]);
      await framed();
      expect(dialogText()).toContain('Already saved on Reyes album');
      expect(titleBox()).toBeNull();
      dialogButton('Save photo')!.click();
      const post = await vi.waitFor(() => http.expectOne('/api/persons/p1/photo'));
      const form = post.request.body as FormData;
      expect(form.get('fromMediaId')).toBe('m3');
      expect(form.has('original')).toBe(false);
    });

    it('refuses a file too large or not an image', async () => {
      const hash = vi.spyOn(TestBed.inject(PhotoImaging), 'hash');
      await openPhotoDialog();
      const big = new File(['x'], 'big.jpg', { type: 'image/jpeg' });
      Object.defineProperty(big, 'size', { value: 60_000_000 });
      dropFile(big);
      TestBed.tick();
      expect(dialogText()).toContain('Use an image of at most 50 MiB.');
      dropFile(new File(['x'], 'scan.pdf', { type: 'application/pdf' }));
      TestBed.tick();
      expect(dialogText()).toContain('Use a JPEG, PNG or WebP image.');
      expect(dialogText()).not.toContain('at most 50 MiB');
      expect(hash).not.toHaveBeenCalled();
      passOverKeptRecords(http);
      http.expectNone((r) => r.url !== '/api/persons/p1/photo-choices' || r.params.has('sha256'));
      expect(document.body.querySelector('app-photo-dialog [data-photo-frame]')).toBeNull();
    });

    it('frames a photo dropped on the framer in place of the one being framed, and says when one is refused', async () => {
      fakeImaging();
      vi.spyOn(TestBed.inject(PhotoImaging), 'hash').mockResolvedValue('h1');
      const el = await open(ana());
      el.querySelector<HTMLButtonElement>('button[aria-label="Add photo"]')!.click();
      await dialogDrawn('app-photo-dialog');
      http.expectOne((r) => choicesUrl(r, null)).flush({ truncated: false, choices: [choice('m4', 'Reyes album', 'wedding.jpg')] });
      TestBed.tick();
      dropFile(new File(['x'], 'scan.pdf', { type: 'application/pdf' }));
      TestBed.tick();
      expect(dialogText()).toContain('Use a JPEG, PNG or WebP image.');
      document.body.querySelector<HTMLButtonElement>('app-photo-dialog [data-photo-tile]')!.click();
      await framed();
      expect(dialogText()).not.toContain('Use a JPEG, PNG or WebP image.');

      dropFile(new File(['x'], 'scan.pdf', { type: 'application/pdf' }), 'app-photo-framer');
      TestBed.tick();
      expect(dialogText()).toContain('Use a JPEG, PNG or WebP image.');
      expect(document.body.querySelector('app-photo-dialog [data-photo-frame]')).not.toBeNull();

      dropFile(new File(['x'], 'ana.jpg', { type: 'image/jpeg' }), 'app-photo-framer');
      await answerHash('h1', [choice('m3', 'Census 1900', 'ana.jpg')]);
      await framed();
      expect(dialogText()).toContain('Already saved on Census 1900');
      expect(dialogText()).not.toContain('Use a JPEG, PNG or WebP image.');
      dialogButton('Save photo')!.click();
      const post = await vi.waitFor(() => http.expectOne('/api/persons/p1/photo'));
      expect((post.request.body as FormData).get('fromMediaId')).toBe('m3');
    });

    it('says the original was removed and offers no adjusting', async () => {
      const el = await open(person({ photo: savedPhoto({ originalRemoved: true, fromMediaId: null }) }));
      el.querySelector<HTMLButtonElement>('button[aria-label="Change photo"]')!.click();
      await dialogDrawn('app-photo-dialog');
      http.expectOne((r) => choicesUrl(r, null)).flush({ truncated: false, choices: [] });
      TestBed.tick();
      expect(document.body.querySelector('app-photo-dialog')!.textContent).toContain('Original removed');
      expect(dialogButton('Adjust framing')).toBeUndefined();
      expect(dialogButton('Remove photo')).toBeDefined();
    });
  });
});
