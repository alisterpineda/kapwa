import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { vi } from 'vitest';
import { routes } from '../app.routes';
import { HomeFamilyView, PedigreeSlotView } from '../core/models';
import { SessionUser } from '../core/session.service';
import { Toasts } from '../core/toasts';
import { findButton, noContent, textOf } from '../testing/dialog';
import { answerEmptyCheck, cardTitles, homeCard, noFamily } from '../testing/home';
import { openRequest, pendingRequest } from '../testing/http';
import { answerNoSession } from '../testing/session';
import { descendant, spouseCouple, throughMatch } from '../testing/tree';

const slot = (number: number, personId: string, name: string, more: Partial<PedigreeSlotView> = {}): PedigreeSlotView => ({
  number,
  personId,
  sex: number % 2 === 0 ? 'male' : 'female',
  moreParents: 0,
  untrusted: { nameAsWritten: name },
  ...more,
});

const own: HomeFamilyView = {
  ...noFamily,
  kind: 'own',
  own: {
    rootPersonId: 'p1',
    slots: [
      slot(1, 'p1', 'Clara Whitfield', { siblings: 2 }),
      slot(2, 'p2', 'John Whitfield', { life: { birth: { sortDate: '1950-01-01', normalized: '1950', qualifier: 'exact' } as never, death: null } }),
      slot(3, 'p3', 'Amina Diallo'),
      slot(6, 'p6', 'Moussa Diallo', { parentsBeyond: true }),
    ],
  },
};

const starting: HomeFamilyView = {
  ...noFamily,
  kind: 'starting',
  surname: 'Venthorpe',
  starting: {
    rootPersonId: 'h',
    root: descendant('h', [
      {
        ...spouseCouple,
        coParents: [descendant('e', [], false, 'Edith Pell').person],
        children: [
          descendant('w', [{ kind: 'unrecorded', coParents: [], children: [descendant('r', [], true, 'Rose Venthorpe')] }], false, 'Walter Venthorpe'),
        ],
      },
    ], false, 'Henry Venthorpe'),
  },
};

