import { HttpTestingController } from '@angular/common/http/testing';
import { expect } from 'vitest';
import { NamedRecordView, RecordRef } from '../core/models';
import { openRequest } from './http';

/** A record as a list that leads to it names it. */
export function namedRecord(type: NamedRecordView['type'], id: string, title: string | null, overrides: Partial<NamedRecordView> = {}): NamedRecordView {
  return { type, id, life: null, state: null, deleted: false, untrusted: { title, locator: null }, ...overrides };
}

/** Answers an account's read of its pins. */
export async function answerPins(http: HttpTestingController, records: NamedRecordView[] = []): Promise<void> {
  (await openRequest(http, (r) => r.method === 'GET' && r.url === '/api/preferences/pins')).flush({ records });
}

/**
 * Takes what a record's page asks and says beside its own requests, that the record was opened and what is pinned, for a
 * spec that expects no other request.
 */
export function passOverKeptRecords(http: HttpTestingController): void {
  http.match((r) => r.url === '/api/preferences/pins' || r.url === '/api/preferences/recent');
}

/**
 * Expects that the page of `record`, open and signed in, has said once that it was opened, and that its pin button stands
 * before the other buttons of the page's header and calls the record `name`.
 */
export function expectKeptRecordPage(http: HttpTestingController, page: HTMLElement, record: RecordRef, name: string): void {
  expect(http.expectOne({ method: 'POST', url: '/api/preferences/recent' }).request.body).toEqual(record);
  const button = page.querySelector('app-pin-button button')!;
  const actions = Array.from(button.closest('app-pin-button')!.parentElement!.querySelectorAll('button, a'));
  expect(actions.length).toBeGreaterThan(1);
  expect(actions[0]).toBe(button);
  expect(button.getAttribute('aria-label')).toBe(`Pin ${name}`);
}
