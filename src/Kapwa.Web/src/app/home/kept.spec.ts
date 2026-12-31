import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture } from '@angular/core/testing';
import { Type } from '@angular/core';
import { provideRouter } from '@angular/router';
import { vi } from 'vitest';
import { DateView, NamedRecordView, OpenedRecordView } from '../core/models';
import { SessionService } from '../core/session.service';
import { Toasts } from '../core/toasts';
import { clearOverlays, findButton, noContent, textOf } from '../testing/dialog';
import { cardTitles } from '../testing/home';
import { openRequest } from '../testing/http';
import { answerPins, namedRecord } from '../testing/kept-records';
import { signInAs } from '../testing/session';
import { ContinueWidget } from './continue';
import { PinnedWidget } from './pinned';
import { isOffered } from './widgets';

const year = (value: string): DateView => ({ normalized: value, sortDate: `${value}-01-01`, qualifier: 'exact', calendar: 'gregorian' });

const records: NamedRecordView[] = [
  namedRecord('person', 'p1', 'Henry Venthorpe', { life: { birth: year('1871'), death: year('1949') } }),
  namedRecord('citation', 'c1', 'Census of Calderwick', { untrusted: { title: 'Census of Calderwick', locator: 'folio 12' } }),
  namedRecord('memo', 'n1', 'Who was Ed?', { state: 'open' }),
  namedRecord('person', 'p2', null),
  namedRecord('place', 'pl1', 'Ashmere'),
  namedRecord('source', 's1', 'Harbour register'),
];

describe('the widgets of what the reader keeps', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])] });
    http = TestBed.inject(HttpTestingController);
    signInAs('guest');
  });

  afterEach(() => {
    vi.restoreAllMocks();
    clearOverlays();
  });

  async function settle(fixture: ComponentFixture<unknown>): Promise<HTMLElement> {
    await fixture.whenStable();
    fixture.detectChanges();
    return fixture.nativeElement as HTMLElement;
  }

  async function drawContinue(opened: OpenedRecordView[]): Promise<HTMLElement> {
    const fixture = TestBed.createComponent(ContinueWidget);
    fixture.detectChanges();
    (await openRequest(http, '/api/preferences/recent')).flush({ records: opened });
    return settle(fixture);
  }

  async function drawPinned(pinned: NamedRecordView[]): Promise<{ fixture: ComponentFixture<unknown>; el: HTMLElement }> {
    const fixture = TestBed.createComponent(PinnedWidget as Type<unknown>);
    document.body.append(fixture.nativeElement);
    fixture.detectChanges();
    await answerPins(http, pinned);
    return { fixture, el: await settle(fixture) };
  }

  const links = (el: HTMLElement) => Array.from(el.querySelectorAll('li a')).map((a) => [textOf(a), a.getAttribute('href')]);
  const lines = (el: HTMLElement) => Array.from(el.querySelectorAll('li [hlmItemDescription]')).map(textOf);

  it('leads back to what was opened and pinned', async () => {
    const opened = records.map((record, at) => ({ ...record, openedAt: new Date(Date.now() - (at * 60 + 5) * 60_000).toISOString() }));
    const recent = await drawContinue(opened);
    expect(cardTitles(recent)).toEqual(['Continue']);
    expect(links(recent)).toEqual([
      ['Henry Venthorpe', '/persons/p1'],
      ['Census of Calderwick', '/citations/c1'],
      ['Who was Ed?', '/memos/n1'],
      ['Unnamed person', '/persons/p2'],
    ]);
    expect(lines(recent)).toEqual(['Person · 1871 – 1949', 'Citation · folio 12', 'Memo · Open', 'Person']);
    expect(textOf(recent.querySelector('li [hlmItemActions]')!)).toBe('5 minutes ago');

    const { fixture, el } = await drawPinned(records);
    expect(cardTitles(el)).toEqual(['Pinned']);
    expect(links(el).map(([text]) => text)).toEqual([
      'Henry Venthorpe',
      'Census of Calderwick',
      'Who was Ed?',
      'Unnamed person',
      'Ashmere',
      'Harbour register',
    ]);
    expect(links(el).at(-1)).toEqual(['Harbour register', '/sources/s1']);
    const unpin = (name: string) => el.querySelector<HTMLButtonElement>(`button[aria-label="Unpin ${name}"]`)!;
    unpin('Census of Calderwick').focus();
    unpin('Census of Calderwick').click();
    await settle(fixture);
    http.expectOne({ method: 'DELETE', url: '/api/preferences/pins/citation/c1' }).flush(null, noContent);
    await settle(fixture);
    expect(links(el).map(([text]) => text)).toEqual(['Henry Venthorpe', 'Who was Ed?', 'Unnamed person', 'Ashmere', 'Harbour register']);
    // The button pressed is gone, so the next one takes its place under the keyboard.
    expect(document.activeElement).toBe(unpin('Who was Ed?'));
    fixture.nativeElement.remove();
  });

  it('brings a pin back when it could not be unpinned', async () => {
    const failed = vi.spyOn(TestBed.inject(Toasts), 'error').mockImplementation(() => undefined);
    const { fixture, el } = await drawPinned([records[4]]);
    findButton(el, '')!.click();
    await settle(fixture);
    expect(textOf(el)).toContain('Pin a record from its page to keep it here.');
    http.expectOne({ method: 'DELETE', url: '/api/preferences/pins/place/pl1' }).flush(null, { status: 500, statusText: 'Server Error' });
    await settle(fixture);
    expect(links(el)).toEqual([['Ashmere', '/places/pl1']]);
    expect(failed).toHaveBeenCalledOnce();
    fixture.nativeElement.remove();
  });

  it('says how to fill them when there is nothing, and is offered to whoever has a session', async () => {
    expect(textOf(await drawContinue([]))).toContain('Records you open show here.');
    const { fixture, el } = await drawPinned([]);
    expect(textOf(el)).toContain('Pin a record from its page to keep it here.');
    fixture.nativeElement.remove();

    const session = TestBed.inject(SessionService);
    expect((['continue', 'pinned'] as const).map((key) => isOffered(key, session))).toEqual([true, true]);
    session.user.set(null);
    expect((['continue', 'pinned'] as const).map((key) => isOffered(key, session))).toEqual([false, false]);
  });
});
