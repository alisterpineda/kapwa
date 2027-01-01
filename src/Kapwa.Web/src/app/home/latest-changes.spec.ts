import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { ChangeView } from '../core/models';
import { SessionService } from '../core/session.service';
import { textOf } from '../testing/dialog';
import { cardTitles } from '../testing/home';
import { openRequest } from '../testing/http';
import { namedRecord } from '../testing/kept-records';
import { signInAs } from '../testing/session';
import { LatestChangesWidget } from './latest-changes';
import { isOffered } from './widgets';

const census = namedRecord('citation', 'c1', 'Census of Calderwick, 1921');
const edith = namedRecord('person', 'p1', 'Edith Pell');

let saved = 0;

/** A save of the reader's own in the web app, five minutes ago, that changed the tree. */
function change(overrides: Partial<ChangeView>): ChangeView {
  return {
    batchId: `b${(saved += 1)}`,
    at: new Date(Date.now() - 5 * 60_000).toISOString(),
    yours: true,
    throughApp: false,
    action: 'changed',
    subject: null,
    subjectAdded: false,
    subjectDeleted: false,
    into: null,
    counts: {},
    untrusted: { userName: 'ana' },
    ...overrides,
  };
}

describe('LatestChangesWidget', () => {
  async function draw(changes: ChangeView[]): Promise<HTMLElement> {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])] });
    const fixture = TestBed.createComponent(LatestChangesWidget);
    fixture.detectChanges();
    const request = await openRequest(TestBed.inject(HttpTestingController), (r) => r.url === '/api/changes');
    expect(request.request.params.toString()).toBe('limit=4');
    request.flush({ changes });
    await fixture.whenStable();
    fixture.detectChanges();
    return fixture.nativeElement as HTMLElement;
  }

  /** The lines of each row, then when it was. */
  const rows = (el: HTMLElement) => Array.from(el.querySelectorAll('li')).map((li) => Array.from(li.querySelectorAll('p, time')).map(textOf));
  const links = (el: HTMLElement) => Array.from(el.querySelectorAll('a')).map((a) => [textOf(a), a.getAttribute('href')]);

  it('words each save by who made it and what it did', async () => {
    const el = await draw([
      change({ action: 'added', throughApp: true, subject: census, subjectAdded: true, counts: { person: 5, relationship: 2, citation: 1, fact: 6 } }),
      change({ action: 'merged', yours: false, subject: namedRecord('person', 'p2', 'Ed. Pell', { deleted: true }), into: edith }),
      change({ action: 'added', yours: false, throughApp: true, subject: edith, subjectAdded: true, counts: { person: 1, relationship: 1 } }),
      change({ action: 'added', subject: census, subjectAdded: true, counts: { citation: 1 } }),
      change({ action: 'added', subject: edith, counts: { fact: 1 } }),
      change({ action: 'removed', subject: namedRecord('person', 'p3', 'Henry Venthorpe', { deleted: true }), subjectDeleted: true, counts: { person: 1, fact: 3 } }),
      change({ action: 'removed', subject: edith, counts: { association: 1, fact: 2 } }),
      change({ action: 'changed', subject: namedRecord('memo', 'n1', 'Who was Ed?') }),
      change({ action: 'changed', subject: namedRecord('person', 'p4', null, { deleted: true }) }),
    ]);

    expect(cardTitles(el)).toEqual(['Latest changes']);
    expect(rows(el)).toEqual([
      [
        'You, through a connected app, added 14 records from Census of Calderwick, 1921',
        '1 citation, 5 people, 6 facts, 2 relationships',
        '5 minutes ago',
      ],
      ['ana merged Ed. Pell into Edith Pell', '5 minutes ago'],
      ['ana, through a connected app, added Edith Pell', '1 person, 1 relationship', '5 minutes ago'],
      ['You added Census of Calderwick, 1921', '5 minutes ago'],
      ['You added 1 fact to Edith Pell', '5 minutes ago'],
      ['You deleted Henry Venthorpe', '5 minutes ago'],
      ['You removed 2 facts, 1 association from Edith Pell', '5 minutes ago'],
      ['You changed Who was Ed?', '5 minutes ago'],
      ['You changed Unnamed person', '5 minutes ago'],
    ]);
    // What was merged or deleted has no page to lead to.
    expect(links(el)).toEqual([
      ['Census of Calderwick, 1921', '/citations/c1'],
      ['Edith Pell', '/persons/p1'],
      ['Edith Pell', '/persons/p1'],
      ['Census of Calderwick, 1921', '/citations/c1'],
      ['Edith Pell', '/persons/p1'],
      ['Edith Pell', '/persons/p1'],
      ['Who was Ed?', '/memos/n1'],
    ]);
    expect(el.textContent).not.toMatch(/agent|claude/i);
  });

  it('words a save that is about no record with a page, and counts every kind', async () => {
    const counts = { media: 1, association: 2, relationship: 1, fact: 1, memo: 1, place: 2, repository: 2, source: 1, citation: 1, person: 2 };
    const el = await draw([
      change({ action: 'added', counts }),
      change({ action: 'removed', counts: { media: 2 } }),
      change({ action: 'changed' }),
    ]);
    expect(rows(el).map(([line]) => line)).toEqual([
      'You added 2 people, 1 citation, 1 source, 2 repositories, 2 places, 1 memo, 1 fact, 1 relationship, 2 associations, 1 file',
      'You removed 2 files',
      'You changed the tree',
    ]);
  });

  it('words possible matches', async () => {
    const el = await draw([
      change({ action: 'added', subject: edith, counts: { possible_match: 1 } }),
      change({ action: 'removed', subject: edith, counts: { possible_match: 2, association: 1 } }),
    ]);
    expect(rows(el).map(([line]) => line)).toEqual([
      'You added 1 possible match to Edith Pell',
      'You removed 1 association, 2 possible matches from Edith Pell',
    ]);
  });

  it('says so when nothing was saved, and is offered to whoever reads everything', async () => {
    const el = await draw([]);
    expect(textOf(el)).toContain('Nothing has been saved to the tree yet.');

    const session = TestBed.inject(SessionService);
    const offered = (['admin', 'editor', 'viewer', 'guest'] as const).map((role) => {
      signInAs(role);
      return isOffered('latest-changes', session);
    });
    expect(offered).toEqual([true, true, true, false]);
    session.user.set(null);
    expect(isOffered('latest-changes', session)).toBe(false);
  });
});
