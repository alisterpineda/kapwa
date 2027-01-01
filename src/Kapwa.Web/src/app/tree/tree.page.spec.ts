import '../testing/layout';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { RouterTestingHarness } from '@angular/router/testing';
import { HlmSidebarService } from '@spartan-ng/helm/sidebar';
import { vi } from 'vitest';
import { TreePage } from './tree.page';
import { PanZoom } from './pan-zoom';
import { DescendantsView, PedigreeSlotView, PedigreeView, PersonView } from '../core/models';
import { dialogDrawn, findButton } from '../testing/dialog';
import { signInAs } from '../testing/session';
import { pendingRequest } from '../testing/http';
import { possibleMatchView } from '../testing/person';
import { descendant, spouseCouple, throughMatch } from '../testing/tree';
import { missingRecordNotice } from '../testing/missing-record';
import { personHit, pickPerson } from '../testing/person-picker';

function slot(number: number, personId: string, name: string | null, extra: Partial<PedigreeSlotView> = {}): PedigreeSlotView {
  return { number, personId, sex: number % 2 === 0 ? 'male' : 'female', moreParents: 0, untrusted: { nameAsWritten: name }, ...extra };
}


function pedigree(rootPersonId: string, rootName: string): PedigreeView {
  return {
    rootPersonId,
    slots: [
      slot(1, rootPersonId, rootName),
      slot(2, 'p2', 'Father Name', { parentsBeyond: false }),
      slot(3, 'p3', 'Mother Name', { moreParents: 1 }),
      slot(4, 'p4', 'Paternal Grandfather', { parentsBeyond: true }),
      slot(5, 'p5', 'Paternal Grandmother'),
    ],
  };
}

function descendants(rootPersonId: string, rootName: string): DescendantsView {
  return {
    rootPersonId,
    root: descendant(rootPersonId, [
      {
        ...spouseCouple,
        coParents: [{ personId: 'w1', sex: 'female', untrusted: { nameAsWritten: 'First Wife' } }],
        children: [descendant('c1', [], true, 'Child One')],
      },
      { kind: 'unrecorded', coParents: [], children: [descendant('c2', [], false, 'Child Two')] },
    ], false, rootName),
  };
}

