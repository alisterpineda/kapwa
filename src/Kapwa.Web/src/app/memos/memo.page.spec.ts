import { TestBed } from '@angular/core/testing';
import { ApplicationRef } from '@angular/core';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Router, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { routes } from '../app.routes';
import { dateFormsMessage } from '../core/dates';
import { RelatedPersonView, MemoCitationView, MemoView } from '../core/models';
import { clearOverlays, confirmDialog, dialogDrawn, findButton, hostConfirmations, menuItem, noContent, typeInto } from '../testing/dialog';
import { loadOnTryAgain } from '../testing/failed-load';
import { pendingRequest } from '../testing/http';
import { answerRecordIssues, expectRecordIssues, issueView, namingPeople } from '../testing/issue';
import { openMemo, memo } from '../testing/memo';
import { expectKeptRecordPage } from '../testing/kept-records';
import { missingRecordNotice } from '../testing/missing-record';

const url = '/api/memos/n1';

function person(personId: string, nameAsWritten: string | null): RelatedPersonView {
  return { personId, sex: 'female', untrusted: { nameAsWritten } };
}

function citation(number: number, citationId: string): MemoCitationView {
  return {
    linkId: `l-${citationId}`,
    number,
    citationId,
    sourceId: 's1',
    recordDate: null,
    untrusted: { sourceTitle: `Register ${citationId}`, locator: 'f. 2' },
  };
}

