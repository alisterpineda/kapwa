import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { routes } from '../app.routes';
import { findButton, typeInto } from '../testing/dialog';
import { pendingRequest } from '../testing/http';

describe('PeoplePage', () => {
  let http: HttpTestingController;
  let root: HTMLElement;
  let harness: RouterTestingHarness;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter(routes)],
    }).compileComponents();
    http = TestBed.inject(HttpTestingController);
    harness = await RouterTestingHarness.create();
    const navigation = harness.navigateByUrl('/persons');
    await vi.waitFor(() => http.expectOne('/api/auth/me').flush({ userId: 'u1', userName: 'owner' }));
    await navigation;
    root = harness.routeNativeElement as HTMLElement;
  });

  const hit = (id: string, name: string | null) => ({
    id,
    sex: 'male',
    livingStatus: null,
    parentPlaceId: null,
    untrusted: { nameAsWritten: name, writtenAs: null, writtenInSourceTitle: null },
  });

  const names = () => Array.from(root.querySelectorAll('.people a')).map((a) => a.textContent!.trim());

  async function answerRecent(body: object): Promise<void> {
    (await pendingRequest(http, '/api/persons?limit=50')).flush(body);
    harness.detectChanges();
  }

  it('lists the persons added last, and leads to a new one', async () => {
    await answerRecent({ kind: 'person', truncated: true, results: [hit('p1', 'Juan Alagon'), hit('p2', null)] });
    expect(names()).toEqual(['Juan Alagon', 'Unnamed person']);
    expect(Array.from(root.querySelectorAll('.people th')).map((th) => th.textContent!.trim())).toEqual(['Name', 'Sex', 'Living']);
    expect(Array.from(root.querySelectorAll('.people tbody tr:first-child td')).map((td) => td.textContent!.trim())).toEqual([
      'Juan Alagon',
      'Male',
      'Living status unknown',
    ]);
    expect(root.querySelector('.people a')?.getAttribute('href')).toBe('/persons/p1');
    expect(root.textContent).toContain('There are more people than shown. Search to find the others.');
    const add = Array.from(root.querySelectorAll('a')).find((a) => a.textContent?.trim() === 'New person');
    expect(add?.getAttribute('href')).toBe('/persons/new');
  });

  it('says when the tree has no persons', async () => {
    await answerRecent({ kind: 'person', truncated: false, results: [] });
    expect(root.textContent).toContain('No people yet.');
  });

  it('lists the persons a search finds, and the ones added last again when the text is cleared', async () => {
    await answerRecent({ kind: 'person', truncated: false, results: [hit('p1', 'Juan Alagon')] });
    typeInto('#people-search', ' rama ');
    findButton(root, 'Search')!.click();
    (await pendingRequest(http, '/api/search?q=rama')).flush({ kind: 'person', truncated: true, results: [hit('p3', 'Aleja Ramasola')] });
    harness.detectChanges();
    expect(names()).toEqual(['Aleja Ramasola']);
    expect(root.textContent).toContain('More matches than shown. Narrow the search.');
    expect(root.textContent).not.toContain('Added last');

    typeInto('#people-search', '');
    findButton(root, 'Search')!.click();
    await answerRecent({ kind: 'person', truncated: false, results: [hit('p1', 'Juan Alagon')] });
    expect(names()).toEqual(['Juan Alagon']);
  });

  it('says when no person matches', async () => {
    await answerRecent({ kind: 'person', truncated: false, results: [hit('p1', 'Juan Alagon')] });
    typeInto('#people-search', 'zzz');
    findButton(root, 'Search')!.click();
    (await pendingRequest(http, '/api/search?q=zzz')).flush({ kind: 'person', truncated: false, results: [] });
    harness.detectChanges();
    expect(root.textContent).toContain('No people match.');
  });

  it('shows no earlier list when a search fails', async () => {
    await answerRecent({ kind: 'person', truncated: false, results: [hit('p1', 'Juan Alagon')] });
    typeInto('#people-search', 'rama');
    findButton(root, 'Search')!.click();
    (await pendingRequest(http, '/api/search?q=rama')).flush(null, { status: 500, statusText: 'Server Error' });
    harness.detectChanges();
    expect(root.textContent).toContain('The search failed. Try again.');
    expect(names()).toEqual([]);
  });

  it('says when the persons added last could not be loaded', async () => {
    (await pendingRequest(http, '/api/persons?limit=50')).flush(null, { status: 500, statusText: 'Server Error' });
    harness.detectChanges();
    expect(root.textContent).toContain('Could not load the people. Try again.');
  });
});
