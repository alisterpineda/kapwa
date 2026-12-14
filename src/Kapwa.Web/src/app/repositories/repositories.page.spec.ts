import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Router, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { routes } from '../app.routes';
import { dialogDrawn, findButton, typeInto } from '../testing/dialog';
import { pendingRequest } from '../testing/http';

describe('RepositoriesPage', () => {
  let http: HttpTestingController;
  let root: HTMLElement;
  let harness: RouterTestingHarness;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter(routes)],
    }).compileComponents();
    http = TestBed.inject(HttpTestingController);
    harness = await RouterTestingHarness.create();
    const navigation = harness.navigateByUrl('/repositories');
    await vi.waitFor(() => http.expectOne('/api/auth/me').flush({ userId: 'u1', userName: 'owner', role: 'editor' }));
    await navigation;
    root = harness.routeNativeElement as HTMLElement;
  });

  afterEach(() => {
    document.body.querySelectorAll('.cdk-overlay-container').forEach((c) => (c.innerHTML = ''));
  });

  const hit = (id: string, name: string) => ({
    id,
    sex: null,
    livingStatus: null,
    parentPlaceId: null,
    untrusted: { nameAsWritten: name, writtenAs: null, writtenInSourceTitle: null },
  });

  it('lists the repositories added last and searches them by name', async () => {
    (await pendingRequest(http, '/api/repositories?limit=50')).flush({
      kind: 'repository',
      truncated: false,
      results: [hit('r1', 'Archivo de Bohol'), hit('r2', 'Diocese of Tagbilaran')],
    });
    harness.detectChanges();
    expect(root.querySelector('h1')?.textContent).toContain('Repositories');
    expect(root.textContent).toContain('Added last');
    const links = Array.from(root.querySelectorAll('.repositories tbody a'));
    expect(links.map((a) => a.textContent?.trim())).toEqual(['Archivo de Bohol', 'Diocese of Tagbilaran']);
    expect(links.map((a) => a.getAttribute('href'))).toEqual(['/repositories/r1', '/repositories/r2']);

    typeInto('#repositories-search', 'archivo');
    findButton(root, 'Search')!.click();
    (await pendingRequest(http, '/api/search?q=archivo&kind=repository')).flush({
      kind: 'repository',
      truncated: false,
      results: [hit('r1', 'Archivo de Bohol')],
    });
    harness.detectChanges();
    const found = Array.from(root.querySelectorAll('.repositories tbody a'));
    expect(found.map((a) => a.getAttribute('href'))).toEqual(['/repositories/r1']);
  });

  it('creates a repository from the New repository dialog', async () => {
    findButton(root, 'New repository')!.click();
    await dialogDrawn('app-repository-dialog');
    expect(document.body.querySelector('app-repository-dialog h2')!.textContent).toContain('New repository');
    document.body.querySelector<HTMLButtonElement>('app-repository-dialog button[type="submit"]')!.click();
    http.expectNone('/api/repositories');
    TestBed.tick();
    expect(document.body.querySelector('app-repository-dialog')!.textContent).toContain('Enter a name.');

    typeInto('#repository-name', 'Archivo de Bohol');
    typeInto('#repository-notes', 'Closed on Sundays');
    document.body.querySelector<HTMLButtonElement>('app-repository-dialog button[type="submit"]')!.click();
    const post = http.expectOne('/api/repositories');
    expect(post.request.method).toBe('POST');
    expect(post.request.body).toEqual({ name: 'Archivo de Bohol', notes: 'Closed on Sundays', url: null });
  });

  it('a new repository opens its page', async () => {
    findButton(root, 'New repository')!.click();
    await dialogDrawn('app-repository-dialog');
    typeInto('#repository-name', 'Archivo de Bohol');
    document.body.querySelector<HTMLButtonElement>('app-repository-dialog button[type="submit"]')!.click();
    http.expectOne('/api/repositories').flush({ id: 'r7' });
    await vi.waitFor(() => http.expectOne('/api/auth/me').flush({ userId: 'u1', userName: 'owner', role: 'editor' }));
    await vi.waitFor(() => expect(TestBed.inject(Router).url).toBe('/repositories/r7'));
    await vi.waitFor(() => http.expectOne('/api/repositories/r7'));
  });
});
