import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, TestRequest, provideHttpClientTesting } from '@angular/common/http/testing';
import { Router, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { routes } from '../app.routes';
import { vi } from 'vitest';
import { openRequest } from './http';

/** The current router address's query parameters. */
export const address = () => TestBed.inject(Router).parseUrl(TestBed.inject(Router).url).queryParams;

/** The parameters of a list request, each value as a string or, repeated, as a list. */
export function paramsOf(request: TestRequest): Record<string, string | string[]> {
  const params = request.request.params;
  return Object.fromEntries(params.keys().map((k) => [k, params.getAll(k)!.length > 1 ? params.getAll(k)! : params.get(k)!]));
}

/** Opens a list page at `url` signed in with `role`, returning a helper to flush `endpoint` responses. */
export async function openListPage<T>(url: string, endpoint: string, role = 'editor') {
  await TestBed.configureTestingModule({
    providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter(routes)],
  }).compileComponents();
  const http = TestBed.inject(HttpTestingController);
  const harness = await RouterTestingHarness.create();
  const navigation = harness.navigateByUrl(url);
  await vi.waitFor(() => http.expectOne('/api/auth/me').flush({ userId: 'u1', userName: 'owner', role }));
  await navigation;
  const root = harness.routeNativeElement as HTMLElement;

  async function answer(body: T | null, status = 500): Promise<Record<string, string | string[]>> {
    const request = await openRequest(http, (r) => r.url === endpoint);
    const params = paramsOf(request);
    if (body) {
      request.flush(body);
    } else {
      request.flush(null, { status, statusText: status === 400 ? 'Bad Request' : 'Server Error' });
    }
    await harness.fixture.whenStable();
    harness.detectChanges();
    return params;
  }

  return { http, harness, root, answer };
}
