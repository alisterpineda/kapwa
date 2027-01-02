import '../testing/layout';
import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter, Router } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { expect, vi } from 'vitest';
import { routes } from '../app.routes';
import { RelatedPersonView, SearchHit, SelfSuggestionView } from '../core/models';
import { SessionService } from '../core/session.service';
import { findButton, noContent } from '../testing/dialog';
import { pendingRequest } from '../testing/http';
import { choosePersonOption, personBox, personHit, personOptions, pickPerson, searchPeople } from '../testing/person-picker';
import { answerNoSession } from '../testing/session';

const nora: RelatedPersonView = {
  personId: 'p1',
  sex: 'female',
  untrusted: { nameAsWritten: 'Nora Ellis' },
  life: { birth: { sortDate: '1950-01-01', year: 1950 } as never, death: null },
};

describe('PreferencesPage', () => {
  let http: HttpTestingController;
  let harness: RouterTestingHarness;
  let root: HTMLElement;

  afterEach(() => localStorage.clear());

  beforeEach(async () => {
    localStorage.clear();
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter(routes),
      ],
    });
    http = TestBed.inject(HttpTestingController);
    harness = await RouterTestingHarness.create();
  });

  async function draw(): Promise<void> {
    await harness.fixture.whenStable();
    harness.detectChanges();
  }

  /** Opens the page at `url` as a viewer who has chosen `person` and is suggested the people in `suggestion`. */
  async function open(person: RelatedPersonView | null, suggestion: SelfSuggestionView | null = null, url = '/preferences'): Promise<void> {
    const navigation = harness.navigateByUrl(url);
    (await pendingRequest(http, '/api/auth/me')).flush({ userId: 'u1', userName: 'viewer', role: 'viewer', personId: person?.personId ?? null });
    (await pendingRequest(http, '/api/preferences')).flush({ self: { person, suggestion } });
    await navigation;
    await draw();
    root = harness.routeNativeElement as HTMLElement;
  }

  const textOf = (element: Element) => element.textContent!.replace(/\s+/g, ' ').trim();
  const save = () => findButton(root, 'Save')!;
  const picker = () => root.querySelector('app-person-picker');
  const chosenLink = () => root.querySelector<HTMLAnchorElement>('a[href^="/persons/"]');

  async function press(text: string): Promise<void> {
    findButton(root, text)!.click();
    await draw();
  }

  const born = (year: number): Partial<SearchHit> => ({
    life: { birth: { sortDate: `${year}-01-01`, year } as never, death: null },
  });
  const title = () => root.querySelector('h3')?.textContent?.trim() ?? null;
  const boxLabel = () => textOf(root.querySelector('app-person-picker label')!);
  const meButtons = () => Array.from(root.querySelectorAll('button')).filter((b) => textOf(b) === 'This is me');
  /** Each suggested row: where its name leads, then the name, then the line beneath. */
  const rows = () =>
    Array.from(root.querySelectorAll('app-self-suggestion li')).map((row) => [
      row.querySelector('a')!.getAttribute('href'),
      ...Array.from(row.querySelectorAll('a, a ~ div')).map(textOf),
    ]);

  async function pick(id: string, name: string, more: Partial<SearchHit> = {}): Promise<void> {
    await pickPerson(http, root, name, personHit(id, name, more));
    await draw();
  }

  async function put(): Promise<unknown> {
    save().click();
    const request = await pendingRequest(http, '/api/preferences/self');
    expect(request.request.method).toBe('PUT');
    request.flush(null, noContent);
    await draw();
    return request.request.body;
  }

  it('saves who the user is and tells the session', async () => {
    await open(null);
    expect(root.querySelector('h1')?.textContent).toBe('Preferences');
    expect(root.querySelector('h2')?.textContent?.trim()).toBe('Who you are');
    expect(save().disabled).toBe(true);
    expect(personBox(root)!.placeholder).toBe('Search people by name');

    await searchPeople(http, root, 'Mabel Whitlock', [personHit('p2', 'Mabel Whitlock')]);
    expect(personOptions(root)).toEqual(['Mabel Whitlock']);
    await choosePersonOption(root, 'Mabel Whitlock');
    await draw();
    expect(picker()).toBeNull();
    expect(chosenLink()!.getAttribute('href')).toBe('/persons/p2');
    expect(textOf(chosenLink()!)).toBe('Mabel Whitlock');
    expect(root.textContent).toContain('Unsaved changes');

    expect(await put()).toEqual({ personId: 'p2' });
    expect(root.textContent).toContain('Saved');
    expect(root.textContent).not.toContain('Unsaved changes');
    expect(save().disabled).toBe(true);
    expect(TestBed.inject(SessionService).user()!.personId).toBe('p2');
    expect(localStorage.getItem('kapwa.self')).toBeNull();
  });

  it('says who is told of the choice', async () => {
    await open(null);
    expect(textOf(root)).toContain('Only you, the admins and the agents signed in as you are told, and an admin can change it.');
    expect(root.textContent).not.toContain('kept in this browser only');

    await harness.navigateByUrl('/waiting');
    TestBed.inject(SessionService).forget();
    const navigation = harness.navigateByUrl('/preferences');
    (await pendingRequest(http, '/api/auth/me')).flush({ userId: null, userName: null, role: 'viewer', sharedPassword: true, personId: null });
    (await pendingRequest(http, '/api/preferences')).flush({ self: { person: null } });
    await navigation;
    await draw();
    root = harness.routeNativeElement as HTMLElement;
    expect(root.textContent).toContain('This is kept in this browser only.');
    expect(root.textContent).not.toContain('admin');
  });

  it('names the person picked with their years, before and after saving', async () => {
    await open(null);
    await pick('p2', 'Mabel Whitlock', { life: { birth: { sortDate: '1961-01-01', year: 1961 } as never, death: null } });
    expect(textOf(root)).toContain('b. 1961');

    await put();
    expect(textOf(chosenLink()!)).toBe('Mabel Whitlock');
    expect(textOf(root)).toContain('b. 1961');
  });

  it('suggests the one person the user may be and waits for Save', async () => {
    await open(null, { total: 1, people: [personHit('p2', 'Mabel Whitlock', born(1961))] });
    expect(title()).toBe('Is this you?');
    expect(rows()).toEqual([['/persons/p2', 'Mabel Whitlock', 'born 1961']]);
    expect(boxLabel()).toBe('Or find yourself');
    expect(meButtons()[0].getAttribute('aria-label')).toBe('This is me: Mabel Whitlock, born 1961');

    meButtons()[0].click();
    await draw();
    http.expectNone('/api/preferences/self');
    expect(picker()).toBeNull();
    expect(title()).toBeNull();
    expect(textOf(chosenLink()!)).toBe('Mabel Whitlock');
    expect(textOf(root)).toContain('b. 1961');
    expect(root.textContent).toContain('Unsaved changes');

    expect(await put()).toEqual({ personId: 'p2' });
  });

  it('lists two or three people the user may be', async () => {
    await open(null, {
      total: 2,
      people: [personHit('p2', 'Mabel Whitlock', born(1961)), personHit('p3', 'Mabel Whitlock', born(1990))],
    });
    expect(title()).toBe('Are you one of these people?');
    expect(rows()).toEqual([
      ['/persons/p2', 'Mabel Whitlock', 'born 1961'],
      ['/persons/p3', 'Mabel Whitlock', 'born 1990'],
    ]);
    expect(meButtons().length).toBe(2);
    expect(findButton(root, 'Show them')).toBeUndefined();
    expect(root.textContent).not.toContain('Showing');
  });

  it.each(['/preferences', '/preferences?show=matches'])('lists more people only when asked, at %s', async (url) => {
    const people = Array.from({ length: 20 }, (_, i) => personHit(`p${i}`, 'Mabel Whitlock'));
    await open(null, { total: 25, people }, url);
    expect(title()).toBe('25 people in the tree could be you');
    expect(boxLabel()).toBe('Or find yourself');
    if (url === '/preferences') {
      expect(meButtons().length).toBe(0);
      expect(root.textContent).not.toContain('Showing');
      await press('Show them');
    }
    expect(meButtons().length).toBe(20);
    expect(findButton(root, 'Show them')).toBeUndefined();
    expect(textOf(root)).toContain('Showing 20 of 25. Use the search box to find the others.');
  });

  it('suggests the others when choosing someone else', async () => {
    await open(nora, { total: 2, people: [personHit('p1', 'Nora Ellis'), personHit('p3', 'Mabel Whitlock')] });
    expect(title()).toBeNull();

    await press('Choose someone else');
    expect(title()).toBe('Is this you?');
    expect(rows()).toEqual([['/persons/p3', 'Mabel Whitlock']]);

    await press('Discard');
    await press('Clear');
    expect(title()).toBe('Are you one of these people?');
    expect(rows().map(([href]) => href)).toEqual(['/persons/p1', '/persons/p3']);
  });

  it('suggests nobody else when the saved person is the only match', async () => {
    await open(nora, { total: 1, people: [personHit('p1', 'Nora Ellis')] });
    await press('Choose someone else');
    expect(title()).toBeNull();
    expect(rows()).toEqual([]);
    expect(boxLabel()).toBe('Find yourself');
  });

  it('keeps the choice in the browser for someone signed in with a shared password', async () => {
    const id = '0199f3a2-7c41-7d0a-9b1e-2f6c8a4d5e10';
    const session = TestBed.inject(SessionService);
    const reader = { userId: null, userName: null, role: 'viewer', sharedPassword: true };

    /** Opens the page again after the session has been doubted, expecting `query` on both requests. */
    async function reopen(query: string, person: RelatedPersonView | null): Promise<void> {
      await harness.navigateByUrl('/waiting');
      session.forget();
      const navigation = harness.navigateByUrl('/preferences');
      (await pendingRequest(http, `/api/auth/me${query}`)).flush({ ...reader, personId: person?.personId ?? null });
      (await pendingRequest(http, `/api/preferences${query}`)).flush({ self: { person } });
      await navigation;
      await draw();
      root = harness.routeNativeElement as HTMLElement;
    }

    async function saveInBrowser(): Promise<void> {
      save().click();
      await draw();
      http.expectNone('/api/preferences/self');
      expect(root.textContent).toContain('Saved');
      expect(root.textContent).not.toContain('Unsaved changes');
      expect(save().disabled).toBe(true);
    }

    // A value that is no person's ID is not sent.
    localStorage.setItem('kapwa.self', 'nonsense');
    await reopen('', null);
    expect(root.textContent).toContain('This is kept in this browser only.');
    expect(root.textContent).not.toContain('agents');

    await pick(id, 'Mabel Whitlock');
    await saveInBrowser();
    expect(session.user()!.personId).toBe(id);

    await reopen(`?personId=${id}`, { ...nora, personId: id });
    expect(textOf(chosenLink()!)).toBe('Nora Ellis');

    await press('Clear');
    await saveInBrowser();
    expect(session.user()!.personId).toBeNull();

    await reopen('', null);
    expect(picker()).not.toBeNull();
  });

  it('does not show a choice as saved when the browser will not keep it', async () => {
    const refused = vi.spyOn(Storage.prototype, 'setItem').mockImplementation(() => {
      throw new DOMException('Storage is turned off.', 'SecurityError');
    });
    try {
      const navigation = harness.navigateByUrl('/preferences');
      (await pendingRequest(http, '/api/auth/me')).flush({ userId: null, userName: null, role: 'guest', sharedPassword: true, personId: null });
      (await pendingRequest(http, '/api/preferences')).flush({ self: { person: null } });
      await navigation;
      await draw();
      root = harness.routeNativeElement as HTMLElement;

      await pick('0199f3a2-7c41-7d0a-9b1e-2f6c8a4d5e10', 'Mabel Whitlock');
      save().click();
      await draw();
      expect(root.querySelector('[hlmAlert]')?.textContent).toContain('This browser did not keep your choice.');
      expect(root.textContent).toContain('Unsaved changes');
      expect(root.textContent).not.toContain('Saved');
      expect(TestBed.inject(SessionService).user()!.personId).toBeNull();
      http.expectNone('/api/preferences/self');
    } finally {
      refused.mockRestore();
    }
  });

  it('clears the choice', async () => {
    await open(nora);
    expect(textOf(chosenLink()!)).toBe('Nora Ellis');
    expect(root.textContent).toContain('b. 1950');

    await press('Clear');
    expect(picker()).not.toBeNull();
    expect(root.textContent).toContain('Unsaved changes');

    expect(await put()).toEqual({ personId: null });
    expect(picker()).not.toBeNull();
    expect(findButton(root, 'Discard')).toBeUndefined();
    expect(TestBed.inject(SessionService).user()!.personId).toBeNull();
  });

  it('keeps the saved person on Discard', async () => {
    await open(nora);
    await press('Choose someone else');
    await pick('p2', 'Mabel Whitlock');
    expect(textOf(chosenLink()!)).toBe('Mabel Whitlock');
    expect(root.textContent).not.toContain('b. 1950');

    await press('Discard');
    expect(textOf(chosenLink()!)).toBe('Nora Ellis');
    expect(findButton(root, 'Discard')).toBeUndefined();

    await press('Choose someone else');
    expect(picker()).not.toBeNull();
    expect(save().disabled).toBe(true);
    expect(root.textContent).not.toContain('Unsaved changes');

    await press('Discard');
    expect(picker()).toBeNull();
    expect(textOf(chosenLink()!)).toBe('Nora Ellis');
    http.expectNone('/api/preferences/self');
  });

  it('drops a pick not yet saved on Choose someone else', async () => {
    await open(nora);
    await press('Choose someone else');
    await pick('p2', 'Mabel Whitlock');

    await press('Choose someone else');
    expect(picker()).not.toBeNull();
    expect(save().disabled).toBe(true);
    expect(root.textContent).not.toContain('Unsaved changes');
  });

  it('shows why a save was refused and keeps the pick', async () => {
    await open(null);
    await pick('p2', 'Mabel Whitlock');
    save().click();
    (await pendingRequest(http, '/api/preferences/self')).flush(
      { code: 'record_not_found', message: 'The person does not exist.' },
      { status: 404, statusText: 'Not Found' },
    );
    await draw();
    expect(root.querySelector('[hlmAlert]')?.textContent).toContain('The person does not exist.');
    expect(textOf(chosenLink()!)).toBe('Mabel Whitlock');
    expect(TestBed.inject(SessionService).user()!.personId).toBeNull();
  });

  it('keeps what the user changed while a save was being sent', async () => {
    await open(nora);
    await press('Choose someone else');
    await pick('p2', 'Mabel Whitlock');
    save().click();
    const cleared = await pendingRequest(http, '/api/preferences/self');
    await press('Clear');
    cleared.flush(null, noContent);
    await draw();
    expect(picker()).not.toBeNull();
    expect(root.textContent).toContain('Unsaved changes');
    expect(await put()).toEqual({ personId: null });

    await pick('p2', 'Mabel Whitlock');
    save().click();
    const searching = await pendingRequest(http, '/api/preferences/self');
    await press('Choose someone else');
    searching.flush(null, noContent);
    await draw();
    expect(picker()).not.toBeNull();
    expect(root.textContent).not.toContain('Unsaved changes');
    await press('Discard');
    expect(textOf(chosenLink()!)).toBe('Mabel Whitlock');
  });

  it('shows the person saved after Discard was pressed while the save was being sent', async () => {
    await open(nora);
    await press('Choose someone else');
    await pick('p2', 'Mabel Whitlock');
    save().click();
    const saving = await pendingRequest(http, '/api/preferences/self');
    await press('Discard');
    saving.flush(null, noContent);
    await draw();
    expect(textOf(chosenLink()!)).toBe('Mabel Whitlock');
    expect(root.textContent).toContain('Saved');
    expect(root.textContent).not.toContain('Unsaved changes');
  });

  it('keeps a Clear made while the first choice was being sent', async () => {
    await open(null);
    await pick('p2', 'Mabel Whitlock');
    save().click();
    const saving = await pendingRequest(http, '/api/preferences/self');
    await press('Clear');
    saving.flush(null, noContent);
    await draw();
    expect(picker()).not.toBeNull();
    expect(root.textContent).toContain('Unsaved changes');
  });

  it.each(['Choose someone else', 'Clear'])('takes the refusal of one person off the card on %s', async (button) => {
    await open(null);
    await pick('p2', 'Mabel Whitlock');
    save().click();
    (await pendingRequest(http, '/api/preferences/self')).flush(
      { code: 'record_not_found', message: 'The person does not exist.' },
      { status: 404, statusText: 'Not Found' },
    );
    await draw();
    expect(root.querySelector('[hlmAlert]')).not.toBeNull();

    await press(button);
    expect(root.querySelector('[hlmAlert]')).toBeNull();
  });

  it('sends someone with no session to sign in', async () => {
    const navigation = harness.navigateByUrl('/preferences');
    // The page asks who the user is, and then the sign-in page does.
    for (let check = 0; check < 2; check++) {
      await answerNoSession(http, { publicAccess: true, sourceFiles: true, memos: true });
    }
    await navigation;
    expect(TestBed.inject(Router).url).toBe('/sign-in?returnUrl=%2Fpreferences');
    http.expectNone('/api/preferences');
  });
});
