import { HttpTestingController } from '@angular/common/http/testing';
import { dayAndMonth, localToday } from '../core/dates';
import { CitationListItem, HomeFamilyView, SurnameOptionsResult } from '../core/models';
import { textOf } from './dialog';
import { openRequest } from './http';
import { personHit } from './person-picker';

/** A citation as the newest ones are listed. */
export function citationItem(citationId: string, sourceTitle: string, names: string[] = []): CitationListItem {
  return {
    citationId,
    sourceId: 's1',
    isPrivate: false,
    createdAt: '2026-12-01T00:00:00Z',
    date: null,
    personIds: [],
    untrusted: { sourceTitle, locator: null, names },
  };
}

/** Surnames as the people list's filter offers them, each with how many people have it. */
export function surnames(...counts: [surname: string, count: number][]): SurnameOptionsResult {
  return { surnames: counts.map(([surname, count]) => ({ count, untrusted: { surname } })) };
}

/** The family widget's answer when there is no family to show the reader. */
export const noFamily: HomeFamilyView = { kind: 'none', surname: null, asksWho: false, own: null, starting: null };

/** Answers what the home page asks first: whether the tree holds anyone or any citation. It holds a person unless it is `empty`. */
export async function answerEmptyCheck(http: HttpTestingController, { empty = false } = {}): Promise<void> {
  const people = empty ? [] : [personHit('p1', 'Juan Alagon')];
  (await openRequest(http, '/api/persons?limit=1')).flush({ kind: 'person', results: people, truncated: false });
  (await openRequest(http, '/api/citations?limit=1')).flush({ results: [], truncated: false });
}

const cards = (page: ParentNode) => Array.from(page.querySelectorAll<HTMLElement>('app-widget-card'));
const titleOf = (card: Element) => textOf(card.querySelector('h2')!);

/** The titles of the widgets drawn, in order. */
export function cardTitles(page: ParentNode): string[] {
  return cards(page).map(titleOf);
}

/** The card of the widget with this title. */
export function homeCard(page: ParentNode, title: string): HTMLElement {
  return cards(page).find((card) => titleOf(card) === title)!;
}

/** The title of the On this day widget's card, which names today. */
export function onThisDay(): string {
  return `On this day, ${dayAndMonth(localToday())}`;
}
