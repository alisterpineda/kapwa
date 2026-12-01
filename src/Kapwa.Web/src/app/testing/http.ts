import { HttpTestingController, TestRequest } from '@angular/common/http/testing';
import { vi } from 'vitest';

/** Waits for the one request to `url`, which a guard or a page sends a moment after it starts. */
export async function pendingRequest(http: HttpTestingController, url: string): Promise<TestRequest> {
  let request!: TestRequest;
  await vi.waitFor(() => {
    request = http.expectOne(url);
  });
  return request;
}
