import { HttpTestingController } from '@angular/common/http/testing';
import { RouterTestingHarness } from '@angular/router/testing';
import { expect } from 'vitest';
import { findButton } from './dialog';
import { pendingRequest } from './http';

/**
 * Fails the read of a record's page that is open and waiting for it, presses Try again and answers the second read of
 * `url` with `record`, checking that the page says so and that the notice is gone while it waits. Answers the page as
 * it is then drawn.
 */
export async function loadOnTryAgain(harness: RouterTestingHarness, http: HttpTestingController, url: string, record: object): Promise<HTMLElement> {
  const draw = async () => {
    await harness.fixture.whenStable();
    harness.detectChanges();
  };
  (await pendingRequest(http, url)).flush('down', { status: 500, statusText: 'Server Error' });
  await draw();
  const el = harness.routeNativeElement as HTMLElement;
  expect(el.querySelector('[role="alert"]')?.textContent).toContain('Could not load this page');

  findButton(el, 'Try again')!.click();
  harness.detectChanges();
  const second = await pendingRequest(http, url);
  expect(el.querySelector('[role="alert"]')).toBeNull();
  second.flush(record);
  await draw();
  return el;
}
