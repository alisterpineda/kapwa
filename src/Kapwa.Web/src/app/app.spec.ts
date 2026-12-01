import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter, Router } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { App } from './app';
import { routes } from './app.routes';
import { BrowserLocation } from './core/browser-location';
import { pendingRequest } from './testing/http';

describe('App', () => {
  const assign = vi.fn<(url: string) => void>();
  let http: HttpTestingController;

  beforeEach(async () => {
    assign.mockReset();
    await TestBed.configureTestingModule({
      imports: [App],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter(routes),
        {
          provide: BrowserLocation,
          useValue: { assign, href: () => 'http://localhost:4200/', path: () => '/' },
        },
      ],
    }).compileComponents();
    http = TestBed.inject(HttpTestingController);
  });

  it('shows the Kapwa heading', async () => {
    const fixture = TestBed.createComponent(App);
    await fixture.whenStable();
    const compiled = fixture.nativeElement as HTMLElement;
    expect(compiled.querySelector('h1')?.textContent?.trim()).toBe('Kapwa');
  });

  it('shows who is signed in', async () => {
    const fixture = TestBed.createComponent(App);
    const harness = await RouterTestingHarness.create();
    const navigation = harness.navigateByUrl('/trees/t1');
    (await pendingRequest(http, '/api/auth/me')).flush({ userId: 'u1', userName: 'owner' });
    await navigation;
    await fixture.whenStable();
    fixture.detectChanges();
    expect((fixture.nativeElement as HTMLElement).textContent).toContain('owner');
  });

  it('signs out with a POST and stays signed out', async () => {
    const fixture = TestBed.createComponent(App);
    const harness = await RouterTestingHarness.create();
    const navigation = harness.navigateByUrl('/trees/t1');
    (await pendingRequest(http, '/api/auth/me')).flush({ userId: 'u1', userName: 'owner' });
    await navigation;
    await fixture.whenStable();
    fixture.detectChanges();

    const root = fixture.nativeElement as HTMLElement;
    const button = Array.from(root.querySelectorAll('button')).find(
      (b) => b.textContent?.trim() === 'Sign out',
    );
    expect(button).toBeTruthy();
    button!.click();

    const logout = await pendingRequest(http, '/api/auth/logout');
    expect(logout.request.method).toBe('POST');
    logout.flush(null, { status: 204, statusText: 'No Content' });

    await vi.waitFor(() => expect(TestBed.inject(Router).url).toBe('/signed-out'));
    await fixture.whenStable();
    fixture.detectChanges();
    const signIn = Array.from(document.body.querySelectorAll('a')).find(
      (a) => a.textContent?.trim() === 'Sign in',
    );
    expect(signIn).toBeTruthy();
    http.expectNone('/api/auth/me');
    expect(assign).not.toHaveBeenCalled();
  });
});
