import { HttpTestingController } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { expect, vi } from 'vitest';
import { unnamedPersonName } from '../core/labels';
import { SearchHit } from '../core/models';
import { openRequest } from './http';

/** A person a search found, with nothing else known about them, unless more is given. */
export function personHit(id: string, name: string, more: Partial<SearchHit> = {}): SearchHit {
  return {
    id,
    sex: 'male',
    lifeStatus: null,
    parentPlaceId: null,
    untrusted: { nameAsWritten: name, writtenAs: null, writtenInSourceTitle: null },
    ...more,
  };
}

const text = (e: Element) => (e.textContent ?? '').replace(/\s+/g, ' ').trim();

/** The box of the person picker under `root`. */
export function personBox(root: ParentNode): HTMLInputElement | null {
  return root.querySelector<HTMLInputElement>('input[role="combobox"][id^="person-search-"]');
}

/** The options of the person picker under `root`, whose list floats in an overlay on the page, not inside the picker. */
function optionElements(root: ParentNode): HTMLElement[] {
  const list = personBox(root)?.getAttribute('aria-controls');
  return list ? Array.from(document.getElementById(list)?.querySelectorAll<HTMLElement>('[role="option"]') ?? []) : [];
}

const lines = (option: Element) => Array.from(option.querySelectorAll(':scope > span, app-person-hit > span')).map(text);

/** Each option's lines, joined by a bar. */
export function personOptions(root: ParentNode): string[] {
  return optionElements(root).map((option) => lines(option).join(' | '));
}

/** Types into the person picker under `root`, answers the search that follows with these hits, and draws. */
export async function searchPeople(http: HttpTestingController, root: ParentNode, q: string, hits: SearchHit[]): Promise<void> {
  const box = personBox(root)!;
  box.value = q;
  box.dispatchEvent(new Event('input'));
  const request = await openRequest(http, (r) => r.url === '/api/search' && r.params.get('q') === q.trim() && r.params.get('kind') === 'person');
  request.flush({ kind: 'person', truncated: false, results: hits });
  TestBed.tick();
}

/** Clicks the first option of this name among those the person picker under `root` offers, once it can be taken. */
export async function choosePersonOption(root: ParentNode, name: string): Promise<void> {
  const option = await vi.waitFor(() => {
    TestBed.tick();
    const found = optionElements(root).find((o) => lines(o)[0] === name && o.getAttribute('aria-disabled') !== 'true');
    expect(found).toBeDefined();
    return found!;
  });
  option.click();
  TestBed.tick();
}

/** Searches the person picker under `root` and chooses the one hit the search answers with. */
export async function pickPerson(http: HttpTestingController, root: ParentNode, q: string, hit: SearchHit): Promise<void> {
  await searchPeople(http, root, q, [hit]);
  await choosePersonOption(root, hit.untrusted.nameAsWritten ?? unnamedPersonName);
}