describe('FamilyWidget', () => {
  let http: HttpTestingController;
  let harness: RouterTestingHarness;

  beforeEach(async () => {
    localStorage.clear();
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter(routes)],
    });
    http = TestBed.inject(HttpTestingController);
    harness = await RouterTestingHarness.create();
  });

  afterEach(() => {
    vi.restoreAllMocks();
    localStorage.clear();
  });

  const page = () => harness.routeNativeElement as HTMLElement;

  async function draw(): Promise<void> {
    await harness.fixture.whenStable();
    harness.detectChanges();
  }

  /** Opens the home page as a viewer, whose family widget is answered with the family. */
  async function open(family: HomeFamilyView, user: Partial<SessionUser> = {}): Promise<void> {
    const navigation = harness.navigateByUrl('/');
    (await openRequest(http, (r) => r.url === '/api/auth/me')).flush({ userId: 'u1', userName: 'ana', role: 'viewer', sourceFiles: true, memos: true, ...user });
    await navigation;
    await answerEmptyCheck(http);
    if (user.userId !== null) {
      (await pendingRequest(http, '/api/preferences/home')).flush({ template: 'family', widgets: null });
    }
    await draw();
    (await openRequest(http, (r) => r.url === '/api/home/family')).flush(family);
    await draw();
  }

  /** Each person's name, where it leads and how far their box is from the chart's left. */
  const people = (card: Element) =>
    Array.from(card.querySelectorAll<HTMLAnchorElement>('app-kin-box a')).map((a) => ({
      name: textOf(a),
      href: a.getAttribute('href'),
      left: parseFloat(a.closest<HTMLElement>('.family-node')!.style.left),
    }));
  const leftOf = (card: Element, name: string) => people(card).find((person) => person.name === name)!.left;
  const question = () => page().querySelector<HTMLElement>('.family-question');
  const linkOf = (card: Element, text: string) => Array.from(card.querySelectorAll('a')).find((a) => textOf(a) === text)?.getAttribute('href');

  it("shows the reader's own family, or the starting one with the question", async () => {
    await open(own);
    const mine = homeCard(page(), 'Your family');
    expect(people(mine).map((person) => [person.name, person.href])).toEqual([
      ['Clara Whitfield', '/persons/p1'],
      ['John Whitfield', '/persons/p2'],
      ['Amina Diallo', '/persons/p3'],
      ['Moussa Diallo', '/persons/p6'],
    ]);
    expect(leftOf(mine, 'Clara Whitfield')).toBeLessThan(leftOf(mine, 'Amina Diallo'));
    expect(leftOf(mine, 'Amina Diallo')).toBe(leftOf(mine, 'John Whitfield'));
    expect(leftOf(mine, 'Amina Diallo')).toBeLessThan(leftOf(mine, 'Moussa Diallo'));
    expect(mine.querySelector('a[href="/persons/p2"]')!.getAttribute('aria-label')).toBe('Father of Clara Whitfield: John Whitfield, born 1950');
    expect(textOf(mine)).toContain('Born 1950');
    // One line from the reader and one from the mother, and none for what is beyond.
    expect(mine.querySelectorAll('app-family-chart svg path').length).toBe(2);
    expect(mine.querySelectorAll('button').length).toBe(0);
    expect(linkOf(mine, 'Open the tree')).toBe('/persons/p1/tree');
    expect(question()).toBeNull();
  });

  it('dashes the line to a parent through a possible match', async () => {
    const [clara, john, amina, moussa] = own.own!.slots;
    await open({ ...own, own: { ...own.own!, slots: [clara, john, { ...amina, throughMatch: throughMatch('q') }, moussa] } });
    const lines = Array.from(homeCard(page(), 'Your family').querySelectorAll('app-family-chart svg path'));
    expect(lines.map((line) => line.getAttribute('stroke-dasharray'))).toEqual([null, '4 4', null]);
  });

  it('dashes the box of a partner through a possible match', async () => {
    const [couple] = starting.starting!.root.families;
    const other = { ...spouseCouple, coParents: [descendant('m', [], false, 'Mary Ives').person], children: [], throughMatch: throughMatch('q') };
    await open({ ...starting, starting: { rootPersonId: 'h', root: descendant('h', [couple, other], false, 'Henry Venthorpe') } });
    const boxes = Array.from(homeCard(page(), 'The Venthorpe family').querySelectorAll('.kin-box.border-dashed'));
    expect(boxes.map((box) => textOf(box.querySelector('a')!))).toEqual(['Mary Ives']);
  });

  it('draws the starting family from the couple to their grandchildren, under the question until it is closed', async () => {
    await open({ ...starting, asksWho: true });
    const card = homeCard(page(), 'The Venthorpe family');
    expect(people(card).map((person) => person.name)).toEqual(['Henry Venthorpe', 'Edith Pell', 'Walter Venthorpe', 'Rose Venthorpe']);
    expect(leftOf(card, 'Henry Venthorpe')).toBe(leftOf(card, 'Edith Pell'));
    expect(leftOf(card, 'Henry Venthorpe')).toBeLessThan(leftOf(card, 'Walter Venthorpe'));
    expect(leftOf(card, 'Walter Venthorpe')).toBeLessThan(leftOf(card, 'Rose Venthorpe'));
    expect(textOf(card)).toContain('Other parent not recorded');
    expect(card.querySelectorAll('app-family-chart svg path').length).toBe(2);
    expect(linkOf(card, 'Open the tree')).toBe('/persons/h/tree');

    expect(textOf(question()!)).toContain('Are you in this tree?');
    expect(textOf(question()!)).toContain('Say who you are, and this shows your own parents and grandparents.');
    expect(linkOf(question()!, 'Find yourself')).toBe('/preferences?show=matches');
    question()!.querySelector<HTMLButtonElement>('button[aria-label="Close"]')!.click();
    await draw();
    expect(question()).toBeNull();
    const closed = await pendingRequest(http, '/api/preferences/self/close-home-card');
    expect(closed.request.method).toBe('POST');
    closed.flush(null, noContent);
    await draw();
    expect(people(card).length).toBe(4);
    expect(localStorage.getItem('kapwa.self-asked')).toBeNull();
  });

  it('says when the question could not be closed for good', async () => {
    const shown = vi.spyOn(TestBed.inject(Toasts), 'error').mockImplementation(() => undefined);
    await open({ ...starting, asksWho: true });
    question()!.querySelector<HTMLButtonElement>('button[aria-label="Close"]')!.click();
    (await pendingRequest(http, '/api/preferences/self/close-home-card')).flush(null, { status: 500, statusText: 'Server Error' });
    await draw();
    expect(shown).toHaveBeenCalledExactlyOnceWith('Could not close this for good');
    expect(question()).toBeNull();
  });

  it("asks a shared password's reader once in each browser, and sends who the browser says they are", async () => {
    const relative: Partial<SessionUser> = { userId: null, userName: null, sharedPassword: true };
    await open({ ...starting, asksWho: true }, relative);
    question()!.querySelector<HTMLButtonElement>('button[aria-label="Close"]')!.click();
    await draw();
    expect(question()).toBeNull();
    http.expectNone('/api/preferences/self/close-home-card');

    const id = '0191f7a0-0000-7000-8000-000000000001';
    localStorage.setItem('kapwa.self', id);
    await harness.navigateByUrl('/not-a-page');
    const navigation = harness.navigateByUrl('/');
    await answerEmptyCheck(http);
    await navigation;
    await draw();
    const asked = await openRequest(http, (r) => r.url === '/api/home/family');
    expect(asked.request.params.get('personId')).toBe(id);
    asked.flush({ ...starting, asksWho: true });
    await draw();
    expect(cardTitles(page())).toContain('The Venthorpe family');
    expect(question()).toBeNull();
  });

  it('names a family with no surname after the person, for someone with no session too', async () => {
    const navigation = harness.navigateByUrl('/');
    await answerNoSession(http, { publicAccess: true });
    await navigation;
    await answerEmptyCheck(http);
    await draw();
    (await pendingRequest(http, '/api/home/family')).flush({ ...starting, surname: null });
    await draw();
    expect(cardTitles(page())).toContain("Henry Venthorpe's family");
    expect(question()).toBeNull();
  });

  it('is left out while there is no family to show, and says so in Customize', async () => {
    await open({ ...noFamily, asksWho: true });
    expect(cardTitles(page())).not.toContain('Your family');
    expect(question()).toBeNull();

    findButton(page(), 'Customize')!.click();
    await vi.waitFor(async () => {
      await draw();
      expect(findButton(page(), 'Done')).toBeDefined();
    });
    (await pendingRequest(http, '/api/home/family')).flush({ ...noFamily, asksWho: true });
    await draw();
    expect(textOf(homeCard(page(), 'Your family'))).toContain('There is no family to show you here yet.');
    expect(question()).toBeNull();
  });
});
