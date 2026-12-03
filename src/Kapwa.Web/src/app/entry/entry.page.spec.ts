import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Router, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { routes } from '../app.routes';
import { findButton } from '../testing/dialog';

describe('EntryPage', () => {
  let http: HttpTestingController;
  let root: HTMLElement;
  let harness: RouterTestingHarness;

  beforeEach(async () => {
    vi.spyOn(URL, 'createObjectURL').mockReturnValue('blob:preview');
    URL.revokeObjectURL = vi.fn();
    await TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter(routes)],
    }).compileComponents();
    http = TestBed.inject(HttpTestingController);
    harness = await RouterTestingHarness.create();
    const navigation = harness.navigateByUrl('/citations/new');
    await vi.waitFor(() => http.expectOne('/api/auth/me').flush({ userId: 'u1', userName: 'owner' }));
    await navigation;
    root = harness.routeNativeElement as HTMLElement;
  });

  afterEach(() => vi.restoreAllMocks());

  function type(selector: string, text: string): void {
    const input = root.querySelector<HTMLInputElement>(selector)!;
    input.value = text;
    input.dispatchEvent(new Event('input'));
    harness.detectChanges();
  }

  function typeLocators(): void {
    type('#entry-film', '1234');
    type('#entry-image-number', '57');
    type('#entry-entry-number', '112');
  }

  function press(text: string): void {
    findButton(root, text)!.click();
    harness.detectChanges();
  }

  function drop(file: File): void {
    const area = root.querySelector<HTMLElement>('[data-drop-area]')!;
    const event = new Event('drop', { bubbles: true, cancelable: true });
    Object.defineProperty(event, 'dataTransfer', { value: { files: [file] } });
    area.dispatchEvent(event);
    harness.detectChanges();
  }

  async function chooseFoundSource(): Promise<void> {
    type('input[role="combobox"]', 'marib');
    const request = await vi.waitFor(() =>
      http.expectOne((r) => r.url === '/api/search' && r.params.get('q') === 'marib' && r.params.get('kind') === 'source'),
    );
    request.flush({
      kind: 'source',
      truncated: false,
      results: [{ id: 's1', sex: null, livingStatus: null, parentPlaceId: null, untrusted: { nameAsWritten: 'Maribojoc baptisms', writtenAs: null, writtenInSourceTitle: null } }],
    });
    harness.detectChanges();
    root.querySelector<HTMLElement>('[role="option"]')!.click();
    harness.detectChanges();
  }

  async function opened(id: string, search = ''): Promise<void> {
    await vi.waitFor(() => http.expectOne('/api/auth/me').flush({ userId: 'u1', userName: 'owner' }));
    await vi.waitFor(() => expect(TestBed.inject(Router).url).toBe(`/citations/${id}${search}`));
  }

  it('saves a new entry in one request, then its image, then opens it', async () => {
    await chooseFoundSource();
    typeLocators();
    const file = new File([new Uint8Array([1, 2, 3])], 'page.png', { type: 'image/png' });
    drop(file);
    press('Save entry');
    const post = http.expectOne('/api/entries');
    expect(post.request.method).toBe('POST');
    expect(post.request.body.sourceId).toBe('s1');
    expect('source' in post.request.body).toBe(false);
    expect(post.request.body.citation).toEqual({ film: '1234', imageNumber: '57', entryNumber: '112' });
    post.flush({ citationId: 'c9', sourceId: 's1' });
    const upload = http.expectOne('/api/citations/c9/media');
    expect(upload.request.method).toBe('POST');
    expect(upload.request.body).toBe(file);
    upload.flush({ id: 'm1', created: true });
    await opened('c9');
  });

  it('a new source sends its title, repository and notes', async () => {
    type('input[role="combobox"]', 'Libro de bautismos');
    root.querySelector<HTMLElement>('[role="option"]')!.click();
    harness.detectChanges();
    press('More details');
    type('#entry-repository', 'Diocese of Tagbilaran');
    type('#entry-source-notes', 'Damaged cover');
    typeLocators();
    press('Save entry');
    const post = http.expectOne('/api/entries');
    expect(post.request.body.source).toEqual({
      title: 'Libro de bautismos',
      repositoryName: 'Diocese of Tagbilaran',
      notes: 'Damaged cover',
    });
    expect('sourceId' in post.request.body).toBe(false);
    post.flush({ citationId: 'c9', sourceId: 's2' });
    http.expectNone('/api/citations/c9/media');
    await opened('c9');
  });

  it('shows a dropped image before saving and refuses a text file', () => {
    drop(new File(['x'], 'page.png', { type: 'image/png' }));
    expect(root.querySelector<HTMLImageElement>('img')!.getAttribute('src')).toContain('blob:');
    http.expectNone(() => true);

    drop(new File(['x'], 'notes.txt', { type: 'text/plain' }));
    expect(root.textContent).toContain('Use a JPEG, PNG or WebP image.');
    http.expectNone(() => true);
  });

  it('shows only the locator boxes that matter until more details is opened', () => {
    expect(root.querySelector('#entry-film')).not.toBeNull();
    expect(root.querySelector('#entry-folio')).not.toBeNull();
    expect(root.querySelector('#entry-book')).toBeNull();
    expect(root.querySelector('#entry-record-id')).toBeNull();
    press('More details');
    for (const id of ['#entry-book', '#entry-url', '#entry-access-date', '#entry-record-id', '#entry-notes']) {
      expect(root.querySelector(id)).not.toBeNull();
    }
    expect(root.querySelector('#entry-repository')).toBeNull();
  });

  it('does not save without a source or a way to find the entry', () => {
    press('Save entry');
    http.expectNone(() => true);
    expect(root.textContent).toContain('Choose a source or add a new one.');
    expect(root.textContent).toContain('Give a FamilySearch record ID, or all of film, image number and entry number.');
  });

  it('a save the server refuses shows why and keeps what was typed', async () => {
    await chooseFoundSource();
    typeLocators();
    press('Save entry');
    http
      .expectOne('/api/entries')
      .flush({ code: 'citation_exists', message: 'This entry is already in the tree.' }, { status: 400, statusText: 'Bad Request' });
    await harness.fixture.whenStable();
    harness.detectChanges();
    expect(root.textContent).toContain('This entry is already in the tree.');
    expect(root.querySelector<HTMLInputElement>('#entry-film')!.value).toBe('1234');
    expect(findButton(root, 'Save entry')!.disabled).toBe(false);
  });

  it('ignores a second press while a save runs', async () => {
    await chooseFoundSource();
    typeLocators();
    press('Save entry');
    press('Save entry');
    const post = http.expectOne('/api/entries');
    post.flush({ citationId: 'c9', sourceId: 's1' });
    await opened('c9');
  });

  function personHit(id: string, name: string, writtenAs: string | null = null) {
    return { id, sex: 'male', livingStatus: null, parentPlaceId: null, untrusted: { nameAsWritten: name, writtenAs, writtenInSourceTitle: null } };
  }

  function nameRow(index: number): HTMLElement {
    return root.querySelectorAll<HTMLElement>('[data-name-row]')[index];
  }

  async function typeName(index: number, text: string, hits: ReturnType<typeof personHit>[], description?: string): Promise<void> {
    const row = nameRow(index);
    const box = row.querySelector<HTMLInputElement>('[data-name-box]')!;
    box.value = text;
    box.dispatchEvent(new Event('input'));
    harness.detectChanges();
    const request = await vi.waitFor(() =>
      http.expectOne((r) => r.url === '/api/search' && r.params.get('q') === text && r.params.get('kind') === 'person'),
    );
    request.flush({ kind: 'person', truncated: false, results: hits });
    harness.detectChanges();
    if (description !== undefined) {
      const described = nameRow(index).querySelector<HTMLInputElement>('[data-description-box]')!;
      described.value = description;
      described.dispatchEvent(new Event('input'));
      harness.detectChanges();
    }
  }

  function pressIn(row: HTMLElement, text: string): void {
    findButton(row, text)!.click();
    harness.detectChanges();
  }

  it('a name typed once becomes a new person, a link or a name only', async () => {
    await chooseFoundSource();
    typeLocators();
    await typeName(0, 'Eleuterio Alagon', []);
    const sex = nameRow(0);
    pressIn(sex, 'Add to tree');
    const select = nameRow(0).querySelector<HTMLSelectElement>('select')!;
    expect(select.options[0].value).toBe('unknown');
    select.value = 'male';
    select.dispatchEvent(new Event('change'));
    harness.detectChanges();
    expect(nameRow(0).textContent).toContain('New person');

    await typeName(1, 'Antonio Alagon', [personHit('p1', 'Antonio Alagon')]);
    expect(nameRow(1).textContent).toContain('Same person?');
    pressIn(nameRow(1), 'Yes, link');
    expect(nameRow(1).textContent).not.toContain('Same person?');

    await typeName(2, 'Vicente Pantillana', [], 'padrino');
    expect(root.querySelectorAll('[data-name-row]').length).toBe(4);

    press('Save entry');
    const post = http.expectOne('/api/entries');
    expect(post.request.body.names).toEqual([
      { ref: 'n0', nameAsWritten: 'Eleuterio Alagon', person: { nameAsWritten: 'Eleuterio Alagon', sex: 'male' } },
      { ref: 'n1', nameAsWritten: 'Antonio Alagon', personId: 'p1' },
      { ref: 'n2', nameAsWritten: 'Vicente Pantillana', description: 'padrino' },
    ]);
    post.flush({ citationId: 'c9', sourceId: 's1' });
    await opened('c9');
  });

  it('an unanswered match blocks saving', async () => {
    await chooseFoundSource();
    typeLocators();
    await typeName(0, 'Antonio Alagon', [personHit('p1', 'Antonio Alagon')]);
    press('Save entry');
    http.expectNone('/api/entries');
    expect(nameRow(0).textContent).toContain('Answer whether this is the same person.');

    pressIn(nameRow(0), 'No');
    expect(nameRow(0).textContent).not.toContain('Same person?');
    press('Save entry');
    const post = http.expectOne('/api/entries');
    expect(post.request.body.names).toEqual([{ ref: 'n0', nameAsWritten: 'Antonio Alagon' }]);
    post.flush({ citationId: 'c9', sourceId: 's1' });
    await opened('c9');
  });

  it('says how many people share a name and a description with no name blocks saving', async () => {
    await chooseFoundSource();
    typeLocators();
    await typeName(0, 'Antonio Alagon', [personHit('p1', 'Antonio Alagon'), personHit('p2', 'antonio alagon'), personHit('p3', 'Antonio Alagon Sr')]);
    expect(nameRow(0).textContent).toContain('2 people in the tree have this name');
    expect(nameRow(0).textContent).not.toContain('Same person?');

    const described = nameRow(1).querySelector<HTMLInputElement>('[data-description-box]')!;
    described.value = 'padrino';
    described.dispatchEvent(new Event('input'));
    harness.detectChanges();
    press('Save entry');
    http.expectNone('/api/entries');
    expect(nameRow(1).textContent).toContain('Type the name, or clear this row.');
  });

  it('Enter in a name box moves to the next row without saving', async () => {
    const box = nameRow(0).querySelector<HTMLInputElement>('[data-name-box]')!;
    box.value = 'Ab';
    box.dispatchEvent(new Event('input'));
    harness.detectChanges();
    const enter = new KeyboardEvent('keydown', { key: 'Enter', cancelable: true });
    box.dispatchEvent(enter);
    expect(enter.defaultPrevented).toBe(true);
    expect(document.activeElement).toBe(nameRow(1).querySelector('[data-name-box]'));
  });

  it('finds a person whose name is written differently', async () => {
    await chooseFoundSource();
    typeLocators();
    await typeName(0, 'Pbro. D. Silvestre Martinez', []);
    pressIn(nameRow(0), 'Find in the tree');
    const finder = nameRow(0).querySelector<HTMLInputElement>('input[role="combobox"]')!;
    finder.value = 'Silvestre';
    finder.dispatchEvent(new Event('input'));
    const request = await vi.waitFor(() =>
      http.expectOne((r) => r.url === '/api/search' && r.params.get('q') === 'Silvestre' && r.params.get('kind') === 'person'),
    );
    request.flush({ kind: 'person', truncated: false, results: [personHit('p7', 'Silvestre Martinez', 'Pbro. D. Silvestre')] });
    harness.detectChanges();
    nameRow(0).querySelector<HTMLElement>('[role="option"]')!.click();
    harness.detectChanges();
    expect(nameRow(0).textContent).toContain('Change');

    press('Save entry');
    const post = http.expectOne('/api/entries');
    expect(post.request.body.names).toEqual([{ ref: 'n0', nameAsWritten: 'Pbro. D. Silvestre Martinez', personId: 'p7' }]);
    post.flush({ citationId: 'c9', sourceId: 's1' });
    await opened('c9');
  });

  it('Change returns a linked row to a name only', async () => {
    await typeName(0, 'Eleuterio Alagon', []);
    pressIn(nameRow(0), 'Add to tree');
    pressIn(nameRow(0), 'Change');
    expect(nameRow(0).textContent).toContain('Name only');
    expect(findButton(nameRow(0), 'Add to tree')).toBeDefined();
  });

  async function newPerson(index: number, text: string): Promise<void> {
    await typeName(index, text, []);
    pressIn(nameRow(index), 'Add to tree');
  }

  function factLine(index: number): HTMLElement {
    return root.querySelectorAll<HTMLElement>('[data-fact-line]')[index];
  }

  function boxLabels(line: HTMLElement): string[] {
    return Array.from(line.querySelectorAll('label')).map((l) => l.textContent?.trim() ?? '');
  }

  function typeLabelled(line: HTMLElement, text: string, value: string): void {
    const label = Array.from(line.querySelectorAll('label')).find((l) => l.textContent?.trim() === text)!;
    const box = line.querySelector<HTMLInputElement>(`#${label.getAttribute('for')}`)!;
    box.value = value;
    box.dispatchEvent(new Event('input'));
    harness.detectChanges();
  }

  function tick(line: HTMLElement, text: string): void {
    const label = Array.from(line.querySelectorAll('label')).find((l) => l.textContent?.trim() === text)!;
    label.querySelector<HTMLInputElement>('input[type="checkbox"]')!.click();
    harness.detectChanges();
  }

  function choose(select: HTMLSelectElement, value: string): void {
    select.value = value;
    select.dispatchEvent(new Event('change'));
    harness.detectChanges();
  }

  it('a fact line shows only the boxes its type uses', () => {
    press('Baptism');
    let labels = boxLabels(factLine(0));
    for (const text of ['Date, in the page\'s words', 'Date, as you read it', 'Place, in the page\'s words', 'Quote']) {
      expect(labels).toContain(text);
    }
    expect(labels).not.toContain('Value');
    expect(factLine(0).querySelector('app-typeahead')).not.toBeNull();

    press('Legitimacy');
    labels = boxLabels(factLine(1));
    expect(labels).toContain('Value');
    expect(labels).toContain('Date');
    expect(labels).not.toContain('Date, as you read it');
    expect(factLine(1).querySelector('app-typeahead')).toBeNull();
    expect(labels).not.toContain('Place, in the page\'s words');

    press('Death');
    expect(boxLabels(factLine(2))).toContain('Cause');
    expect(boxLabels(factLine(2))).toContain('Date, as you read it');
  });

  it('a fact for two people is saved as one fact each, and a marriage as one fact for both', async () => {
    await chooseFoundSource();
    typeLocators();
    await newPerson(0, 'Eleuterio Alagon');
    await newPerson(1, 'Maria Lopez');

    press('Residence');
    tick(factLine(0), 'Eleuterio Alagon');
    tick(factLine(0), 'Maria Lopez');
    typeLabelled(factLine(0), "Place, in the page's words", 'barrio de Jandig');

    press('Marriage');
    const selects = factLine(1).querySelectorAll<HTMLSelectElement>('[data-who] select');
    expect(selects.length).toBe(2);
    choose(selects[0], '0');
    choose(selects[1], '1');
    typeLabelled(factLine(1), 'Date, as you read it', '1914-02-03');

    press('Save entry');
    const post = http.expectOne('/api/entries');
    expect(post.request.body.facts).toEqual([
      { type: 'residence', participants: [{ name: 'n0', role: 'subject' }], placeAsWritten: 'barrio de Jandig' },
      { type: 'residence', participants: [{ name: 'n1', role: 'subject' }], placeAsWritten: 'barrio de Jandig' },
      {
        type: 'marriage',
        participants: [
          { name: 'n0', role: 'spouse' },
          { name: 'n1', role: 'spouse' },
        ],
        date: '1914-02-03',
      },
    ]);
    post.flush({ citationId: 'c9', sourceId: 's1' });
    await opened('c9');
  });

  it('a fact needs someone, and a marriage two different people', async () => {
    await chooseFoundSource();
    typeLocators();
    await newPerson(0, 'Eleuterio Alagon');
    press('Birth');
    press('Marriage');
    press('Save entry');
    http.expectNone('/api/entries');
    expect(factLine(0).textContent).toContain('Choose who this fact is about.');
    expect(factLine(1).textContent).toContain('A marriage needs two different people.');
    const selects = factLine(1).querySelectorAll<HTMLSelectElement>('[data-who] select');
    choose(selects[0], '0');
    choose(selects[1], '0');
    press('Save entry');
    http.expectNone('/api/entries');
    expect(factLine(1).textContent).toContain('A marriage needs two different people.');
  });

  it('an unreadable date blocks saving and a readable one is shown in words', async () => {
    await chooseFoundSource();
    typeLocators();
    await newPerson(0, 'Eleuterio Alagon');
    press('Birth');
    tick(factLine(0), 'Eleuterio Alagon');
    typeLabelled(factLine(0), 'Date, as you read it', '1917-10-14');
    expect(factLine(0).textContent).toContain('Shown as 14 October 1917');

    typeLabelled(factLine(0), 'Date, as you read it', '31 Feb 1900');
    expect(factLine(0).textContent).toContain('Use a date like 1917-10-14, 1917-10, 1917, 14 Oct 1917 or abt 1917.');
    press('Save entry');
    http.expectNone('/api/entries');

    press('Occupation');
    tick(factLine(1), 'Eleuterio Alagon');
    typeLabelled(factLine(1), 'Date', '1917-10-14');
    expect(factLine(1).textContent).toContain('Shown as 14 October 1917');
    typeLabelled(factLine(1), 'Date', '31 Feb 1900');
    expect(factLine(1).textContent).toContain('Use a date like');
  });

  it('a fact the person already has can be cited instead of written again', async () => {
    await chooseFoundSource();
    typeLocators();
    await typeName(0, 'Antonio Alagon', [personHit('p1', 'Antonio Alagon')]);
    pressIn(nameRow(0), 'Yes, link');
    await newPerson(1, 'Eleuterio Alagon');

    press('Birth');
    tick(factLine(0), 'Eleuterio Alagon');
    http.expectNone('/api/persons/p1');
    expect(factLine(0).textContent).not.toContain('Same as');

    press('Birth');
    tick(factLine(1), 'Antonio Alagon');
    const read = http.expectOne('/api/persons/p1');
    read.flush({
      id: 'p1',
      sex: 'male',
      livingStatus: 'unknown',
      version: 1,
      names: [],
      relationships: [],
      externalIds: [],
      entries: [],
      facts: [
        {
          id: 'f1',
          type: 'birth',
          kind: 'event',
          untrusted: { value: null, dateAsWritten: 'about 1891', placeAsWritten: null },
          participants: [],
          order: 0,
          unsourced: false,
          citations: [],
        },
        {
          id: 'f2',
          type: 'death',
          kind: 'event',
          untrusted: { value: null, dateAsWritten: '1950', placeAsWritten: null },
          participants: [],
          order: 1,
          unsourced: false,
          citations: [],
        },
      ],
    });
    harness.detectChanges();
    const line = factLine(1);
    expect(line.textContent).toContain('A new fact');
    expect(line.textContent).toContain('Same as: about 1891');
    expect(line.textContent).not.toContain('1950');
    const same = Array.from(line.querySelectorAll<HTMLInputElement>('input[type="radio"]'))[1];
    same.click();
    harness.detectChanges();
    expect(boxLabels(line)).not.toContain('Date, in the page\'s words');
    expect(boxLabels(line)).not.toContain('Date, as you read it');
    expect(boxLabels(line)).not.toContain('Place, in the page\'s words');
    typeLabelled(line, 'Quote', 'nació en 1891');

    // A second line for the same person asks nothing more of the server.
    press('Birth');
    tick(factLine(2), 'Antonio Alagon');
    http.expectNone('/api/persons/p1');
    expect(factLine(2).textContent).toContain('Same as: about 1891');
  });

  it('a cited fact is let go when its name stops being that person', async () => {
    await chooseFoundSource();
    typeLocators();
    await typeName(0, 'Antonio Alagon', [personHit('p1', 'Antonio Alagon')]);
    pressIn(nameRow(0), 'Yes, link');
    press('Birth');
    tick(factLine(0), 'Antonio Alagon');
    http.expectOne('/api/persons/p1').flush({
      id: 'p1',
      sex: 'male',
      livingStatus: 'unknown',
      version: 1,
      names: [],
      relationships: [],
      externalIds: [],
      entries: [],
      facts: [
        {
          id: 'f1',
          type: 'birth',
          kind: 'event',
          untrusted: { value: null, dateAsWritten: 'about 1891', placeAsWritten: null },
          participants: [],
          order: 0,
          unsourced: false,
          citations: [],
        },
      ],
    });
    harness.detectChanges();
    factLine(0).querySelectorAll<HTMLInputElement>('input[type="radio"]')[1].click();
    harness.detectChanges();
    expect(boxLabels(factLine(0))).not.toContain('Date, as you read it');

    pressIn(nameRow(0), 'Change');
    pressIn(nameRow(0), 'Add to tree');
    expect(boxLabels(factLine(0))).toContain('Date, as you read it');
    press('Save entry');
    const post = http.expectOne('/api/entries');
    expect(post.request.body.facts).toEqual([{ type: 'birth', participants: [{ name: 'n0', role: 'child' }] }]);
    post.flush({ citationId: 'c9', sourceId: 's1' });
    await opened('c9');
  });

  it('saves a cited fact by its ID with the typed quote', async () => {
    await chooseFoundSource();
    typeLocators();
    await typeName(0, 'Antonio Alagon', [personHit('p1', 'Antonio Alagon')]);
    pressIn(nameRow(0), 'Yes, link');
    press('Birth');
    tick(factLine(0), 'Antonio Alagon');
    http.expectOne('/api/persons/p1').flush({
      id: 'p1',
      sex: 'male',
      livingStatus: 'unknown',
      version: 1,
      names: [],
      relationships: [],
      externalIds: [],
      entries: [],
      facts: [
        {
          id: 'f1',
          type: 'birth',
          kind: 'event',
          untrusted: { value: null, dateAsWritten: 'about 1891', placeAsWritten: null },
          participants: [],
          order: 0,
          unsourced: false,
          citations: [],
        },
      ],
    });
    harness.detectChanges();
    typeLabelled(factLine(0), 'Date, as you read it', '1891');
    factLine(0).querySelectorAll<HTMLInputElement>('input[type="radio"]')[1].click();
    harness.detectChanges();
    typeLabelled(factLine(0), 'Quote', 'nació en 1891');
    press('Save entry');
    const post = http.expectOne('/api/entries');
    expect(post.request.body.facts).toEqual([{ factId: 'f1', quote: 'nació en 1891' }]);
    post.flush({ citationId: 'c9', sourceId: 's1' });
    await opened('c9');
  });

  function familyLine(index: number): HTMLElement {
    return root.querySelectorAll<HTMLElement>('[data-family-line]')[index];
  }

  function coupleLine(index: number): HTMLElement {
    return root.querySelectorAll<HTMLElement>('[data-couple-line]')[index];
  }

  function relatedRead(id: string, relationships: unknown[]) {
    return {
      id,
      sex: 'male',
      livingStatus: 'unknown',
      version: 1,
      names: [],
      facts: [],
      relationships,
      externalIds: [],
      entries: [],
    };
  }

  it('a family line saves one relationship per parent', async () => {
    await chooseFoundSource();
    typeLocators();
    await newPerson(0, 'Eleuterio Alagon');
    await typeName(1, 'Antonio Alagon', [personHit('p1', 'Antonio Alagon')]);
    pressIn(nameRow(1), 'Yes, link');
    await typeName(2, 'Tomasa Pantillana', [personHit('p2', 'Tomasa Pantillana')]);
    pressIn(nameRow(2), 'Yes, link');

    press('Parents of …');
    const line = familyLine(0);
    expect(boxLabels(line).filter((text) => text === 'Parent').length).toBe(2);
    choose(line.querySelector<HTMLSelectElement>('[data-child] select')!, '0');
    const parents = line.querySelectorAll<HTMLSelectElement>('[data-parent] select');
    choose(parents[0], '1');
    choose(parents[1], '2');
    const type = line.querySelector<HTMLSelectElement>('[data-type] select')!;
    expect(type.value).toBe('birth');
    expect(type.options[0].textContent?.trim()).toBe('By birth');
    choose(type, 'step');
    typeLabelled(line, 'Quote', 'hijo legítimo');

    press('Married couple');
    const spouses = coupleLine(0).querySelectorAll<HTMLSelectElement>('[data-spouse] select');
    choose(spouses[0], '1');
    choose(spouses[1], '2');
    http.expectOne('/api/persons/p1').flush(relatedRead('p1', []));
    harness.detectChanges();
    expect(coupleLine(0).textContent).toContain('New');
    expect(root.textContent).toContain('3 names · 0 facts · 3 relationships');

    press('Save entry');
    const post = http.expectOne('/api/entries');
    expect(post.request.body.relationships).toEqual([
      { kind: 'parent_child', from: 'n1', to: 'n0', relationshipType: 'step', quote: 'hijo legítimo' },
      { kind: 'parent_child', from: 'n2', to: 'n0', relationshipType: 'step', quote: 'hijo legítimo' },
      { kind: 'couple', from: 'n1', to: 'n2' },
    ]);
    post.flush({ citationId: 'c9', sourceId: 's1' });
    await opened('c9');
  });

  it('a line the tree already holds is marked and its type is fixed', async () => {
    await chooseFoundSource();
    typeLocators();
    await typeName(0, 'Antonio Alagon', [personHit('p1', 'Antonio Alagon')]);
    pressIn(nameRow(0), 'Yes, link');
    await typeName(1, 'Agustin Alagon', [personHit('p2', 'Agustin Alagon')]);
    pressIn(nameRow(1), 'Yes, link');
    await newPerson(2, 'Eleuterio Alagon');

    press('Parents of …');
    press('Parents of …');
    choose(familyLine(0).querySelector<HTMLSelectElement>('[data-child] select')!, '0');
    choose(familyLine(0).querySelectorAll<HTMLSelectElement>('[data-parent] select')[0], '1');
    choose(familyLine(1).querySelector<HTMLSelectElement>('[data-child] select')!, '2');
    choose(familyLine(1).querySelectorAll<HTMLSelectElement>('[data-parent] select')[0], '0');
    expect(familyLine(0).textContent).not.toContain('Already in the tree');

    http.expectOne('/api/persons/p1').flush(
      relatedRead('p1', [
        {
          id: 'r1',
          kind: 'parent_child',
          relationshipType: 'adopted',
          status: 'proven',
          role: 'child',
          otherPerson: { personId: 'p2', sex: 'male', untrusted: { nameAsWritten: 'Agustin Alagon' } },
          order: 0,
          unsourced: false,
          citations: [],
        },
      ]),
    );
    harness.detectChanges();
    expect(familyLine(0).textContent).toContain('Already in the tree');
    const type = familyLine(0).querySelector<HTMLSelectElement>('[data-type] select')!;
    expect(type.disabled).toBe(true);
    expect(type.value).toBe('adopted');
    expect(type.selectedOptions[0].textContent?.trim()).toBe('Adopted');
    expect(familyLine(1).textContent).toContain('New');
    expect(familyLine(1).textContent).not.toContain('Already in the tree');
  });

  it('a family or couple line that is incomplete blocks saving', async () => {
    await chooseFoundSource();
    typeLocators();
    await newPerson(0, 'Eleuterio Alagon');
    await newPerson(1, 'Maria Lopez');

    press('Parents of …');
    press('Married couple');
    press('Save entry');
    http.expectNone('/api/entries');
    expect(familyLine(0).textContent).toContain('Choose the child and at least one parent.');
    expect(coupleLine(0).textContent).toContain('Choose both people.');

    choose(familyLine(0).querySelector<HTMLSelectElement>('[data-child] select')!, '0');
    choose(familyLine(0).querySelectorAll<HTMLSelectElement>('[data-parent] select')[0], '0');
    const spouses = coupleLine(0).querySelectorAll<HTMLSelectElement>('[data-spouse] select');
    choose(spouses[0], '1');
    choose(spouses[1], '1');
    press('Save entry');
    http.expectNone('/api/entries');
    expect(familyLine(0).textContent).toContain('A person cannot be on one line twice.');
    expect(coupleLine(0).textContent).toContain('A person cannot be on one line twice.');

    choose(familyLine(0).querySelectorAll<HTMLSelectElement>('[data-parent] select')[0], '1');
    choose(coupleLine(0).querySelectorAll<HTMLSelectElement>('[data-spouse] select')[1], '0');
    press('Save entry');
    http.expectOne('/api/entries').flush({ citationId: 'c9', sourceId: 's1' });
    await opened('c9');
  });

  describe('starting the next entry', () => {
    beforeEach(() => vi.spyOn(window, 'scrollTo').mockImplementation(() => undefined));

    async function fillRegister(entryNumber: string): Promise<void> {
      await chooseFoundSource();
      press('More details');
      type('#entry-book', '2');
      type('#entry-film', '007768837');
      type('#entry-folio', '84');
      type('#entry-image-number', '113');
      type('#entry-entry-number', entryNumber);
      await typeName(0, 'Eleuterio Alagon', []);
    }

    async function settle(): Promise<void> {
      await harness.fixture.whenStable();
      harness.detectChanges();
    }

    it('keeps the register and moves the number on', async () => {
      await fillRegister('461');
      press('Save and start the next entry');
      const post = http.expectOne('/api/entries');
      expect(post.request.body.names.length).toBe(1);
      post.flush({ citationId: 'c9', sourceId: 's1' });
      await settle();

      expect(TestBed.inject(Router).url).toBe('/citations/new');
      expect(root.querySelector<HTMLInputElement>('input[role="combobox"]')!.value).toBe('Maribojoc baptisms');
      expect(root.querySelector<HTMLInputElement>('#entry-film')!.value).toBe('007768837');
      expect(root.querySelector<HTMLInputElement>('#entry-folio')!.value).toBe('84');
      expect(root.querySelector<HTMLInputElement>('#entry-book')!.value).toBe('2');
      expect(root.querySelector<HTMLInputElement>('#entry-image-number')!.value).toBe('113');
      expect(root.querySelector<HTMLInputElement>('#entry-entry-number')!.value).toBe('462');
      expect(root.querySelectorAll<HTMLInputElement>('[data-name-box]').length).toBe(1);
      expect(nameRow(0).querySelector<HTMLInputElement>('[data-name-box]')!.value).toBe('');

      type('#entry-entry-number', '463');
      press('Save and start the next entry');
      const next = http.expectOne('/api/entries');
      expect(next.request.body.sourceId).toBe('s1');
      expect(next.request.body.citation.entryNumber).toBe('463');
      expect(next.request.body.names).toEqual([]);
      next.flush({ citationId: 'c10', sourceId: 's1' });
      await settle();
    });

    it('reads a person again for the next entry, since the save may have changed them', async () => {
      const person = { id: 'p1', sex: 'male', livingStatus: 'unknown', version: 1, names: [], relationships: [], externalIds: [], entries: [], facts: [] };
      await chooseFoundSource();
      typeLocators();
      await typeName(0, 'Antonio Alagon', [personHit('p1', 'Antonio Alagon')]);
      pressIn(nameRow(0), 'Yes, link');
      press('Birth');
      tick(factLine(0), 'Antonio Alagon');
      http.expectOne('/api/persons/p1').flush(person);
      press('Save and start the next entry');
      http.expectOne('/api/entries').flush({ citationId: 'c9', sourceId: 's1' });
      await settle();

      await typeName(0, 'Antonio Alagon', [personHit('p1', 'Antonio Alagon')]);
      pressIn(nameRow(0), 'Yes, link');
      press('Birth');
      tick(factLine(0), 'Antonio Alagon');
      http.expectOne('/api/persons/p1').flush(person);
    });

    it('leaves the entry number empty when it was not all digits', async () => {
      await fillRegister('461-A');
      press('Save and start the next entry');
      http.expectOne('/api/entries').flush({ citationId: 'c9', sourceId: 's1' });
      await settle();
      expect(root.querySelector<HTMLInputElement>('#entry-entry-number')!.value).toBe('');
      expect(root.querySelector<HTMLInputElement>('#entry-film')!.value).toBe('007768837');
    });

    it('keeps the width of a number written with leading zeros', async () => {
      await fillRegister('0099');
      press('Save and start the next entry');
      http.expectOne('/api/entries').flush({ citationId: 'c9', sourceId: 's1' });
      await settle();
      expect(root.querySelector<HTMLInputElement>('#entry-entry-number')!.value).toBe('0100');
    });

    it('chooses a source made by the save by its new ID', async () => {
      type('input[role="combobox"]', 'Libro de bautismos');
      root.querySelector<HTMLElement>('[role="option"]')!.click();
      harness.detectChanges();
      typeLocators();
      press('Save and start the next entry');
      http.expectOne('/api/entries').flush({ citationId: 'c9', sourceId: 's2' });
      await settle();
      expect(root.querySelector<HTMLInputElement>('input[role="combobox"]')!.value).toBe('Libro de bautismos');
      expect(root.textContent).not.toContain('is made when you save');
      type('#entry-entry-number', '113');
      press('Save and start the next entry');
      const body = http.expectOne('/api/entries').request.body;
      expect(body.sourceId).toBe('s2');
      expect('source' in body).toBe(false);
    });

    it('moves on and says so when the image did not save', async () => {
      await fillRegister('461');
      drop(new File([new Uint8Array([1])], 'page.png', { type: 'image/png' }));
      press('Save and start the next entry');
      http.expectOne('/api/entries').flush({ citationId: 'c9', sourceId: 's1' });
      http.expectOne('/api/citations/c9/media').flush({ message: 'no' }, { status: 500, statusText: 'Server Error' });
      await settle();

      expect(TestBed.inject(Router).url).toBe('/citations/new');
      expect(root.querySelector<HTMLInputElement>('#entry-entry-number')!.value).toBe('462');
      expect(root.textContent).toContain('Entry 461 was saved, but its image was not.');
      expect(root.querySelector<HTMLAnchorElement>('a[href="/citations/c9"]')).not.toBeNull();
      expect(root.querySelector('img')).toBeNull();
    });

    it('does not send the image of the last entry with the next one', async () => {
      await fillRegister('461');
      drop(new File([new Uint8Array([1])], 'page.png', { type: 'image/png' }));
      press('Save and start the next entry');
      http.expectOne('/api/entries').flush({ citationId: 'c9', sourceId: 's1' });
      http.expectOne('/api/citations/c9/media').flush({ id: 'm1', created: true });
      await settle();
      press('Save and start the next entry');
      http.expectOne('/api/entries').flush({ citationId: 'c10', sourceId: 's1' });
      http.expectNone('/api/citations/c10/media');
      await settle();
    });
  });
});
