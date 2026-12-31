import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { findButton, textOf } from '../testing/dialog';
import { openRequest } from '../testing/http';
import { LooseEndsWidget } from './loose-ends';

describe('LooseEndsWidget', () => {
  let http: HttpTestingController;
  let fixture: ComponentFixture<LooseEndsWidget>;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])] });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(LooseEndsWidget);
    fixture.detectChanges();
  });

  const list = (total: number) => ({ results: [{}], total, page: 1, pageSize: 1 });

  async function answer(open: number, openPrivacy: number, unlinked: number, unsourced: number): Promise<HTMLElement> {
    (await openRequest(http, '/api/issues/counts')).flush({ open, openPrivacy });
    (await openRequest(http, (r) => r.url === '/api/citations/list' && r.params.get('unlinked') === 'has' && r.params.get('pageSize') === '1')).flush(list(unlinked));
    (await openRequest(http, (r) => r.url === '/api/persons/list' && r.params.get('unsourced') === 'has' && r.params.get('pageSize') === '1')).flush(list(unsourced));
    await fixture.whenStable();
    fixture.detectChanges();
    return fixture.nativeElement as HTMLElement;
  }

  const rows = (el: HTMLElement) =>
    Array.from(el.querySelectorAll('li a')).map((a) => [...Array.from(a.querySelectorAll('[data-slot="item-media"], [data-slot="item-title"], [data-slot="item-description"]')).map(textOf), a.getAttribute('href')]);

  it('counts each kind of loose end and leads to its list', async () => {
    const el = await answer(18, 10, 57, 23);
    expect(rows(el)).toEqual([
      ['10', 'Privacy issues', 'May expose someone living', '/issues?category=privacy'],
      ['8', 'Data issues', 'Dates or ties that disagree', '/issues?category=data'],
      ['57', 'Citations with unlinked names', 'Named, but not in the tree', '/citations?unlinked=has'],
      ['23', 'People with uncited facts', 'No citation behind them', '/persons?unsourced=has'],
    ]);
    expect(el.querySelectorAll('.text-warning-foreground').length).toBe(1);
  });

  it('keeps a kind with none of them, unmarked', async () => {
    const el = await answer(0, 0, 0, 0);
    expect(rows(el).map(([count]) => count)).toEqual(['0', '0', '0', '0']);
    expect(el.querySelector('.text-warning-foreground')).toBeNull();
  });

  it('asks for every count again when one could not be loaded', async () => {
    (await openRequest(http, '/api/issues/counts')).flush(null, { status: 500, statusText: 'Server Error' });
    await fixture.whenStable();
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    expect(rows(el)).toEqual([]);
    // The other reads of the failed load are dropped with it.
    http.match(() => true);

    findButton(el, 'Try again')!.click();
    await answer(3, 1, 2, 4);
    expect(rows(el).map(([count]) => count)).toEqual(['1', '2', '2', '4']);
  });
});