describe('MemoPage', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter(routes)],
    });
    hostConfirmations();
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => clearOverlays());

  const open = (body: MemoView | null, role = 'editor') => openMemo(http, body, role);

  it('shows the issues of the record', async () => {
    const el = await open(memo());
    const issue = issueView('a', { ...namingPeople(['Ana Cruz'], { type: 'memo', id: 'n1' }), kind: 'memo_about_living' });
    const request = await answerRecordIssues(http, [issue]);
    await TestBed.inject(ApplicationRef).whenStable();

    expectRecordIssues(request, { type: 'memo', id: 'n1' }, el.querySelector('header + app-issue-notice'), 'Links to a living person: Ana Cruz');
  });

  it('says it was opened, and offers a pin before its other buttons', async () => {
    const el = await open(memo());
    expectKeptRecordPage(http, el, { type: 'memo', id: 'n1' }, 'When was Ana born?');
  });

  it('links each marker to the citation with its number and leaves other brackets as text', async () => {
    const text = 'Baptised in 1891 [1], not 1890 [3]. See [2] and [torn].';
    const el = await open(memo({ citations: [citation(3, 'c3'), citation(1, 'c1')], untrusted: { title: 'Ana', text } }));
    const body = el.querySelector('app-memo-text')!;
    expect(body.textContent!.trim()).toBe(text);
    const markers = Array.from(body.querySelectorAll('a'));
    expect(markers.map((a) => [a.textContent, a.getAttribute('href'), a.getAttribute('aria-label')])).toEqual([
      ['[1]', '/citations/c1', 'Register c1, f. 2'],
      ['[3]', '/citations/c3', 'Register c3, f. 2'],
    ]);
    const rows = Array.from(el.querySelectorAll('.cited li'));
    expect(rows.map((li) => [li.querySelector('.number')!.textContent!.trim(), li.querySelector('a')!.getAttribute('href')])).toEqual([
      ['[1]', '/citations/c1'],
      ['[3]', '/citations/c3'],
    ]);
  });

  it('loads the memo when Try again is pressed after a failure', async () => {
    const created = RouterTestingHarness.create('/memos/n1');
    await vi.waitFor(() => http.expectOne('/api/auth/me').flush({ userId: 'u1', userName: 'owner', role: 'editor' }));
    const harness = await created;
    const el = await loadOnTryAgain(harness, http, url, memo());
    expect(el.querySelector('h1')?.textContent).toContain(memo().untrusted.title);
  });

  it('says when the memo does not exist', async () => {
    const el = await open(null);
    expect(missingRecordNotice(el)).toEqual({
      heading: 'No such memo',
      words: 'It may have been deleted.',
      link: ['See all memos', '/memos'],
    });
  });

  it("shows a memo's title, state, date and a link to everything it links to", async () => {
    const el = await open(
      memo({
        state: 'open',
        date: '1891-05-14',
        people: [{ linkId: 'l1', person: person('p1', 'Ana Cruz') }],
        facts: [
          { linkId: 'l2', factId: 'f1', type: 'birth', date: null, participants: [person('p2', 'Juan Cruz')], untrusted: { value: null } },
        ],
        relationships: [
          { linkId: 'l3', relationshipId: 'r1', relationshipType: 'birth', status: null, parent: person('p2', 'Juan Cruz'), child: person('p1', 'Ana Cruz') },
        ],
        citations: [citation(1, 'c1')],
        sources: [{ linkId: 'l4', sourceId: 's1', untrusted: { title: 'Loay baptisms' } }],
        repositories: [{ linkId: 'l5', repositoryId: 'a1', untrusted: { name: 'Archivo de Bohol' } }],
        memos: [{ linkId: 'l6', memoId: 'n2', state: 'closed', date: null, untrusted: { title: 'Searched the burials' } }],
      }),
    );
    expect(el.querySelector('h1')!.textContent).toContain('When was Ana born?');
    expect(el.querySelector('header [hlmBadge]')!.textContent!.trim()).toBe('Open');
    expect(el.querySelector('header')!.textContent).toContain('14 May 1891');
    const hrefs = (selector: string) => Array.from(el.querySelectorAll(`${selector} li a`)).map((a) => a.getAttribute('href'));
    expect(hrefs('.people')).toEqual(['/persons/p1']);
    expect(hrefs('.facts')).toEqual(['/persons/p2#fact-f1', '/persons/p1#relationship-r1']);
    expect(hrefs('.cited')).toEqual(['/citations/c1']);
    expect(hrefs('.sources')).toEqual(['/sources/s1']);
    expect(hrefs('.repositories')).toEqual(['/repositories/a1']);
    expect(hrefs('.related')).toEqual(['/memos/n2']);
  });

  it('shows a Private badge on a private memo', async () => {
    const el = await open(memo({ isPrivate: true }));
    expect(el.querySelector('header [hlmBadge]')!.textContent!.trim()).toBe('Private');
  });

  it('draws no badge, date or empty section, and no link for a fact with nobody on it', async () => {
    const el = await open(memo({ facts: [{ linkId: 'l1', factId: 'f1', type: 'birth', date: null, participants: [], untrusted: { value: null } }] }));
    expect(el.querySelector('header [hlmBadge]')).toBeNull();
    expect(el.querySelector('.cited, .people, .sources, .repositories, .related')).toBeNull();
    expect(el.querySelector('.facts li')!.textContent).toContain('Birth');
    expect(el.querySelector('.facts a')).toBeNull();
  });

  it('edits and deletes a memo', async () => {
    const stored = memo({
      state: 'open',
      date: '1891-05-14',
      citations: [citation(3, 'c3'), citation(2, 'c2')],
      untrusted: { title: 'When was Ana born?', text: 'Baptised in 1891 [2].' },
    });
    const el = await open(stored);
    const box = <T extends Element>(selector: string) => document.body.querySelector<T & HTMLElement>(`app-memo-dialog ${selector}`)!;
    const save = () => box<HTMLButtonElement>('button[type="submit"]').click();
    const choose = (value: string) => {
      const select = box<HTMLSelectElement>('select');
      select.value = value;
      select.dispatchEvent(new Event('change'));
    };

    findButton(el, 'Edit')!.click();
    await dialogDrawn('app-memo-dialog');
    expect(box('h2').textContent!.trim()).toBe('Edit memo');
    expect(box<HTMLInputElement>('#memo-title').value).toBe('When was Ana born?');
    expect(box<HTMLSelectElement>('select').value).toBe('open');
    expect(box<HTMLTextAreaElement>('textarea').value).toBe('Baptised in 1891 [2].');
    expect(Array.from(box('.citations').querySelectorAll('li'), (li) => li.textContent!.replace(/\s+/g, ' ').trim())).toEqual([
      '[2] Register c2, f. 2',
      '[3] Register c3, f. 2',
    ]);
    expect(box('form').textContent).toContain('Type [2] to point to citation 2.');

    typeInto('#memo-title', '  ');
    save();
    TestBed.tick();
    http.expectNone(url);
    expect(box('hlm-field-error').textContent).toContain('Enter a title.');

    typeInto('#memo-title', 'When was Ana baptised?');
    typeInto('#memo-date', 'soon');
    save();
    TestBed.tick();
    http.expectNone(url);
    expect(box('[role="alert"][hlmAlert]').textContent).toContain(dateFormsMessage);

    typeInto('#memo-date', '1892');
    save();
    const put = http.expectOne(url);
    expect(put.request.method).toBe('PUT');
    expect(put.request.body).toEqual({ title: 'When was Ana baptised?', text: 'Baptised in 1891 [2].', date: '1892', state: 'open' });
    put.flush(null, noContent);
    (await pendingRequest(http, url)).flush({ ...stored, untrusted: { title: 'When was Ana baptised?', text: null } });
    await vi.waitFor(() => {
      TestBed.tick();
      expect(el.querySelector('h1')!.textContent).toContain('When was Ana baptised?');
      expect(document.body.querySelector('app-memo-dialog')).toBeNull();
    });

    findButton(el, 'Edit')!.click();
    await dialogDrawn('app-memo-dialog');
    choose('');
    typeInto('#memo-date', '');
    save();
    const cleared = http.expectOne(url);
    expect(cleared.request.body).toEqual({ title: 'When was Ana baptised?', text: null, date: null, state: null });
    cleared.flush(null, noContent);
    (await pendingRequest(http, url)).flush(stored);
    await vi.waitFor(() => {
      TestBed.tick();
      expect(document.body.querySelector('app-memo-dialog')).toBeNull();
    });

    menuItem(el, 'Delete memo')!.click();
    await dialogDrawn(confirmDialog);
    const confirmation = document.body.querySelector<HTMLElement>(confirmDialog)!;
    expect(confirmation.textContent).toContain('What it links to stays.');
    findButton(confirmation, 'Delete')!.click();
    const request = await pendingRequest(http, url);
    expect(request.request.method).toBe('DELETE');
    request.flush(null, noContent);
    await vi.waitFor(() => expect(TestBed.inject(Router).url).toBe('/memos'));
    (await pendingRequest(http, '/api/memos/list?pageSize=50')).flush({ results: [], total: 0, page: 1, pageSize: 50 });
    // The list page must render once before the test ends: torn down before its first render, its list has no inputs yet.
    await vi.waitFor(() => expect(document.body.textContent).toContain('No memos yet.'));
  });

  it('says whether a memo is private only when the switch was turned', async () => {
    const stored = memo({ isPrivate: true });
    const el = await open(stored);
    const box = <T extends Element>(selector: string) => document.body.querySelector<T & HTMLElement>(`app-memo-dialog ${selector}`)!;
    const privacy = () => box<HTMLButtonElement>('button[role="switch"]');
    const save = () => box<HTMLButtonElement>('button[type="submit"]').click();
    findButton(el, 'Edit')!.click();
    await dialogDrawn('app-memo-dialog');
    expect(privacy().getAttribute('aria-checked')).toBe('true');
    expect(box('form').textContent).toContain('Only viewers, editors and admins see it.');
    typeInto('#memo-title', 'When was Ana baptised?');
    save();
    const kept = http.expectOne(url);
    expect(kept.request.body).not.toHaveProperty('isPrivate');
    kept.flush(null, noContent);
    (await pendingRequest(http, url)).flush(stored);
    await vi.waitFor(() => {
      TestBed.tick();
      expect(document.body.querySelector('app-memo-dialog')).toBeNull();
    });

    findButton(el, 'Edit')!.click();
    await dialogDrawn('app-memo-dialog');
    privacy().click();
    TestBed.tick();
    save();
    const off = http.expectOne(url);
    expect(off.request.body.isPrivate).toBe(false);
    off.flush(null, noContent);
    (await pendingRequest(http, url)).flush(memo());
  });

  it('asks to delete the memo by its present title after a rename', async () => {
    const el = await open(memo());
    const trigger = el.querySelector<HTMLButtonElement>('header button.row-menu')!;
    trigger.click();
    TestBed.tick();
    trigger.click();
    TestBed.tick();

    findButton(el, 'Edit')!.click();
    await dialogDrawn('app-memo-dialog');
    typeInto('#memo-title', 'When was Ana baptised?');
    document.body.querySelector<HTMLButtonElement>('app-memo-dialog button[type="submit"]')!.click();
    http.expectOne(url).flush(null, noContent);
    (await pendingRequest(http, url)).flush(memo({ untrusted: { title: 'When was Ana baptised?', text: null } }));
    await vi.waitFor(() => {
      TestBed.tick();
      expect(el.querySelector('h1')!.textContent).toContain('When was Ana baptised?');
      expect(document.body.querySelector('app-memo-dialog')).toBeNull();
    });

    menuItem(el, 'Delete memo')!.click();
    await dialogDrawn(confirmDialog);
    expect(document.body.querySelector(confirmDialog)!.textContent).toContain('Delete When was Ana baptised?? What it links to stays.');
  });

  it('words a dated state on the memo as the person page does', async () => {
    const date = { normalized: '1891', sortDate: '1891-01-01', qualifier: 'exact', calendar: 'gregorian' };
    const el = await open(
      memo({ facts: [{ linkId: 'l1', factId: 'f1', type: 'occupation', date, participants: [person('p1', 'Ana Cruz')], untrusted: { value: 'farmer' } }] }),
    );
    expect(el.querySelector('.facts li a')!.textContent!.trim()).toBe('Occupation: farmer, as of 1891');
  });

  it('words a military service on the memo as the person page does', async () => {
    const date = { normalized: 'bet 1 Nov 1943 and 15 Jan 1945', sortDate: '1943-11-01', qualifier: 'between', calendar: 'gregorian' };
    const untrusted = { value: null, militaryForce: 'Luzon Guerrilla Army Forces', unit: 'Squadron 203', rank: 'Private' };
    const el = await open(
      memo({ facts: [{ linkId: 'l1', factId: 'f1', type: 'military_service', date, participants: [person('p1', 'Ana Cruz')], untrusted }] }),
    );
    expect(el.querySelector('.facts li a')!.textContent!.trim()).toBe(
      'Military service: Private, Squadron 203, Luzon Guerrilla Army Forces, as of between 1 November 1943 and 15 January 1945',
    );
  });

  it('offers a viewer no way to edit or delete a memo', async () => {
    const el = await open(memo(), 'viewer');
    expect(el.querySelector('h1')).not.toBeNull();
    expect(findButton(el, 'Edit')).toBeUndefined();
    expect(el.querySelector('button.row-menu')).toBeNull();
  });
});
