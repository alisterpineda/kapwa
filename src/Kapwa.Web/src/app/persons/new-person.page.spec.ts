import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Router, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { routes } from '../app.routes';

describe('NewPersonPage', () => {
  let http: HttpTestingController;
  let root: HTMLElement;
  let harness: RouterTestingHarness;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter(routes)],
    }).compileComponents();
    http = TestBed.inject(HttpTestingController);
    harness = await RouterTestingHarness.create();
    const navigation = harness.navigateByUrl('/persons/new');
    await vi.waitFor(() => http.expectOne('/api/auth/me').flush({ userId: 'u1', userName: 'owner', role: 'editor' }));
    await navigation;
    root = harness.routeNativeElement as HTMLElement;
  });

  function type(selector: string, text: string): void {
    const input = root.querySelector<HTMLInputElement>(selector)!;
    input.value = text;
    input.dispatchEvent(new Event('input'));
  }

  function choose(selector: string, value: string): void {
    const select = root.querySelector<HTMLSelectElement>(selector)!;
    select.value = value;
    select.dispatchEvent(new Event('change'));
  }

  async function fillAndSave(): Promise<void> {
    type('#person-name-as-written', 'Ana Reyes');
    Array.from(root.querySelectorAll<HTMLButtonElement>('button')).find((b) => b.textContent?.trim() === 'Add part')!.click();
    harness.detectChanges();
    choose('#person-part-type-0', 'given');
    type('input[aria-label="Part value"]', 'Ana');
    choose('#person-sex', 'female');
    harness.detectChanges();
    root.querySelector<HTMLButtonElement>('button[type="submit"]')!.click();
    harness.detectChanges();
  }

  it('creates the person and opens their page', async () => {
    await fillAndSave();
    const post = http.expectOne('/api/persons');
    expect(post.request.method).toBe('POST');
    expect(post.request.body).toEqual({
      nameAsWritten: 'Ana Reyes',
      sex: 'female',
      nameParts: [{ type: 'given', value: 'Ana' }],
    });
    expect(root.querySelector<HTMLButtonElement>('button[type="submit"]')!.disabled).toBe(true);
    post.flush({ id: 'p9' });
    await vi.waitFor(() => http.expectOne('/api/auth/me').flush({ userId: 'u1', userName: 'owner', role: 'editor' }));
    await vi.waitFor(() => expect(TestBed.inject(Router).url).toBe('/persons/p9'));
    await vi.waitFor(() => http.expectOne('/api/persons/p9'));
  });

  it('sends the notes typed, trimmed, with the new person', async () => {
    type('#person-notes', '  Seen in the 1903 census  ');
    await fillAndSave();
    expect(http.expectOne('/api/persons').request.body).toEqual({
      nameAsWritten: 'Ana Reyes',
      sex: 'female',
      nameParts: [{ type: 'given', value: 'Ana' }],
      notes: 'Seen in the 1903 census',
    });
  });

  it("shows the server's message when the person is refused", async () => {
    await fillAndSave();
    http
      .expectOne('/api/persons')
      .flush({ code: 'unknown_sex', message: 'No such sex.' }, { status: 400, statusText: 'Bad Request' });
    await harness.fixture.whenStable();
    harness.detectChanges();
    const alert = root.querySelector('[hlmAlert]');
    expect(alert?.textContent).toContain('No such sex.');
    expect(TestBed.inject(Router).url).toBe('/persons/new');
    expect(root.querySelector<HTMLButtonElement>('button[type="submit"]')!.disabled).toBe(false);
  });

  it('sends no request while the name is blank', async () => {
    root.querySelector<HTMLButtonElement>('button[type="submit"]')!.click();
    harness.detectChanges();
    http.expectNone('/api/persons');
    expect(root.textContent).toContain('Enter the name as written.');
  });
});
