import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { MemoTableItem, RelatedPersonView } from '../core/models';
import { textOf } from '../testing/dialog';
import { openRequest } from '../testing/http';
import { memoItem } from '../testing/memo';
import { OpenMemosWidget } from './open-memos';

describe('OpenMemosWidget', () => {
  async function draw(results: MemoTableItem[], total: number): Promise<HTMLElement> {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])] });
    const fixture = TestBed.createComponent(OpenMemosWidget);
    fixture.detectChanges();
    const request = await openRequest(TestBed.inject(HttpTestingController), (r) => r.url === '/api/memos/list');
    expect(request.request.params.toString()).toBe('state=open&pageSize=4');
    request.flush({ results, total, page: 1, pageSize: 4 });
    await fixture.whenStable();
    fixture.detectChanges();
    return fixture.nativeElement as HTMLElement;
  }

  const person = (personId: string, name: string | null): RelatedPersonView => ({ personId, sex: 'female', untrusted: { nameAsWritten: name } });

  it('lists open memos with the people they are about', async () => {
    const el = await draw(
      [
        memoItem('m1', { untrusted: { title: 'Where did they marry?' }, people: [person('p1', 'Edith Pell'), person('p2', null)] }),
        memoItem('m2', { untrusted: { title: 'Which parish?' } }),
      ],
      9,
    );
    expect(Array.from(el.querySelectorAll('li')).map((li) => Array.from(li.children).map(textOf))).toEqual([
      ['Where did they marry?', 'About Edith Pell and Unnamed person'],
      ['Which parish?'],
    ]);
    expect(Array.from(el.querySelectorAll('a')).map((a) => [textOf(a), a.getAttribute('href')])).toEqual([
      ['All 9', '/memos?state=open'],
      ['Where did they marry?', '/memos/m1'],
      ['Which parish?', '/memos/m2'],
    ]);
  });

  it('says so when no memo is open', async () => {
    const el = await draw([], 0);
    expect(textOf(el)).toContain('No open memos.');
    expect(el.querySelector('li')).toBeNull();
  });
});
