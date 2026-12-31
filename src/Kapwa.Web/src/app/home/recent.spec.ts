import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Type } from '@angular/core';
import { provideRouter } from '@angular/router';
import { textOf } from '../testing/dialog';
import { cardTitles, citationItem } from '../testing/home';
import { pendingRequest } from '../testing/http';
import { RecentCitationsWidget } from './recent-citations';
import { RecentPeopleWidget } from './recent-people';

describe('the widgets of what was added last', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])] });
    http = TestBed.inject(HttpTestingController);
  });

  async function draw(widget: Type<unknown>, url: string, answer: object): Promise<HTMLElement> {
    const fixture = TestBed.createComponent(widget);
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('[data-slot="skeleton"]')).not.toBeNull();
    (await pendingRequest(http, url)).flush(answer);
    await fixture.whenStable();
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('[data-slot="skeleton"]')).toBeNull();
    return fixture.nativeElement as HTMLElement;
  }

  it('lists the citations added last and leads to all of them', async () => {
    const el = await draw(RecentCitationsWidget, '/api/citations?limit=4', {
      results: [citationItem('c1', 'Libro de bautismos', ['Juan Alagon']), citationItem('c2', 'Census of 1921')],
      truncated: true,
    });
    expect(cardTitles(el)).toEqual(['Recent citations']);
    expect(Array.from(el.querySelectorAll('li')).map((li) => li.querySelector('.names')?.textContent)).toEqual(['Juan Alagon', undefined]);
    expect(Array.from(el.querySelectorAll('a')).map((a) => [textOf(a), a.getAttribute('href')])).toEqual([
      ['All', '/citations'],
      ['Libro de bautismos', '/citations/c1'],
      ['Census of 1921', '/citations/c2'],
    ]);
  });

  it('says so when there is nothing to list', async () => {
    const citations = await draw(RecentCitationsWidget, '/api/citations?limit=4', { results: [], truncated: false });
    expect(textOf(citations)).toContain('No citations yet.');
    const people = await draw(RecentPeopleWidget, '/api/persons?limit=4', { kind: 'person', results: [], truncated: false });
    expect(textOf(people)).toContain('No people yet.');
  });
});