describe('TreePage', () => {
  let http: HttpTestingController;
  const isMobile = signal(false);

  beforeEach(() => {
    isMobile.set(false);
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: HlmSidebarService, useValue: { isMobile } },
        provideRouter([
          { path: 'persons/:personId/tree', component: TreePage },
        ]),
      ],
    });
    http = TestBed.inject(HttpTestingController);
    signInAs('editor');
  });

  async function answerRoot(id = 'p1', name = 'Root Name', tree = { pedigree: pedigree(id, name), descendants: descendants(id, name) }) {
    (await pendingRequest(http, `/api/persons/${id}/pedigree?generations=3`)).flush(tree.pedigree);
    (await pendingRequest(http, `/api/persons/${id}/descendants?generations=1`)).flush(tree.descendants);
  }

  async function open(url = '/persons/p1/tree'): Promise<{ harness: RouterTestingHarness; el: HTMLElement }> {
    const harness = await RouterTestingHarness.create(url);
    await answerRoot();
    await settle(harness);
    return { harness, el: harness.routeNativeElement as HTMLElement };
  }

  async function settle(harness: RouterTestingHarness): Promise<void> {
    await harness.fixture.whenStable();
    harness.detectChanges();
  }

  const node = (el: HTMLElement, key: string) => el.querySelector<HTMLElement>(`.tree-node[data-key="${key}"]`);
  const atSlot = (el: HTMLElement, slotId: string) => el.querySelector<HTMLElement>(`.tree-node[data-slot="${slotId}"]`);
  const toggle = (el: HTMLElement, key: string, direction: string) =>
    node(el, key)!.querySelector<HTMLButtonElement>(`.tree-toggle[data-direction="${direction}"]`)!;
  const url = () => TestBed.inject(Router).url;
  const resetButton = (el: HTMLElement) => Array.from(el.querySelectorAll('button')).find((b) => b.textContent?.trim() === 'Reset branches');

  /** The card a click on a box opens, drawn outside the page. */
  const card = () => document.body.querySelector<HTMLElement>('.tree-card');
  const inCard = (text: string) => Array.from(card()!.querySelectorAll<HTMLElement>('a, button')).find((b) => b.textContent?.trim() === text);
  const closeCards = () => document.body.querySelectorAll('.cdk-overlay-container').forEach((c) => (c.innerHTML = ''));

  async function openCard(harness: RouterTestingHarness, box: HTMLElement): Promise<void> {
    box.querySelector<HTMLButtonElement>('app-tree-box button')!.click();
    await vi.waitFor(() => {
      harness.detectChanges();
      expect(card()).not.toBeNull();
    });
  }

  it('draws the root and its ancestors, and offers to add parents beside each person with none', async () => {
    const { el } = await open();
    expect(el.querySelector('h1')?.textContent).toContain('Tree of Root Name');
    for (const [slotId, name] of [['1', 'Root Name'], ['2', 'Father Name'], ['3', 'Mother Name'], ['4', 'Paternal Grandfather'], ['5', 'Paternal Grandmother']]) {
      expect(atSlot(el, slotId)?.querySelector('app-tree-box button')?.textContent).toContain(name);
    }
    expect(atSlot(el, '2')!.querySelector('app-tree-box button')?.getAttribute('aria-label')).toBe('Father of Root Name: Father Name');
    expect(atSlot(el, '6')?.textContent?.trim()).toBe('Add parents');
    expect(atSlot(el, '6')!.querySelector('button')!.getAttribute('aria-label')).toBe('Add parents of Mother Name');
    expect(atSlot(el, '7')).toBeNull();
    expect(atSlot(el, '10')?.querySelector('button')?.getAttribute('aria-label')).toBe('Add parents of Paternal Grandmother');
    expect(atSlot(el, '11')).toBeNull();
    expect(atSlot(el, '8')).toBeNull();
    expect(atSlot(el, '9')).toBeNull();
    const more = Array.from(atSlot(el, '3')!.querySelectorAll('a')).find((a) => a.textContent?.includes('more'));
    expect(more?.getAttribute('href')).toBe('/persons/p3');
  });

  it("goes to the kept person's tree when a merged person's tree is opened", async () => {
    const harness = await RouterTestingHarness.create('/persons/p1/tree?up=p2');
    await answerRoot('p1', 'Root Name', { pedigree: pedigree('p7', 'Kept Name'), descendants: descendants('p7', 'Kept Name') });

    await vi.waitFor(() => expect(url()).toBe('/persons/p7/tree'));
    await answerRoot('p7', 'Kept Name');
    await settle(harness);
    expect((harness.routeNativeElement as HTMLElement).querySelector('h1')!.textContent).toContain('Tree of Kept Name');
  });

  it('offers a viewer no way to add parents', async () => {
    signInAs('viewer');
    const { el } = await open();
    expect(el.querySelector('.tree-add')).toBeNull();
    expect(atSlot(el, '6')).toBeNull();
    expect(el.querySelectorAll('path[stroke-dasharray]').length).toBe(0);
  });

  it('draws each box with a photo, life years, birthplace and sex', async () => {
    const harness = await RouterTestingHarness.create('/persons/p1/tree');
    await answerRoot('p1', 'Eleuterio Alagon', {
      pedigree: {
        rootPersonId: 'p1',
        slots: [
          { ...slot(1, 'p1', 'Eleuterio Alagon'), sex: 'male' },
          {
            ...slot(2, 'p2', 'Antonio Alagon'),
            life: { birth: { normalized: 'abt 1891', sortDate: '1891-01-01', qualifier: 'about', calendar: 'gregorian' }, death: null },
            birthPlace: { name: 'Maribojoc' },
            photoKey: 'k2',
          },
          slot(3, 'p3', 'Aleja Ramasola'),
        ],
      },
      descendants: { rootPersonId: 'p1', root: descendant('p1', [], false, 'Eleuterio Alagon') },
    });
    await settle(harness);
    const el = harness.routeNativeElement as HTMLElement;

    const father = atSlot(el, '2')!.querySelector<HTMLElement>('.tree-box')!;
    expect(father.textContent).toContain('Born about 1891 · Maribojoc');
    expect(father.querySelector('img')?.getAttribute('src')).toBe('/api/persons/p2/photo/k2');
    expect(father.classList.contains('border-l-sky-600/50')).toBe(true);
    expect(father.querySelector('button')?.getAttribute('aria-label')).toBe('Father of Eleuterio Alagon: Antonio Alagon, born about 1891');
    const mother = atSlot(el, '3')!.querySelector<HTMLElement>('.tree-box')!;
    expect(mother.querySelector('.tree-life')).toBeNull();
    expect(mother.classList.contains('border-l-rose-600/50')).toBe(true);
    expect(mother.querySelector('img')).toBeNull();
    expect(mother.textContent).toContain('AR');
    expect(el.querySelector('a[aria-label^="Open"]')).toBeNull();
  });

  it('draws narrower boxes on a phone, with neither photo nor birthplace, and siblings by name alone', async () => {
    isMobile.set(true);
    const born = { birth: { normalized: '1891', sortDate: '1891-01-01', qualifier: 'exact', calendar: 'gregorian' }, death: null };
    const harness = await RouterTestingHarness.create('/persons/p1/tree?siblings=p1');
    await answerRoot('p1', 'Root Name', {
      pedigree: {
        rootPersonId: 'p1',
        slots: [
          slot(1, 'p1', 'Root Name', { siblings: 1 }),
          slot(2, 'p2', 'Father Name', { life: born, birthPlace: { name: 'Maribojoc' }, photoKey: 'k2' }),
          slot(3, 'p3', 'Mother Name', { life: born, moreParents: 1 }),
        ],
      },
      descendants: { rootPersonId: 'p1', root: descendant('p1', [], false, 'Root Name') },
    });
    (await pendingRequest(http, '/api/persons/p1/tree-siblings')).flush({
      personId: 'p1',
      children: [
        { personId: 's1', sex: 'female', untrusted: { nameAsWritten: 'Older Sister' }, life: born },
        { personId: 'p1', sex: 'male', untrusted: { nameAsWritten: 'Root Name' } },
      ],
    });
    await settle(harness);
    const el = harness.routeNativeElement as HTMLElement;
    const father = atSlot(el, '2')!;
    expect(father.style.width).toBe('144px');
    expect(father.querySelector('app-person-avatar')).toBeNull();
    expect(father.querySelector('.tree-life')?.textContent).toBe('Born 1891');
    // The link to a third parent takes the line the years would.
    expect(atSlot(el, '3')!.querySelector('.tree-life')).toBeNull();
    expect(atSlot(el, '3')!.querySelector('a')?.textContent).toBe('+1 more');
    expect(node(el, 'sibling:1:s1')!.textContent?.trim()).toBe('Older Sister');

    // Turned on its side, the same tree has the wide boxes, centred on the root again.
    const inView = giveViewport(el);
    isMobile.set(false);
    await settle(harness);
    expect(inView(node(el, 'root')!)).toMatchObject({ x: 400, y: 200 });
    expect(atSlot(el, '2')!.style.width).toBe('256px');
    expect(atSlot(el, '2')!.querySelector('.tree-life')?.textContent).toBe('Born 1891 · Maribojoc');
    expect(node(el, 'sibling:1:s1')!.textContent).toContain('b. 1891');
  });

  it("shows a partner's name and years only", async () => {
    const harness = await RouterTestingHarness.create('/persons/p1/tree');
    await answerRoot('p1', 'Root Name', {
      pedigree: pedigree('p1', 'Root Name'),
      descendants: {
        rootPersonId: 'p1',
        root: descendant('p1', [
          {
            kind: 'couple',
            couple: {
              relation: 'spouse',
              marks: [
                { factId: 'm1', type: 'marriage', date: { normalized: '1914-11-17', sortDate: '1914-11-17', qualifier: 'exact', calendar: 'gregorian' }, untrusted: { kind: 'civil' } },
                { factId: 'd1', type: 'divorce', date: { normalized: '1930', sortDate: '1930-01-01', qualifier: 'exact', calendar: 'gregorian' }, untrusted: { kind: null } },
              ],
            },
            coParents: [
              {
                personId: 'w1',
                sex: 'female',
                untrusted: { nameAsWritten: 'First Wife' },
                life: { birth: { normalized: '1895', sortDate: '1895-01-01', qualifier: 'exact', calendar: 'gregorian' }, death: null },
              },
            ],
            children: [descendant('c1', [], false, 'Child One')],
          },
          { kind: 'coParents', coParents: [{ personId: 'm2', sex: 'female', untrusted: { nameAsWritten: 'Other Mother' } }], children: [descendant('c2', [], false, 'Child Two')] },
        ], false, 'Root Name'),
      },
    });
    await settle(harness);
    const el = harness.routeNativeElement as HTMLElement;

    const wife = node(el, 'partner:0.0.0')!;
    const wifeBox = wife.querySelector<HTMLElement>('.tree-box')!;
    expect(wifeBox.textContent).toContain('First Wife');
    expect(wifeBox.textContent).toContain('Born 1895');
    expect(wifeBox.classList.contains('border-l-rose-600/50')).toBe(true);
    const coParent = node(el, 'partner:0.1.0')!.querySelector<HTMLElement>('.tree-box')!;
    expect(coParent.textContent).toContain('Other Mother');
    expect(coParent.textContent).not.toContain('Co-parent');
    expect(wife.style.height).toBe(node(el, 'root')!.style.height);
  });

  it("draws each family's other parent as a box under the person", async () => {
    const { el } = await open();
    const wife = node(el, 'partner:0.0.0')!;
    expect(wife.querySelector('app-tree-box button')?.getAttribute('aria-label')).toBe('Spouse of Root Name: First Wife');
    expect(node(el, 'unrecorded:0.1')?.textContent?.trim()).toBe('Other parent not recorded');
    expect(el.querySelector('.tree-family')).toBeNull();
    const child = node(el, 'down:0.0.0')!;
    expect(child.querySelector('app-tree-box button')?.getAttribute('aria-label')).toBe('Child of Root Name: Child One');
    expect(parseFloat(child.style.left)).toBeLessThan(parseFloat(node(el, 'root')!.style.left));
    expect(node(el, 'down:0.1.0')!.querySelector('.tree-toggle')).toBeNull();
  });

  it("opens a card on a click with the way to the person's page and to centre the tree on them", async () => {
    const { harness, el } = await open();
    await openCard(harness, node(el, 'partner:0.0.0')!);
    expect(card()!.querySelector('h2')?.textContent?.trim()).toBe('First Wife');
    expect(inCard('Person page')?.getAttribute('href')).toBe('/persons/w1');
    expect(inCard('Centre tree here')).toBeDefined();
    closeCards();

    await openCard(harness, node(el, 'root')!);
    expect(inCard('Person page')?.getAttribute('href')).toBe('/persons/p1');
    expect(inCard('Centre tree here')).toBeUndefined();
    closeCards();
  });

  /**
   * Gives the tree's viewport the 800 by 400 size and the scroll jsdom has no layout for, scrolled far from the start.
   * Returns where a box's centre is in it, at zoom 1 with nothing over its top, the content starting three quarters
   * of the viewport in.
   */
  function giveViewport(el: HTMLElement): (box: HTMLElement) => { x: number; y: number; right: number } {
    const viewport = el.querySelector<HTMLElement>('.tree-viewport')!;
    let left = 2000;
    let top = 2000;
    Object.defineProperties(viewport, {
      clientWidth: { value: 800, configurable: true },
      clientHeight: { value: 400, configurable: true },
      scrollLeft: { get: () => left, set: (v: number) => (left = v), configurable: true },
      scrollTop: { get: () => top, set: (v: number) => (top = v), configurable: true },
    });
    return (box) => ({
      x: 600 + parseFloat(box.style.left) + parseFloat(box.style.width) / 2 - left,
      y: 300 + parseFloat(box.style.top) + parseFloat(box.style.height) / 2 - top,
      right: 600 + parseFloat(box.style.left) + parseFloat(box.style.width) - left,
    });
  }

  /** Scrolls the viewport `giveViewport` sized so the centre of `box` is at `at`. */
  function scrollBoxTo(el: HTMLElement, box: HTMLElement, at: { x: number; y: number }): void {
    const viewport = el.querySelector<HTMLElement>('.tree-viewport')!;
    viewport.scrollLeft = 600 + parseFloat(box.style.left) + parseFloat(box.style.width) / 2 - at.x;
    viewport.scrollTop = 300 + parseFloat(box.style.top) + parseFloat(box.style.height) / 2 - at.y;
  }

  const greatGrandparents = {
    rootPersonId: 'p4',
    slots: [slot(1, 'p4', 'Paternal Grandfather'), slot(2, 'p8', 'Great Grandfather'), slot(3, 'p9', 'Great Grandmother')],
  };
  const grandchildren = {
    rootPersonId: 'c1',
    root: descendant('c1', [{ kind: 'unrecorded', coParents: [], children: [descendant('g1', [], false, 'Grandchild')] }], false, 'Child One'),
  };

  it('centres the root once the branches the URL opens have arrived', async () => {
    const harness = await RouterTestingHarness.create('/persons/p1/tree?up=p1,p2,p3,p4');
    await answerRoot();
    const el = harness.routeNativeElement as HTMLElement;
    await vi.waitFor(() => {
      harness.detectChanges();
      expect(el.querySelector('.tree-viewport')).not.toBeNull();
    });
    const inView = giveViewport(el);
    (await pendingRequest(http, '/api/persons/p4/pedigree?generations=2')).flush({
      rootPersonId: 'p4',
      slots: [slot(1, 'p4', 'Paternal Grandfather'), slot(2, 'p8', 'Great Grandfather')],
    });
    await settle(harness);
    expect(atSlot(el, '8')).not.toBeNull();
    expect(inView(node(el, 'root')!)).toMatchObject({ x: 400, y: 200 });
  });

  it('keeps the box whose branch opens or closes where it was in the view', async () => {
    const { harness, el } = await open();
    const inViewport = giveViewport(el);
    const box = () => node(el, 'up:4')!;
    // At the left margin, so the box and the branch it opens fill the width of the view exactly.
    scrollBoxTo(el, box(), { x: 24 + 128, y: 200 });
    const inView = () => inViewport(box());
    const before = inView();
    const placed = box().style.top;

    toggle(el, 'up:4', 'up').click();
    (await pendingRequest(http, '/api/persons/p4/pedigree?generations=2')).flush(greatGrandparents);
    await settle(harness);
    expect(atSlot(el, '8')).not.toBeNull();
    expect(box().style.top).not.toBe(placed);
    expect(inView()).toEqual(before);

    toggle(el, 'up:4', 'up').click();
    await settle(harness);
    expect(atSlot(el, '8')).toBeNull();
    expect(box().style.top).toBe(placed);
    expect(inView()).toEqual(before);
  });

  it('slides a branch that opens past the edge of the view into it, keeping the box that opened it in view', async () => {
    // A viewer has no buttons to add parents, so the branch is one column, which fits beside the box.
    signInAs('viewer');
    const { harness, el } = await open();
    const inView = giveViewport(el);
    const box = () => node(el, 'up:4')!;
    scrollBoxTo(el, box(), { x: 600, y: 200 });

    toggle(el, 'up:4', 'up').click();
    (await pendingRequest(http, '/api/persons/p4/pedigree?generations=2')).flush(greatGrandparents);
    await settle(harness);
    // The farthest of what arrived, the great grandfather, comes in to the margin.
    const rights = Array.from(el.querySelectorAll<HTMLElement>('.tree-node')).map((n) => inView(n).right);
    expect(Math.max(...rights)).toBe(inView(atSlot(el, '8')!).right);
    expect(inView(atSlot(el, '8')!).right).toBe(800 - 24);
    expect(inView(box()).x).toBeGreaterThan(0);
    expect(inView(box()).y).toBe(200);
  });

  it('shows and hides the siblings of someone whose parents are drawn, as rows the URL lists', async () => {
    const tree = { pedigree: pedigree('p1', 'Root Name'), descendants: descendants('p1', 'Root Name') };
    tree.pedigree.slots = tree.pedigree.slots.map((s) => (s.number === 1 ? { ...s, siblings: 2 } : s.number === 4 ? { ...s, siblings: 1 } : s));
    const harness = await RouterTestingHarness.create('/persons/p1/tree');
    await answerRoot('p1', 'Root Name', tree);
    await settle(harness);
    const el = harness.routeNativeElement as HTMLElement;
    const siblings = () => toggle(el, 'root', 'siblings');
    expect(siblings().textContent?.trim()).toBe('Show 2 siblings');
    expect(siblings().getAttribute('aria-label')).toBe('Show 2 siblings of Root Name');
    expect(siblings().getAttribute('aria-expanded')).toBe('false');
    // The grandfather has a sibling, and no parent drawn to hang them from.
    expect(node(el, 'up:4')!.querySelector('.tree-toggle[data-direction="siblings"]')).toBeNull();

    siblings().click();
    await settle(harness);
    expect(url()).toBe('/persons/p1/tree?siblings=p1');
    expect(siblings().classList).toContain('animate-pulse');
    (await pendingRequest(http, '/api/persons/p1/tree-siblings')).flush({
      personId: 'p1',
      children: [
        { personId: 's1', sex: 'female', untrusted: { nameAsWritten: 'Older Sister' } },
        { personId: 'p1', sex: 'male', untrusted: { nameAsWritten: 'Root Name' } },
        { personId: 's2', sex: 'male', untrusted: { nameAsWritten: 'Younger Brother' } },
      ],
    });
    await settle(harness);
    expect(siblings().textContent?.trim()).toBe('Hide siblings');
    expect(siblings().getAttribute('aria-label')).toBe('Hide siblings of Root Name');
    expect(siblings().getAttribute('aria-expanded')).toBe('true');
    const older = node(el, 'sibling:1:s1')!;
    const younger = node(el, 'sibling:1:s2')!;
    expect(older.querySelector('button')!.getAttribute('aria-label')).toBe('Sibling of Root Name: Older Sister');
    expect(older.querySelector('.tree-sibling')!.textContent?.trim()).toBe('Older Sister');
    expect(parseFloat(younger.style.top)).toBeLessThan(parseFloat(node(el, 'root')!.style.top));
    // All of them over the root, the oldest on top.
    expect(parseFloat(younger.style.top)).toBeGreaterThan(parseFloat(older.style.top));
    expect(resetButton(el)).toBeDefined();

    // A row opens the card a box opens.
    older.querySelector<HTMLButtonElement>('button')!.click();
    await settle(harness);
    expect(card()?.querySelector('h2')?.textContent).toBe('Older Sister');

    // Hiding the root's parents takes the rows and their toggle with them, and showing them brings both back.
    toggle(el, 'root', 'up').click();
    await settle(harness);
    expect(node(el, 'sibling:1:s1')).toBeNull();
    expect(node(el, 'root')!.querySelector('.tree-toggle[data-direction="siblings"]')).toBeNull();
    toggle(el, 'root', 'up').click();
    await settle(harness);
    expect(node(el, 'sibling:1:s1')).not.toBeNull();

    siblings().click();
    await settle(harness);
    expect(node(el, 'sibling:1:s1')).toBeNull();
    expect(url()).not.toContain('siblings');

    resetButton(el)!.click();
    await settle(harness);
    expect(url()).toBe('/persons/p1/tree');
  });

  it('first shows the parents, grandparents and children, each box with parents or children having a toggle', async () => {
    const { el } = await open();
    expect(url()).toBe('/persons/p1/tree');
    expect(toggle(el, 'root', 'up').getAttribute('aria-label')).toBe('Hide parents of Root Name');
    // The root's two families have one each.
    expect(node(el, 'root')!.querySelector('.tree-toggle[data-direction="down"]')).toBeNull();
    expect(toggle(el, 'partner:0.0.0', 'down').getAttribute('aria-label')).toBe('Hide children of Root Name and First Wife');
    expect(toggle(el, 'unrecorded:0.1', 'down').getAttribute('aria-label')).toBe('Hide children of Root Name with no other parent recorded');
    expect(toggle(el, 'up:2', 'up').getAttribute('aria-label')).toBe('Hide parents of Father Name');
    expect(toggle(el, 'up:4', 'up').getAttribute('aria-label')).toBe('Show parents of Paternal Grandfather');
    expect(toggle(el, 'down:0.0.0', 'down').getAttribute('aria-label')).toBe('Show children of Child One');
    // No one with no parents or no children has one.
    expect(node(el, 'up:3')!.querySelector('.tree-toggle')).toBeNull();
    expect(node(el, 'up:5')!.querySelector('.tree-toggle')).toBeNull();
    expect(node(el, 'down:0.1.0')!.querySelector('.tree-toggle')).toBeNull();
    expect(resetButton(el)).toBeUndefined();
  });

  it('opens and closes a branch upward one generation at a time, listing everyone open in the URL', async () => {
    const { harness, el } = await open();
    const button = toggle(el, 'up:4', 'up');
    expect(button.getAttribute('aria-expanded')).toBe('false');
    button.click();
    const request = await pendingRequest(http, '/api/persons/p4/pedigree?generations=2');
    expect(url()).toBe('/persons/p1/tree?up=p1,p2,p3,p4');
    request.flush({ rootPersonId: 'p4', slots: [slot(1, 'p4', 'Paternal Grandfather'), slot(2, 'p8', 'Great Grandfather', { parentsBeyond: true })] });
    await settle(harness);

    expect(atSlot(el, '8')?.textContent).toContain('Great Grandfather');
    expect(toggle(el, 'up:4', 'up').getAttribute('aria-expanded')).toBe('true');
    expect(toggle(el, 'up:8', 'up').getAttribute('aria-label')).toBe('Show parents of Great Grandfather');
    expect(atSlot(el, '9')?.textContent?.trim()).toBe('Add mother');

    toggle(el, 'up:4', 'up').click();
    await settle(harness);
    expect(url()).toBe('/persons/p1/tree?up=p1,p2,p3');
    expect(atSlot(el, '8')).toBeNull();
    expect(atSlot(el, '9')).toBeNull();
    http.verify();
  });

  it('closes a branch the tree first showed, and brings back what was open in it when it opens again', async () => {
    const { harness, el } = await open('/persons/p1/tree?up=p1,p2,p3,p4');
    (await pendingRequest(http, '/api/persons/p4/pedigree?generations=2')).flush(greatGrandparents);
    await settle(harness);
    expect(atSlot(el, '8')).not.toBeNull();

    toggle(el, 'up:2', 'up').click();
    await settle(harness);
    expect(url()).toBe('/persons/p1/tree?up=p1,p3,p4');
    expect(toggle(el, 'up:2', 'up').getAttribute('aria-label')).toBe('Show parents of Father Name');
    expect(atSlot(el, '4')).toBeNull();
    expect(atSlot(el, '5')).toBeNull();
    expect(atSlot(el, '8')).toBeNull();
    expect(atSlot(el, '3')).not.toBeNull();

    toggle(el, 'up:2', 'up').click();
    await settle(harness);
    expect(url()).toBe('/persons/p1/tree?up=p1,p3,p4,p2');
    expect(atSlot(el, '4')).not.toBeNull();
    expect(atSlot(el, '8')?.textContent).toContain('Great Grandfather');
    http.verify();
  });

  it('shows no ancestors or descendants when the URL lists no one open, and the first branches again on Reset', async () => {
    const { harness, el } = await open('/persons/p1/tree?down=');
    toggle(el, 'root', 'up').click();
    await settle(harness);
    expect(url()).toBe('/persons/p1/tree?down=&up=p2,p3');
    expect(el.querySelectorAll('.tree-node').length).toBe(1);
    expect(toggle(el, 'root', 'up').getAttribute('aria-label')).toBe('Show parents of Root Name');
    expect(toggle(el, 'root', 'down').getAttribute('aria-label')).toBe('Show children of Root Name');

    resetButton(el)!.click();
    await settle(harness);
    expect(url()).toBe('/persons/p1/tree');
    expect(resetButton(el)).toBeUndefined();
    expect(atSlot(el, '4')).not.toBeNull();
    expect(node(el, 'down:0.0.0')).not.toBeNull();
    expect(node(el, 'partner:0.0.0')).not.toBeNull();
  });

  it("hides one family's children at a time, keeping the other parent and what is open below, and lists the closed in the URL", async () => {
    const { harness, el } = await open('/persons/p1/tree?down=p1,c1');
    (await pendingRequest(http, '/api/persons/c1/descendants?generations=1')).flush(grandchildren);
    await settle(harness);
    expect(node(el, 'down:0.0.0.0.0')).not.toBeNull();

    toggle(el, 'partner:0.0.0', 'down').click();
    await settle(harness);
    expect(url()).toBe('/persons/p1/tree?down=p1,c1&closed=p1.w1');
    expect(node(el, 'down:0.0.0')).toBeNull();
    expect(node(el, 'partner:0.0.0')).not.toBeNull();
    expect(node(el, 'down:0.1.0')).not.toBeNull();
    expect(toggle(el, 'partner:0.0.0', 'down').getAttribute('aria-label')).toBe('Show children of Root Name and First Wife');
    expect(toggle(el, 'partner:0.0.0', 'down').getAttribute('aria-expanded')).toBe('false');
    expect(toggle(el, 'partner:0.0.0', 'down').classList).not.toContain('animate-pulse');

    toggle(el, 'unrecorded:0.1', 'down').click();
    await settle(harness);
    expect(url()).toBe('/persons/p1/tree?down=p1,c1&closed=p1.w1,p1');
    expect(node(el, 'down:0.1.0')).toBeNull();

    toggle(el, 'partner:0.0.0', 'down').click();
    await settle(harness);
    toggle(el, 'unrecorded:0.1', 'down').click();
    await settle(harness);
    expect(url()).toBe('/persons/p1/tree?down=p1,c1');
    expect(node(el, 'down:0.0.0.0.0')).not.toBeNull();
    http.verify();
  });

  it("moves the focus to the first family's toggle when someone with several families opens", async () => {
    const { harness, el } = await open();
    document.body.append(harness.fixture.nativeElement);
    const button = toggle(el, 'down:0.0.0', 'down');
    button.focus();
    button.click();
    (await pendingRequest(http, '/api/persons/c1/descendants?generations=1')).flush({
      rootPersonId: 'c1',
      root: descendant('c1', [
        { ...spouseCouple, coParents: [{ personId: 'x', sex: 'female', untrusted: { nameAsWritten: 'Childless Wife' } }], children: [] },
        {
          kind: 'coParents',
          coParents: ['y', 'z'].map((id) => ({ personId: id, sex: 'female', untrusted: { nameAsWritten: `Parent ${id}` } })),
          children: [descendant('g1', [], false, 'Grandchild')],
        },
      ], false, 'Child One'),
    });
    await settle(harness);
    expect(button.isConnected).toBe(false);
    const family = toggle(el, 'partner:0.0.0.1.0', 'down');
    expect(family.getAttribute('aria-label')).toBe('Hide children of Child One, Parent y and Parent z');
    expect(document.activeElement).toBe(family);

    // The family's own toggle stays, and so does the focus.
    family.click();
    await settle(harness);
    expect(document.activeElement).toBe(toggle(el, 'partner:0.0.0.1.0', 'down'));
  });

  it('draws the closed families a link lists, and opens them again on Reset', async () => {
    const { harness, el } = await open('/persons/p1/tree?closed=p1.w1');
    expect(node(el, 'down:0.0.0')).toBeNull();
    expect(node(el, 'down:0.1.0')).not.toBeNull();
    resetButton(el)!.click();
    await settle(harness);
    expect(url()).toBe('/persons/p1/tree');
    expect(node(el, 'down:0.0.0')).not.toBeNull();
  });

  it('opens a branch downward and restores both directions from the URL', async () => {
    const harness = await RouterTestingHarness.create('/persons/p1/tree?up=p1,p2,p3,p4&down=p1,c1');
    await answerRoot();
    (await pendingRequest(http, '/api/persons/p4/pedigree?generations=2')).flush({ rootPersonId: 'p4', slots: [slot(1, 'p4', 'Paternal Grandfather'), slot(3, 'p9', 'Upper')] });
    (await pendingRequest(http, '/api/persons/c1/descendants?generations=1')).flush(grandchildren);
    await settle(harness);
    const el = harness.routeNativeElement as HTMLElement;
    expect(atSlot(el, '9')?.textContent).toContain('Upper');
    expect(node(el, 'down:0.0.0.0.0')?.textContent).toContain('Grandchild');
    expect(toggle(el, 'down:0.0.0', 'down').getAttribute('aria-label')).toBe('Hide children of Child One');

    toggle(el, 'down:0.0.0', 'down').click();
    await settle(harness);
    expect(url()).toBe('/persons/p1/tree?up=p1,p2,p3,p4&down=p1');
    expect(node(el, 'down:0.0.0.0.0')).toBeNull();
  });

  it('says when a branch could not be read, and reads it again on a click', async () => {
    const { harness, el } = await open();
    toggle(el, 'down:0.0.0', 'down').click();
    (await pendingRequest(http, '/api/persons/c1/descendants?generations=1')).flush('down', { status: 500, statusText: 'Server Error' });
    await settle(harness);
    expect(toggle(el, 'down:0.0.0', 'down').getAttribute('aria-label')).toBe('Could not load the children of Child One. Try again.');
    toggle(el, 'down:0.0.0', 'down').click();
    (await pendingRequest(http, '/api/persons/c1/descendants?generations=1')).flush(grandchildren);
    await settle(harness);
    expect(node(el, 'down:0.0.0.0.0')?.textContent).toContain('Grandchild');
  });

  /** The parts of a person read that the card uses. */
  const details = (extra: Partial<PersonView>): PersonView => ({
    id: 'p2', sex: 'male', untrusted: { notes: null }, lifeStatus: null, version: 1, names: [], facts: [], relationships: [], externalIds: [], namedIn: [], photo: null, couples: [], associations: [], possibleMatches: [], masked: false, ...extra,
  });
  const answerCard = async (harness: RouterTestingHarness, id: string, view: PersonView) => {
    (await pendingRequest(http, `/api/persons/${id}`)).flush(view);
    await settle(harness);
  };

  it("fills the card with the person's life in full, leaving their family to the tree", async () => {
    const { harness, el } = await open();
    await openCard(harness, atSlot(el, '2')!);
    expect(card()!.querySelector('.tree-card-loading')).not.toBeNull();
    await answerCard(harness, 'p2', details({
      facts: [
        { id: 'b', type: 'birth', kind: 'event', date: { normalized: '14 May 1854', sortDate: '1854-05-14', qualifier: 'exact', calendar: 'gregorian' }, untrusted: { value: null, notes: null }, participants: [], order: 0, unsourced: false, citations: [] },
        { id: 'o', type: 'occupation', kind: 'state', untrusted: { value: 'Wheelwright', notes: null }, participants: [], order: 0, unsourced: false, citations: [] },
      ],
      relationships: [{
        id: 'r', relationshipType: 'birth', status: null, role: 'child', otherPerson: { personId: 'p4', sex: 'male', untrusted: { nameAsWritten: 'Paternal Grandfather' } }, coParents: [], untrusted: { notes: null }, order: 0, unsourced: false, citations: [],
      }],
    }));
    expect(card()!.querySelector('.tree-card-loading')).toBeNull();
    expect(card()!.querySelector('.tree-card-life')?.textContent).toBe('Born 14 May 1854');
    expect(card()!.querySelector('.tree-card-occupations')?.textContent).toBe('Wheelwright');
    expect(card()!.textContent).not.toContain('Paternal Grandfather');
    expect(Array.from(card()!.querySelectorAll('a, button')).map((b) => b.textContent?.trim())).toEqual(['Person page', 'Centre tree here']);
    closeCards();
  });

  it('shows a military service on the card after the occupations', async () => {
    const { harness, el } = await open();
    await openCard(harness, atSlot(el, '2')!);
    await answerCard(harness, 'p2', details({
      facts: [
        { id: 's', type: 'military_service', kind: 'state', untrusted: { value: null, notes: null, militaryForce: 'Luzon Guerrilla Army Forces', unit: 'Squadron 203', rank: 'Private' }, participants: [], order: 0, unsourced: false, citations: [] },
        { id: 'o', type: 'occupation', kind: 'state', untrusted: { value: 'Wheelwright', notes: null }, participants: [], order: 0, unsourced: false, citations: [] },
      ],
    }));
    const service = card()!.querySelector('.tree-card-service');
    expect(service?.textContent).toBe('Private, Squadron 203, Luzon Guerrilla Army Forces');
    expect(card()!.querySelector('.tree-card-occupations')?.nextElementSibling).toBe(service);
    closeCards();
  });

  it('says on the card whom the person may be the same as', async () => {
    const { harness, el } = await open();
    await openCard(harness, atSlot(el, '2')!);
    const match = (id: string, name: string, status: string | null) => possibleMatchView(id, { personId: id, sex: 'male', untrusted: { nameAsWritten: name } }, { status });
    await answerCard(harness, 'p2', details({ possibleMatches: [match('a', 'Juan Cruz', null), match('b', 'Juan Lim', 'disproven')] }));
    expect(card()!.querySelector('.tree-card-match')?.textContent).toBe('Possibly the same person as Juan Cruz');
    closeCards();
  });

  it('draws what rests on a possible match by dashed lines, its boxes and toggles naming both people', async () => {
    const harness = await RouterTestingHarness.create('/persons/p1/tree');
    const wife = { personId: 'w1', sex: 'female', untrusted: { nameAsWritten: 'First Wife' } };
    const own = { ...spouseCouple, coParents: [wife], children: [descendant('c1', [], false, 'Child One')] };
    const through = throughMatch('q', 'Other Name');
    await answerRoot('p1', 'Root Name', {
      pedigree: { rootPersonId: 'p1', slots: [slot(1, 'p1', 'Root Name'), slot(2, 'p2', 'Father Name', { throughMatch: through })] },
      descendants: {
        rootPersonId: 'p1',
        root: descendant('p1', [own, { ...own, children: [descendant('c2', [], false, 'Child Two')], throughMatch: through }], false, 'Root Name'),
      },
    });
    await settle(harness);
    const el = harness.routeNativeElement as HTMLElement;
    const both = 'Other Name, possibly the same person as Root Name';
    const name = (key: string) => node(el, key)!.querySelector('app-tree-box button')!.getAttribute('aria-label');
    expect(['up:2', 'partner:0.0.0', 'partner:0.1.0', 'down:0.1.0'].map(name)).toEqual([
      `Father of ${both}: Father Name`,
      'Spouse of Root Name: First Wife',
      `Spouse of ${both}: First Wife`,
      `Child of ${both}: Child Two`,
    ]);
    expect(toggle(el, 'partner:0.0.0', 'down').getAttribute('aria-label')).toBe('Hide children of Root Name and First Wife');
    expect(toggle(el, 'partner:0.1.0', 'down').getAttribute('aria-label')).toBe(`Hide children of First Wife and ${both}`);
    const dashed = (key: string) => node(el, key)!.querySelector('.tree-box')!.classList.contains('border-dashed');
    expect(['partner:0.0.0', 'partner:0.1.0', 'down:0.1.0'].map(dashed)).toEqual([false, true, false]);
    // The father's line, the button's for the missing mother and for his own parents, and the second family's.
    expect(el.querySelectorAll('.tree-viewport svg path[stroke-dasharray="4 4"]').length).toBe(4);

    toggle(el, 'partner:0.1.0', 'down').click();
    await settle(harness);
    expect(url()).toContain('closed=q.w1');
    expect(node(el, 'down:0.0.0')).not.toBeNull();
    expect(node(el, 'down:0.1.0')).toBeNull();
  });

  it('brings a box partly out of view into it when its card opens', async () => {
    const { harness, el } = await open();
    const inView = giveViewport(el);
    const box = atSlot(el, '4')!;
    expect(inView(box).right).not.toBe(800 - 24);
    await openCard(harness, box);
    const { right } = inView(box);
    expect(right).toBeLessThanOrEqual(800 - 24);
    expect(right - parseFloat(box.style.width)).toBeGreaterThanOrEqual(24);
    closeCards();
  });

  it('stays on the tree when centred, from another box of theirs, on the person it is centred on', async () => {
    const harness = await RouterTestingHarness.create('/persons/p1/tree?down=c2');
    await answerRoot('p1', 'Root Name', {
      pedigree: { rootPersonId: 'p1', slots: [slot(1, 'p1', 'Root Name'), slot(2, 'p2', 'Father Name'), slot(4, 'p1', 'Root Name')] },
      descendants: descendants('p1', 'Root Name'),
    });
    await settle(harness);
    await openCard(harness, atSlot(harness.routeNativeElement as HTMLElement, '4')!);
    inCard('Centre tree here')!.click();
    await settle(harness);
    expect(url()).toBe('/persons/p1/tree?down=c2');
    expect(card()).toBeNull();
  });

  it("offers to try again when the person's details could not be read", async () => {
    const { harness, el } = await open();
    await openCard(harness, atSlot(el, '2')!);
    (await pendingRequest(http, '/api/persons/p2')).flush('down', { status: 500, statusText: 'Server Error' });
    await settle(harness);
    expect(card()!.textContent).toContain('Could not load their details.');
    expect(inCard('Person page')).toBeDefined();
    inCard('Try again')!.click();
    await answerCard(harness, 'p2', details({}));
    expect(card()!.textContent).not.toContain('Could not load their details.');
    closeCards();
  });

  it("re-roots from a person's card with their first branches open", async () => {
    const { harness, el } = await open('/persons/p1/tree?down=c2');
    await openCard(harness, atSlot(el, '3')!);
    inCard('Centre tree here')!.click();
    await answerRoot('p3', 'Mother Name');
    await settle(harness);
    expect(url()).toBe('/persons/p3/tree');
    expect(card()).toBeNull();
    expect(el.querySelector('h1')?.textContent).toContain('Tree of Mother Name');
  });

  it('adds a parent from an end of line and reads the whole tree again', async () => {
    const { el } = await open();
    atSlot(el, '6')!.querySelector('button')!.click();
    await dialogDrawn('app-relative-dialog');
    const dialog = () => document.body.querySelector('app-relative-dialog')!;
    expect(dialog().querySelector('h2')!.textContent!.trim()).toBe('Add parent of Mother Name');
    await pickPerson(http, document.body.querySelector('app-relative-dialog')!, 'luis', personHit('p9', 'Luis Cruz'));
    document.body.querySelector<HTMLButtonElement>('app-relative-dialog button[type="submit"]')!.click();
    http.expectOne('/api/persons/p3/relatives').flush({ relationshipId: 'r9', personId: 'p9' });
    await answerRoot();
    document.body.querySelectorAll('.cdk-overlay-container').forEach((c) => (c.innerHTML = ''));
  });

  it('opens a person given their first parent at the end of what was read, so the parent is drawn', async () => {
    const { harness, el } = await open();
    atSlot(el, '10')!.querySelector('button')!.click();
    await dialogDrawn('app-relative-dialog');
    await pickPerson(http, document.body.querySelector('app-relative-dialog')!, 'luis', personHit('p10', 'Luis Cruz'));
    document.body.querySelector<HTMLButtonElement>('app-relative-dialog button[type="submit"]')!.click();
    http.expectOne('/api/persons/p5/relatives').flush({ relationshipId: 'r10', personId: 'p10' });

    const reread = pedigree('p1', 'Root Name');
    reread.slots = reread.slots.map((s) => (s.number === 5 ? { ...s, parentsBeyond: true } : s));
    await answerRoot('p1', 'Root Name', { pedigree: reread, descendants: descendants('p1', 'Root Name') });
    (await pendingRequest(http, '/api/persons/p5/pedigree?generations=2')).flush({
      rootPersonId: 'p5',
      slots: [slot(1, 'p5', 'Paternal Grandmother'), slot(2, 'p10', 'Luis Cruz')],
    });
    await settle(harness);
    expect(url()).toBe('/persons/p1/tree?up=p1,p2,p3,p5');
    expect(atSlot(el, '10')?.textContent).toContain('Luis Cruz');
    document.body.querySelectorAll('.cdk-overlay-container').forEach((c) => (c.innerHTML = ''));
  });

  it('zooms in, out, to fit and back to full size from the toolbar', async () => {
    const { harness, el } = await open();
    const button = (label: string) => el.querySelector<HTMLButtonElement>(`[role="toolbar"] button[aria-label="${label}"]`)!;
    const readout = () => button('Reset zoom to 100%').textContent!.trim();
    const content = () => el.querySelector<HTMLElement>('[appPanZoomContent]')!;
    expect(readout()).toBe('100%');

    button('Zoom in').click();
    await settle(harness);
    expect(readout()).toBe('120%');
    expect(content().style.transform).toBe('scale(1.2)');

    button('Zoom out').click();
    button('Zoom out').click();
    await settle(harness);
    expect(readout()).toBe('83%');

    // jsdom lays nothing out, so the viewport has no size and fitting goes to the smallest zoom.
    button('Fit the tree').click();
    await settle(harness);
    expect(readout()).toBe('30%');

    // The readout is the button that goes back to full size.
    button('Reset zoom to 100%').click();
    await settle(harness);
    expect(readout()).toBe('100%');
    expect(content().style.transform).toBe('scale(1)');
  });

  it('calls a root with no name what their own page calls them, and says when the tree could not be loaded', async () => {
    const harness = await RouterTestingHarness.create('/persons/p1/tree');
    await answerRoot('p1', 'x', { pedigree: { rootPersonId: 'p1', slots: [slot(1, 'p1', null)] }, descendants: { rootPersonId: 'p1', root: descendant('p1', [], false, 'x') } });
    await settle(harness);
    const el = harness.routeNativeElement as HTMLElement;
    expect(el.querySelector('h1')?.textContent).toContain('Tree of Unnamed person');

    await harness.navigateByUrl('/persons/p9/tree');
    (await pendingRequest(http, '/api/persons/p9/pedigree?generations=3')).flush('down', { status: 500, statusText: 'Server Error' });
    await settle(harness);
    expect(el.querySelector('[role="alert"]')?.textContent).toContain('Could not load this page');
  });

  it('loads the tree when Try again is pressed after a failure', async () => {
    const harness = await RouterTestingHarness.create('/persons/p1/tree');
    (await pendingRequest(http, '/api/persons/p1/pedigree?generations=3')).flush('down', { status: 500, statusText: 'Server Error' });
    await settle(harness);
    const el = harness.routeNativeElement as HTMLElement;
    expect(el.querySelector('[role="alert"]')?.textContent).toContain('Could not load this page');
    // Dropped with the failed one, and taken here so that the second load is the only one asking.
    expect(http.expectOne('/api/persons/p1/descendants?generations=1').cancelled).toBe(true);

    findButton(el, 'Try again')!.click();
    harness.detectChanges();
    expect(el.querySelector('[role="alert"]')).toBeNull();
    await answerRoot();
    await settle(harness);
    expect(el.querySelector('h1')?.textContent).toContain('Tree of Root Name');
  });

  it('centres the tree again when Try again loads it after a failed reload', async () => {
    const { harness, el } = await open();
    const centred = vi.spyOn(PanZoom.prototype, 'centreOn');
    atSlot(el, '6')!.querySelector('button')!.click();
    await dialogDrawn('app-relative-dialog');
    await pickPerson(http, document.body.querySelector('app-relative-dialog')!, 'luis', personHit('p9', 'Luis Cruz'));
    document.body.querySelector<HTMLButtonElement>('app-relative-dialog button[type="submit"]')!.click();
    http.expectOne('/api/persons/p3/relatives').flush({ relationshipId: 'r9', personId: 'p9' });
    // The tree stays drawn while it is read again.
    harness.detectChanges();
    expect(el.querySelector('h1')?.textContent).toContain('Tree of Root Name');
    (await pendingRequest(http, '/api/persons/p1/pedigree?generations=3')).flush('down', { status: 500, statusText: 'Server Error' });
    await settle(harness);
    expect(http.expectOne('/api/persons/p1/descendants?generations=1').cancelled).toBe(true);
    closeCards();
    centred.mockClear();

    findButton(el, 'Try again')!.click();
    harness.detectChanges();
    await answerRoot();
    await settle(harness);
    await vi.waitFor(() => expect(centred).toHaveBeenCalledTimes(1));
    centred.mockRestore();
  });

  it('says when the person does not exist', async () => {
    const harness = await RouterTestingHarness.create('/persons/p9/tree');
    (await pendingRequest(http, '/api/persons/p9/pedigree?generations=3')).flush(
      { code: 'person_not_found', message: 'no' },
      { status: 404, statusText: 'Not Found' },
    );
    await settle(harness);
    expect(missingRecordNotice(harness.routeNativeElement!)).toEqual({
      heading: 'No such person',
      words: 'They may have been deleted or merged.',
      link: ['See all people', '/persons'],
    });
  });

  it('draws a person in a loop with everyone in it open', async () => {
    // The root's father is also the root's child.
    const child = (personId: string, name: string) => ({
      kind: 'unrecorded' as const,
      coParents: [],
      children: [descendant(personId, [], true, name)],
    });
    const harness = await RouterTestingHarness.create('/persons/p1/tree?up=p1,p2&down=p1,p2');
    await answerRoot('p1', 'Root Name', {
      pedigree: {
        rootPersonId: 'p1',
        slots: [slot(1, 'p1', 'Root Name'), slot(2, 'p2', 'Father Name'), slot(4, 'p1', 'Root Name', { parentsBeyond: true })],
      },
      descendants: { rootPersonId: 'p1', root: descendant('p1', [child('p2', 'Father Name')], true, 'Root Name') },
    });
    (await pendingRequest(http, '/api/persons/p2/descendants?generations=1')).flush({
      rootPersonId: 'p2',
      root: descendant('p2', [child('p1', 'Root Name')], true, 'Father Name'),
    });
    await settle(harness);
    const el = harness.routeNativeElement as HTMLElement;

    const boxes = Array.from(el.querySelectorAll<HTMLElement>('.tree-node')).filter((n) => n.querySelector('app-tree-box'));
    expect(boxes.map((n) => n.querySelector('app-tree-box button')!.getAttribute('aria-label')).sort()).toEqual([
      'Child of Father Name: Root Name',
      'Child of Root Name: Father Name',
      'Father of Father Name: Root Name',
      'Father of Root Name: Father Name',
      'Root Name',
    ]);
    expect(Array.from(el.querySelectorAll('.tree-add')).map((b) => b.getAttribute('aria-label')).sort()).toEqual([
      'Add mother of Father Name',
      'Add mother of Root Name',
    ]);
    const repeated = boxes.filter((n) => /^(Father|Child) of Father Name/.test(n.querySelector('app-tree-box button')!.getAttribute('aria-label')!));
    expect(repeated.length).toBe(2);
    expect(repeated.map((n) => n.querySelector('.tree-toggle'))).toEqual([null, null]);
  });
});
