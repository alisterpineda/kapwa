import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, TestRequest, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { vi } from 'vitest';
import { CoupleMarkView, CoupleView, DateView, FactView, RelatedPersonView } from '../core/models';
import { findButton, textOf } from '../testing/dialog';
import { cardTitles } from '../testing/home';
import { openRequest, pendingRequest } from '../testing/http';
import { personView, relationshipView } from '../testing/person';
import { signInAs } from '../testing/session';
import { meetLines } from './meet-lines';
import { SomeoneToMeetWidget } from './someone-to-meet';

const dated = (normalized: string, qualifier = 'exact'): DateView => ({
  normalized,
  sortDate: normalized.length === 4 ? `${normalized}-01-01` : normalized,
  qualifier,
  calendar: 'gregorian',
});

function fact(type: string, date: DateView | null, place: string | null = null, role = 'child'): FactView {
  return {
    id: `${type}-${date?.normalized}`,
    type,
    kind: 'event',
    untrusted: { value: null, notes: null },
    participants: [{ personId: 'p1', role, sex: 'female', untrusted: { roleAsWritten: null, nameAsWritten: 'Edith Pell' } }],
    date,
    place: place === null ? null : { id: 'pl1', untrusted: { name: place } },
    order: 0,
    unsourced: true,
    citations: [],
  };
}

const related = (personId: string, name: string): RelatedPersonView => ({ personId, sex: 'male', untrusted: { nameAsWritten: name } });

function couple(person: RelatedPersonView, ...marks: [type: string, date: DateView | null][]): CoupleView {
  const drawn = marks.map(([type, date], i): CoupleMarkView => ({ factId: `${person.personId}-${i}`, type, date, untrusted: { kind: null } }));
  return { person, relation: 'spouse', marks: drawn, factIds: drawn.map((mark) => mark.factId) };
}

const child = (id: string, personId: string, status: string | null = null) =>
  relationshipView(id, related(personId, personId), { role: 'parent', status });

const edith = personView('p1', 'Edith Pell', {
  facts: [fact('birth', null), fact('baptism', dated('1874-03-02'), 'Ashmere'), fact('death', dated('1951'), null, 'subject')],
  couples: [
    couple(related('p5', 'John Hale'), ['partnership', dated('1893')]),
    couple(related('p2', 'Henry Venthorpe'), ['marriage', dated('1896-12-31')]),
    couple(related('p3', 'Thomas Moss'), ['marriage', dated('1952')]),
  ],
  relationships: [
    child('r1', 'c1'),
    child('r2', 'c2'),
    child('r3', 'c2'),
    child('r4', 'c3', 'disproven'),
    relationshipView('r5', related('p9', 'John Pell')),
  ],
});

