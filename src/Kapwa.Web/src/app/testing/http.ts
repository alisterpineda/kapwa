import { HttpTestingController, TestRequest } from '@angular/common/http/testing';
import { expect, vi } from 'vitest';

/**
 * How long to wait for a request. The first page a spec opens loads its code first, which can take over Vitest's usual
 * second on a busy machine. It is below the five seconds a whole test may take, so a request missing at the start of a
 * test is named in its failure, while one missing later may only show as the test timing out.
 */
const patient = { timeout: 4000 };

/** Waits for the one request to `url`, which a guard or a page sends a moment after it starts. */
export async function pendingRequest(http: HttpTestingController, url: string): Promise<TestRequest> {
  let request!: TestRequest;
  await vi.waitFor(() => {
    request = http.expectOne(url);
  }, patient);
  return request;
}

/**
 * Waits for the one request still open that `match` finds, by its URL or by a test of the request, leaving alone the
 * ones a later request dropped.
 */
export async function openRequest(http: HttpTestingController, match: Parameters<HttpTestingController['match']>[0]): Promise<TestRequest> {
  return vi.waitFor(() => {
    const open = http.match(match).filter((request) => !request.cancelled);
    expect(open.length).toBe(1);
    return open[0];
  }, patient);
}

/** Waits for the search for repositories named like `q` and answers it with one hit per name. The caller draws the result. */
export async function answerRepositorySearch(http: HttpTestingController, q: string, names: string[]): Promise<void> {
  const request = await vi.waitFor(
    () => http.expectOne((r) => r.url === '/api/search' && r.params.get('q') === q && r.params.get('kind') === 'repository'),
    patient,
  );
  request.flush({
    kind: 'repository',
    truncated: false,
    results: names.map((name, i) => ({
      id: `r${i}`,
      sex: null,
      lifeStatus: null,
      parentPlaceId: null,
      untrusted: { nameAsWritten: name, writtenAs: null, writtenInSourceTitle: null },
    })),
  });
}
