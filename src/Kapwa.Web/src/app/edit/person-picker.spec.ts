import '../testing/layout';
import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { SearchHit } from '../core/models';
import { openRequest } from '../testing/http';
import { choosePersonOption, personBox, personHit, personOptions, searchPeople } from '../testing/person-picker';
import { PersonPicker } from './person-picker';

/** A hit as an editor gets it, whose life status is known. */
const hit = (id: string, name: string, more: Partial<SearchHit> = {}): SearchHit =>
  personHit(id, name, { lifeStatus: { status: 'unknown', reason: 'no_dates', year: null }, ...more });

describe('PersonPicker', () => {
  let http: HttpTestingController;
  let picker: PersonPicker;
  let picked: string[];
  let el: HTMLElement;
  let setInput: (name: string, value: unknown) => void;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
    const fixture = TestBed.createComponent(PersonPicker);
    picker = fixture.componentInstance;
    picked = [];
    picker.picked.subscribe((h) => picked.push(h.id));
    el = fixture.nativeElement as HTMLElement;
    setInput = (name, value) => {
      fixture.componentRef.setInput(name, value);
      fixture.detectChanges();
    };
    fixture.detectChanges();
  });

  afterEach(() => http.verify());

  const textOf = (e: Element) => (e.textContent ?? '').replace(/\s+/g, ' ').trim();
  const box = () => personBox(el)!;
  /** The chosen person's name and details. */
  const chosen = () => Array.from(el.querySelectorAll('.picked-name, .picked-details')).map(textOf).join(' | ');
  const button = (label: string) => el.querySelector<HTMLButtonElement>(`button[aria-label="${label}"]`)!;

  function type(value: string): void {
    box().value = value;
    box().dispatchEvent(new Event('input'));
    TestBed.tick();
  }

  function key(name: 'ArrowDown' | 'Enter'): void {
    // The list's key manager reads the key code.
    box().dispatchEvent(new KeyboardEvent('keydown', { key: name, keyCode: name === 'ArrowDown' ? 40 : 13, cancelable: true }));
    TestBed.tick();
  }

  async function answer(q: string, results: SearchHit[], truncated = false): Promise<void> {
    (await openRequest(http, (r) => r.url === '/api/search' && r.params.get('q') === q)).flush({ kind: 'person', truncated, results });
    TestBed.tick();
  }

  it('lists the people a search finds as the user types and shows the one chosen', async () => {
    setInput('describes', false);
    expect(box().placeholder).toBe('Search people by name');
    expect(el.querySelector('label')!.htmlFor).toBe(box().id);
    expect(textOf(el)).not.toContain('Search');
    expect(picker.value()).toBeNull();

    type('a');
    await new Promise((resolve) => setTimeout(resolve, 300));
    http.expectNone((r) => r.url === '/api/search');

    await searchPeople(http, el, 'juan cruz', [
      hit('p1', 'Juan Cruz', { life: { birth: { sortDate: '1880-01-01', normalized: '1880', year: 1880 } as never, death: null } }),
      hit('p2', 'Juan Cruz', { untrusted: { nameAsWritten: 'Juan Cruz', writtenAs: 'Juan Crus', writtenInSourceTitle: 'Loay baptisms' } }),
    ]);
    expect(personOptions(el)).toEqual(['Juan Cruz | born 1880', 'Juan Cruz | also written Juan Crus | No dates or parents recorded']);
    expect(picker.value()).toBeNull();
    expect(picker.entered()).toBeNull();

    key('ArrowDown');
    key('Enter');
    expect(picker.value()).toEqual({ personId: 'p2' });
    expect(picker.entered()).toBe('p2');
    expect(picker.chosenPerson()).toEqual({ id: 'p2', name: 'Juan Cruz' });
    expect(picked).toEqual(['p2']);
    expect(chosen()).toBe('Juan Cruz | No dates or parents recorded');
    expect(box()).toBeNull();

    button('Clear the person').click();
    TestBed.tick();
    expect(picker.value()).toBeNull();
    expect(picker.chosenPerson()).toBeNull();
    expect(box().value).toBe('');
    await vi.waitFor(() => expect(document.activeElement).toBe(box()));
  });

  it('takes the first person with Enter, but none found for earlier text', async () => {
    type('juan');
    await answer('juan', [hit('p1', 'Juan Cruz')]);
    type('juana');
    expect(personOptions(el)[0]).toBe('Juan Cruz | No dates or parents recorded');
    key('Enter');
    expect(picker.value()).toBeNull();
    expect(el.querySelector('.picked')).toBeNull();

    await answer('juana', [hit('p3', 'Juana Cruz'), hit('p4', 'Juana Reyes')]);
    key('Enter');
    expect(picker.value()).toEqual({ personId: 'p3' });
  });

  it('leaves out the person it is told to', async () => {
    setInput('except', 'p1');
    setInput('describes', false);
    await searchPeople(http, el, 'juan', [hit('p1', 'Juan Cruz'), hit('p2', 'Juan Reyes')]);
    expect(personOptions(el)).toEqual(['Juan Reyes | No dates or parents recorded']);
  });

  it('says when nobody matches, when there are more than shown and when the search failed', async () => {
    const list = () => textOf(document.body.querySelector('hlm-autocomplete-content')!);

    type('lind');
    await answer('lind', []);
    expect(list()).toContain('No one in the tree by that name.');
    expect(personOptions(el)).toEqual(['Add “lind” as a new person']);

    // The answer says nothing of the text typed since, nor of one whose search failed.
    type('linda');
    expect(list()).not.toContain('No one in the tree by that name.');
    (await openRequest(http, (r) => r.url === '/api/search')).flush(null, { status: 500, statusText: 'Server Error' });
    TestBed.tick();
    expect(list()).not.toContain('No one in the tree by that name.');
    expect(textOf(el)).toContain('The search failed. Try again.');

    type('cruz');
    await answer('cruz', [hit('p1', 'Juan Cruz')], true);
    expect(list()).toContain('More matches than shown. Narrow the search.');
    expect(list()).not.toContain('No one in the tree by that name.');

    type('reyes');
    (await openRequest(http, (r) => r.url === '/api/search')).flush(null, { status: 500, statusText: 'Server Error' });
    TestBed.tick();
    expect(textOf(el)).toContain('The search failed. Try again.');
  });

  it('describes a new person from the name typed', async () => {
    expect(box().placeholder).toBe('Search people, or type a new name');
    await searchPeople(http, el, 'Tomas Lind', [hit('p1', 'Tomas Lindgren')]);
    expect(personOptions(el)).toEqual(['Tomas Lindgren | No dates or parents recorded', 'Add “Tomas Lind” as a new person']);
    expect(picker.entered()).toBeNull();

    await choosePersonOption(el, 'Add “Tomas Lind” as a new person');
    await vi.waitFor(() => expect(picker.value()).toEqual({ person: { nameAsWritten: 'Tomas Lind', sex: 'unknown' } }));
    expect(picker.entered()).not.toBeNull();
    expect(picker.chosenPerson()).toBeNull();
    expect(picked).toEqual([]);
    expect(textOf(el)).toContain('New person');
    await vi.waitFor(() => expect(document.activeElement).toBe(el.querySelector('#person-name')));

    button('Back to searching').click();
    TestBed.tick();
    expect(picker.value()).toBeNull();
    expect(picker.entered()).toBeNull();
    expect(el.querySelector('#person-name')).toBeNull();
    await vi.waitFor(() => {
      expect(box().value).toBe('Tomas Lind');
      expect(document.activeElement).toBe(box());
    });

    setInput('describes', false);
    await searchPeople(http, el, 'Tomas Linde', []);
    expect(personOptions(el)).toEqual([]);
  });
});
