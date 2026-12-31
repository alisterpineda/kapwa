import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { routes } from '../app.routes';
import { Role, SessionService } from '../core/session.service';
import { clearOverlays, dialogDrawn, findButton, textOf } from '../testing/dialog';
import { pendingRequest } from '../testing/http';
import { personHit } from '../testing/person-picker';
import { answerEmptyCheck, cardTitles, homeCard, onThisDay, surnames } from '../testing/home';

describe('HomePage', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter(routes)],
    });
    http = TestBed.inject(HttpTestingController);
  });

  async function open(role: Role): Promise<RouterTestingHarness> {
    const harness = await RouterTestingHarness.create();
    const navigation = harness.navigateByUrl('/');
    (await pendingRequest(http, '/api/auth/me')).flush({ userId: 'u1', userName: role, role, personId: 'p7', sourceFiles: true, memos: true });
    await navigation;
    (await pendingRequest(http, '/api/preferences/home')).flush({ template: null, widgets: null });
    return harness;
  }

  async function settle(harness: RouterTestingHarness): Promise<HTMLElement> {
    await harness.fixture.whenStable();
    harness.detectChanges();
    return harness.routeNativeElement as HTMLElement;
  }

  const newCitation = (page: HTMLElement) => page.querySelector('a[href="/citations/new"]');

  it("draws the template of the reader's role and keeps the other widgets when one fails", async () => {
    const harness = await open('viewer');
    await answerEmptyCheck(http);
    await settle(harness);
    (await pendingRequest(http, '/api/persons/list/surnames')).flush(surnames(['Réyes', 41], ['de la Cruz', 7]));
    (await pendingRequest(http, '/api/persons?limit=4')).flush({ kind: 'person', truncated: true, results: [personHit('p1', 'Juan Alagon')] });
    const page = await settle(harness);

    expect(textOf(page.querySelector('h1')!)).toBe('Kapwa');
    expect(cardTitles(page)).toEqual(['Your family', 'Someone to meet', onThisDay(), 'How are we related?', 'Surnames', 'Recent people']);
    expect(findButton(page, 'New person')).toBeUndefined();
    expect(newCitation(page)).toBeNull();
    const names = homeCard(page, 'Surnames');
    expect(Array.from(names.querySelectorAll('li')).map(textOf)).toEqual(['Réyes 41', 'de la Cruz 7']);
    expect(Array.from(names.querySelectorAll('li a')).map((a) => a.getAttribute('href'))).toEqual([
      '/persons?surname=R%C3%A9yes',
      '/persons?surname=de%20la%20Cruz',
    ]);
    const people = homeCard(page, 'Recent people');
    expect(people.querySelector('a[href="/persons/p1"]')?.textContent).toContain('Juan Alagon');
    expect(textOf(people.querySelector('a[href="/persons"]')!)).toBe('All');
  });

  it('says in the card alone that a widget could not be loaded', async () => {
    const harness = await open('viewer');
    await answerEmptyCheck(http);
    await settle(harness);
    (await pendingRequest(http, '/api/persons/list/surnames')).flush(null, { status: 500, statusText: 'Server Error' });
    (await pendingRequest(http, '/api/persons?limit=4')).flush({ kind: 'person', truncated: false, results: [personHit('p1', 'Juan Alagon')] });
    const page = await settle(harness);

    expect(page.querySelectorAll('[role="alert"]').length).toBe(1);
    expect(homeCard(page, 'Recent people').textContent).toContain('Juan Alagon');
    findButton(homeCard(page, 'Surnames'), 'Try again')!.click();
    (await pendingRequest(http, '/api/persons/list/surnames')).flush(surnames(['Reyes', 3]));
    await settle(harness);
    expect(textOf(homeCard(page, 'Surnames').querySelector('li')!)).toBe('Reyes 3');
    expect(page.querySelector('[role="alert"]')).toBeNull();
  });

  it('offers whoever can edit a new person and a new citation', async () => {
    const harness = await open('editor');
    await answerEmptyCheck(http);
    const page = await settle(harness);

    expect(newCitation(page)).not.toBeNull();
    expect(cardTitles(page)).toEqual(['Continue', 'Loose ends', 'Latest changes', 'Open memos', 'Pinned', onThisDay()]);
    findButton(page, 'New person')!.click();
    await dialogDrawn('app-new-person-dialog');
    clearOverlays();
  });

  it('says how to start when the tree is empty', async () => {
    const harness = await open('editor');
    await answerEmptyCheck(http, { empty: true });
    const page = await settle(harness);

    const start = page.querySelector('.start-here')!;
    expect(start.textContent).toContain('Nothing here yet');
    expect(start.textContent).toContain(
      'Start with a citation, such as a baptism or a marriage in a register, and add the people it names.',
    );
    expect(Array.from(page.querySelectorAll('a')).map((a) => a.getAttribute('href'))).toEqual(['/citations/new']);
    expect(findButton(start, 'New person')).toBeDefined();
    expect(cardTitles(page)).toEqual([]);

    TestBed.inject(SessionService).user.set({ userId: 'u1', userName: 'viewer', role: 'viewer', personId: 'p7' });
    await settle(harness);
    expect(start.textContent).toContain('Nothing has been added to the tree yet.');
    expect(newCitation(page)).toBeNull();
  });

  it('asks again whether the tree is empty when Try again is pressed after a failure', async () => {
    const harness = await open('viewer');
    (await pendingRequest(http, '/api/persons?limit=1')).flush(null, { status: 500, statusText: 'Server Error' });
    const page = await settle(harness);
    // The citations request of the failed load is dropped with it.
    http.match('/api/citations?limit=1');
    expect(textOf(page.querySelector('h1')!)).toBe('Kapwa');
    expect(cardTitles(page)).toEqual([]);

    findButton(page, 'Try again')!.click();
    await answerEmptyCheck(http);
    await settle(harness);
    expect(page.querySelector('[role="alert"]')).toBeNull();
    expect(cardTitles(page)).toEqual(['Your family', 'Someone to meet', onThisDay(), 'How are we related?', 'Surnames', 'Recent people']);
  });
});
