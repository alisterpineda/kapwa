import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter, Router } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { TreeListPage } from './tree-list.page';
import { TreePlaceholderPage } from './tree-placeholder.page';
import { pendingRequest } from '../testing/http';

describe('TreeListPage', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([
          { path: '', component: TreeListPage },
          { path: 'trees/:treeId', component: TreePlaceholderPage },
        ]),
      ],
    });
    http = TestBed.inject(HttpTestingController);
  });

  it('lists two trees as links', async () => {
    const harness = await RouterTestingHarness.create('/');
    (await pendingRequest(http, '/api/trees')).flush([
      { id: 'b-id', name: 'Zeta', version: 1 },
      { id: 'a-id', name: 'Alpha', version: 1 },
    ]);
    await harness.fixture.whenStable();
    harness.detectChanges();

    const links = Array.from(
      (harness.routeNativeElement as HTMLElement).querySelectorAll('a'),
    );
    expect(links.map((a) => a.getAttribute('href'))).toEqual(['/trees/b-id', '/trees/a-id']);
    expect(links.map((a) => a.textContent?.trim())).toEqual(['Zeta', 'Alpha']);
  });

  it('opens the only tree directly', async () => {
    await RouterTestingHarness.create('/');
    (await pendingRequest(http, '/api/trees')).flush([{ id: 'only-id', name: 'Only', version: 1 }]);
    await vi.waitFor(() => expect(TestBed.inject(Router).url).toBe('/trees/only-id'));
  });

  it('says so when there are no trees', async () => {
    const harness = await RouterTestingHarness.create('/');
    (await pendingRequest(http, '/api/trees')).flush([]);
    await harness.fixture.whenStable();
    harness.detectChanges();
    expect(harness.routeNativeElement?.textContent).toContain(
      'No trees yet. Create one over MCP.',
    );
  });
});
