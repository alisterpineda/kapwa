import '../testing/layout';
import { Component } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Router, provideRouter } from '@angular/router';
import { commandItems, findButton, textOf } from '../testing/dialog';
import { cardTitles } from '../testing/home';
import { pendingRequest } from '../testing/http';
import { personHit } from '../testing/person-picker';
import { personInSlot, personSlots } from '../testing/person-slot';
import { signInAs } from '../testing/session';
import { HowRelatedWidget } from './how-related';

@Component({ template: '' })
class ElsewherePage {}

describe('HowRelatedWidget', () => {
  let http: HttpTestingController;
  let fixture: ComponentFixture<HowRelatedWidget>;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([{ path: 'persons/:personId/relationship', component: ElsewherePage }]),
      ],
    });
    http = TestBed.inject(HttpTestingController);
  });

  async function draw(): Promise<void> {
    await fixture.whenStable();
    fixture.detectChanges();
  }

  /** Draws the widget for a viewer who is the person with the ID, or who has not said who they are. */
  async function drawFor(personId?: string): Promise<HTMLElement> {
    signInAs('viewer', personId);
    fixture = TestBed.createComponent(HowRelatedWidget);
    await draw();
    return fixture.nativeElement as HTMLElement;
  }

  const slots = () => Array.from((fixture.nativeElement as HTMLElement).querySelectorAll<HTMLElement>('app-person-slot'));

  /** Puts the one person a search for their name finds in the slot. */
  async function fill(slot: HTMLElement, id: string, name: string): Promise<void> {
    const { open, search, pick } = personSlots(http, draw);
    await open(slot);
    await search(name, [personHit(id, name)]);
    await pick(name);
  }

  const answer = (kin: string | null, possibleMatchIds: string[] = []) => ({
    personId: 'p7', otherPersonId: 'p2', people: [], connections: kin ? [{ kin, possibleMatchIds }] : [], couples: [], possibleMatches: [] as object[], more: 0,
  });

  it('says what a picked person is to the reader, and compares two for anyone else', async () => {
    const mine = await drawFor('p7');
    expect(cardTitles(mine)).toEqual(['How are we related?']);
    expect(slots().length).toBe(1);
    expect(findButton(mine, 'Compare')).toBeUndefined();
    await fill(slots()[0], 'p2', 'Mabel Whitlock');
    expect(personInSlot(slots()[0])).toBe('Mabel Whitlock');
    (await pendingRequest(http, '/api/persons/p7/kinship?to=p2')).flush(answer("great-uncle's wife"));
    await draw();
    const said = mine.querySelector('a')!;
    expect(textOf(said)).toBe("Mabel Whitlock is your great-uncle's wife");
    expect(said.getAttribute('href')).toBe('/persons/p7/relationship?to=p2');
    fixture.destroy();

    const anyones = await drawFor();
    expect(cardTitles(anyones)).toEqual(['How are two people related?']);
    expect(slots().length).toBe(2);
    await fill(slots()[1], 'p2', 'Mabel Whitlock');
    findButton(anyones, 'Compare')!.click();
    await draw();
    expect(textOf(anyones)).toContain('Choose two people.');
    expect(TestBed.inject(Router).url).toBe('/');
    await fill(slots()[0], 'p1', 'Nora Ellis');
    expect(textOf(anyones)).not.toContain('Choose two people.');
    findButton(anyones, 'Compare')!.click();
    await draw();
    expect(TestBed.inject(Router).url).toBe('/persons/p1/relationship?to=p2');
    http.expectNone((r) => r.url.endsWith('/kinship'));
  });

  it('says possibly when what the person is to the reader rests on a match', async () => {
    const el = await drawFor('p7');
    await fill(slots()[0], 'p2', 'Mabel Whitlock');
    (await pendingRequest(http, '/api/persons/p7/kinship?to=p2')).flush(answer('grandmother', ['m1']));
    await draw();

    expect(textOf(el.querySelector('a')!)).toBe('Mabel Whitlock is possibly your grandmother');
  });

  it('says that the person may be the reader', async () => {
    const el = await drawFor('p7');
    await fill(slots()[0], 'p2', 'Mabel Whitlock');
    const possibleMatches = [{ possibleMatchId: 'm1', personId: 'p7', otherPersonId: 'p2' }];
    (await pendingRequest(http, '/api/persons/p7/kinship?to=p2')).flush({ ...answer(null), possibleMatches });
    await draw();

    const name = el.querySelector('a')!;
    expect(textOf(name)).toBe('Mabel Whitlock');
    expect(name.getAttribute('href')).toBe('/persons/p7/relationship?to=p2');
    expect(textOf(name.parentElement!)).toBe('Mabel Whitlock is possibly the same person as you.');
  });

  it('never offers the reader themselves, nor the person in the other slot', async () => {
    await drawFor('p7');
    await personSlots(http, draw).open(slots()[0]);
    expect(commandItems()).toEqual([]);
    await personSlots(http, draw).search('Whit', [personHit('p7', 'Clara Whitfield'), personHit('p2', 'Mabel Whitlock')]);
    expect(commandItems().map(textOf)).toEqual(['Mabel Whitlock']);
    fixture.destroy();

    await drawFor();
    await fill(slots()[0], 'p1', 'Nora Ellis');
    await personSlots(http, draw).open(slots()[1]);
    await personSlots(http, draw).search('No', [personHit('p1', 'Nora Ellis'), personHit('p3', 'Noel Hale')]);
    expect(commandItems().map(textOf)).toEqual(['Noel Hale']);
  });

  it('says when there is no relationship or it could not be worked out, and drops the answer to an earlier pick', async () => {
    const el = await drawFor('p7');
    await fill(slots()[0], 'p2', 'Mabel Whitlock');
    const earlier = await pendingRequest(http, '/api/persons/p7/kinship?to=p2');
    await fill(slots()[0], 'p3', 'Mabel Hale');
    expect(earlier.cancelled).toBe(true);
    (await pendingRequest(http, '/api/persons/p7/kinship?to=p3')).flush(answer(null));
    await draw();
    expect(textOf(el)).toContain('No relationship found with Mabel Hale.');
    expect(el.querySelector('a')).toBeNull();

    await fill(slots()[0], 'p4', 'Rose Hale');
    (await pendingRequest(http, '/api/persons/p7/kinship?to=p4')).flush(null, { status: 500, statusText: 'Server Error' });
    await draw();
    expect(textOf(el)).toContain("Could not work out how you're related.");
    expect(textOf(el)).not.toContain('No relationship found');
  });
});
