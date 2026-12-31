import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, TestRequest, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { vi } from 'vitest';
import { HomeDayView, HomeEventView } from '../core/models';
import { findButton, textOf } from '../testing/dialog';
import { cardTitles } from '../testing/home';
import { openRequest } from '../testing/http';
import { OnThisDayWidget } from './on-this-day';

/** An event of the type on 31 December of the year, of the people given by ID and name. */
function dayEvent(type: string, year: number, people: [id: string, name: string | null][], place: string | null = null): HomeEventView {
  return {
    factId: `${type}-${year}`,
    type,
    date: { normalized: `${year}-12-31`, sortDate: `${year}-12-31`, sortDateEnd: null, qualifier: 'exact', calendar: 'gregorian' },
    people: people.map(([personId, nameAsWritten]) => ({ personId, sex: 'male', untrusted: { nameAsWritten } })),
    place: place === null ? null : { name: place },
  };
}

describe('OnThisDayWidget', () => {
  afterEach(() => vi.useRealTimers());

  async function draw() {
    vi.useFakeTimers({ toFake: ['Date'] });
    vi.setSystemTime(new Date(2026, 11, 31, 23, 30));
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])] });
    const fixture = TestBed.createComponent(OnThisDayWidget);
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    const asked = () => openRequest(TestBed.inject(HttpTestingController), (r) => r.url === '/api/home/on-this-day');
    const answer = async (request: TestRequest, day: HomeDayView | null) => {
      request.flush(day, day ? undefined : { status: 500, statusText: 'Server Error' });
      await fixture.whenStable();
      fixture.detectChanges();
    };
    return { el, asked, answer };
  }

  it("asks for the reader's own date and names each event", async () => {
    const { el, asked, answer } = await draw();
    const request = await asked();
    expect(request.request.params.toString()).toBe('date=2026-12-31');
    await answer(request, {
      total: 7,
      events: [
        dayEvent('marriage', 1896, [['p1', 'Henry Venthorpe'], ['p2', 'Edith Pell']], 'Ashmere'),
        dayEvent('birth', 1901, [['p3', 'May Venthorpe']]),
        dayEvent('marriage_intention', 1920, [['p4', null], ['p5', 'Lily Hart']]),
        dayEvent('burial', 1950, [['p1', 'Henry Venthorpe']]),
        dayEvent('death', 1975, [['p5', 'Lily Hart']]),
      ],
    });

    expect(cardTitles(el)).toEqual(['On this day, 31 December']);
    const events = Array.from(el.querySelectorAll('li')).map((li) => Array.from(li.children).map(textOf));
    expect(events.slice(0, 3)).toEqual([
      ['Marriage of Henry Venthorpe and Edith Pell', '1896 · Ashmere'],
      ['Birth of May Venthorpe', '1901'],
      ['Intention to marry of Unnamed person and Lily Hart', '1920'],
    ]);
    expect(Array.from(el.querySelectorAll('li a')).map((a) => a.getAttribute('href'))).toEqual([
      '/persons/p1',
      '/persons/p3',
      '/persons/p4',
      '/persons/p1',
      '/persons/p5',
    ]);
    expect(textOf(el)).toContain('and 2 more');
  });

  it('says when nothing happened that day, and nothing of more when all are listed', async () => {
    const nothing = await draw();
    await nothing.answer(await nothing.asked(), { total: 0, events: [] });
    expect(textOf(nothing.el)).toContain('Nothing in the tree is dated 31 December.');
    expect(nothing.el.querySelector('li')).toBeNull();
    TestBed.resetTestingModule();

    const one = await draw();
    await one.answer(await one.asked(), { total: 1, events: [dayEvent('death', 1975, [['p5', 'Lily Hart']])] });
    expect(textOf(one.el)).not.toContain('more');
  });

  it('asks for the same day again after a failure', async () => {
    const { el, asked, answer } = await draw();
    await answer(await asked(), null);
    vi.setSystemTime(new Date(2027, 0, 1, 0, 5));
    findButton(el, 'Try again')!.click();
    const again = await asked();
    expect(again.request.params.get('date')).toBe('2026-12-31');
    await answer(again, { total: 0, events: [] });
    expect(cardTitles(el)).toEqual(['On this day, 31 December']);
  });
});