describe('SomeoneToMeetWidget', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    localStorage.clear();
    vi.useFakeTimers({ toFake: ['Date'] });
    vi.setSystemTime(new Date(2026, 11, 31, 23, 30));
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])] });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    vi.useRealTimers();
    localStorage.clear();
  });

  function draw() {
    const fixture = TestBed.createComponent(SomeoneToMeetWidget);
    fixture.detectChanges();
    const settle = async () => {
      await fixture.whenStable();
      fixture.detectChanges();
    };
    return { el: fixture.nativeElement as HTMLElement, settle };
  }

  const asked = (): Promise<TestRequest> => openRequest(http, (r) => r.url === '/api/home/someone');
  const rows = (el: HTMLElement) => Array.from(el.querySelectorAll('dt')).map((term) => [textOf(term), textOf(term.nextElementSibling!)]);

  it("introduces the day's person in short lines", async () => {
    const self = '0191f7a0-0000-7000-8000-000000000001';
    localStorage.setItem('kapwa.self', self);
    signInAs('viewer', self);
    const { el, settle } = draw();
    const request = await asked();
    expect(request.request.params.get('date')).toBe('2026-12-31');
    expect(request.request.params.get('personId')).toBe(self);
    request.flush({ personId: 'p1' });
    (await pendingRequest(http, '/api/persons/p1')).flush(edith);
    (await pendingRequest(http, `/api/persons/${self}/kinship?to=p1`)).flush({
      personId: self, otherPersonId: 'p1', people: [], connections: [{ kin: 'great-great-grandmother', possibleMatchIds: [] }], couples: [], possibleMatches: [], more: 0,
    });
    await settle();

    expect(cardTitles(el)).toEqual(['Someone to meet']);
    expect(Array.from(el.querySelectorAll('p')).map(textOf)).toEqual(['Edith Pell', 'd. 1951 · Your great-great-grandmother']);
    expect(rows(el)).toEqual([
      ['Baptized', '2 March 1874 · Ashmere'],
      ['Married', 'Henry Venthorpe · 1896'],
      ['Children', '2'],
    ]);
    const link = Array.from(el.querySelectorAll('a')).find((a) => textOf(a) === 'Open page')!;
    expect(link.getAttribute('href')).toBe('/persons/p1');
  });

  it('says possibly when what the person is to the reader rests on a match', async () => {
    signInAs('viewer', 'p7');
    const { el, settle } = draw();
    (await asked()).flush({ personId: 'p1' });
    (await pendingRequest(http, '/api/persons/p1')).flush(edith);
    (await pendingRequest(http, '/api/persons/p7/kinship?to=p1')).flush({
      personId: 'p7', otherPersonId: 'p1', people: [], connections: [{ kin: 'grandmother', possibleMatchIds: ['m1'] }], couples: [], possibleMatches: [], more: 0,
    });
    await settle();

    expect(textOf(el.querySelectorAll('p')[1])).toBe('d. 1951 · Possibly your grandmother');
  });

  it('leaves out what is not known, and what the person is to the reader when that fails', async () => {
    signInAs('viewer', 'p7');
    const { el, settle } = draw();
    (await asked()).flush({ personId: 'p1' });
    (await pendingRequest(http, '/api/persons/p1')).flush(personView('p1', 'Edith Pell', { facts: [fact('death', dated('1951', 'about'), null, 'subject')] }));
    (await pendingRequest(http, '/api/persons/p7/kinship?to=p1')).flush(null, { status: 500, statusText: 'Server Error' });
    await settle();
    expect(Array.from(el.querySelectorAll('p')).map(textOf)).toEqual(['Edith Pell', 'd. about 1951']);
    expect(rows(el)).toEqual([]);
    expect(el.querySelector('[role="alert"]')).toBeNull();
  });

  it('says when there is nobody to meet, and asks again after a failure', async () => {
    signInAs('guest');
    const { el, settle } = draw();
    const request = await asked();
    expect(request.request.params.has('personId')).toBe(false);
    request.flush({ personId: 'p1' });
    (await pendingRequest(http, '/api/persons/p1')).flush(null, { status: 500, statusText: 'Server Error' });
    await settle();
    http.expectNone((r) => r.url.endsWith('/kinship'));

    findButton(el, 'Try again')!.click();
    (await asked()).flush({ personId: null });
    await settle();
    expect(textOf(el)).toContain('Nobody to meet yet.');
  });

  it('words each line from the preferred facts', () => {
    const born = (birth: FactView) => meetLines(personView('p1', 'Edith Pell', { facts: [birth, fact('baptism', dated('1874'))] }))[0];
    expect(born(fact('birth', dated('1874-05-14'), 'Ashmere'))).toEqual({ label: 'Born', value: '14 May 1874 · Ashmere' });
    expect(born(fact('birth', null, 'Ashmere'))).toEqual({ label: 'Born', value: 'Ashmere' });
    expect(born(fact('birth', dated('1901'), null, 'parent'))).toEqual({ label: 'Baptized', value: '1874' });

    const married = (...couples: CoupleView[]) => meetLines(personView('p1', 'Edith Pell', { couples }));
    expect(married(couple(related('p2', 'Living Venthorpe'), ['marriage', null]))).toEqual([{ label: 'Married', value: 'Living Venthorpe' }]);
    expect(married(couple(related('p2', 'Henry Venthorpe'), ['divorce', dated('1920')], ['marriage', dated('1896', 'about')]))).toEqual([
      { label: 'Married', value: 'Henry Venthorpe · about 1896' },
    ]);
    expect(married(couple(related('p2', 'Henry Venthorpe'), ['partnership', dated('1896')]))).toEqual([]);
  });
});
