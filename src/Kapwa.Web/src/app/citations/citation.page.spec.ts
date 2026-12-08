import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Router, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { routes } from '../app.routes';
import { splitKey } from './citation.page';
import { emptyFact, emptyForm, emptyName, formFromCitation } from './citation-form';
import { CitationView, HoldingView } from '../core/models';
import { commandItems, dialogDrawn, findButton, menuItem, noContent, openMenuFrom, openPopoverFrom, openRowMenu } from '../testing/dialog';
import { answerRepositorySearch, pendingRequest } from '../testing/http';

let http: HttpTestingController;
let root: HTMLElement;
let harness: RouterTestingHarness;

beforeEach(() => {
  vi.spyOn(URL, 'createObjectURL').mockReturnValue('blob:preview');
  URL.revokeObjectURL = vi.fn();
});

afterEach(() => vi.restoreAllMocks());

// jsdom draws no layout, so it has no way to scroll an element into view; a command list's choices ask it to.
if (!Element.prototype.scrollIntoView) {
  Element.prototype.scrollIntoView = () => undefined;
}

function type(selector: string, text: string): void {
  const input = root.querySelector<HTMLInputElement>(selector)!;
  input.value = text;
  input.dispatchEvent(new Event('input'));
  harness.detectChanges();
}

function press(text: string, within: ParentNode = root): void {
  findButton(within, text)!.click();
  harness.detectChanges();
}

/** Adds a fact line of the type, from the list the Add fact button opens. */
function addFact(type: string): void {
  openPopoverFrom(root.querySelector<HTMLElement>('[data-add-fact]')!)
    .find((item) => item.textContent?.trim() === type)!
    .click();
  harness.detectChanges();
}

/** Adds the name of the row to the tree as a new person, from the list its Link… button opens. */
function addToTree(row: HTMLElement): void {
  openPopoverFrom(findButton(row, 'Link…')!)
    .find((item) => item.hasAttribute('data-add-person'))!
    .click();
  harness.detectChanges();
}

/** The item with this text in the menu beside the save buttons, which it opens. */
function citationMenuItem(text: string): HTMLButtonElement {
  const items = openMenuFrom(root.querySelector<HTMLElement>('[data-save-bar] button.row-menu')!);
  return items.find((item) => item.textContent?.trim() === text)!;
}

describe('CitationPage', () => {
  beforeEach(async () => {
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

  it('keeps Cancel and both saves in the bar on a new citation, and nowhere else', () => {
    const bar = root.querySelector<HTMLElement>('[data-save-bar]')!;
    expect(findButton(bar, 'Save citation')).toBeDefined();
    expect(findButton(bar, 'Save and start the next citation')).toBeDefined();
    expect(Array.from(bar.querySelectorAll('a')).some((a) => a.textContent!.trim() === 'Cancel')).toBe(true);
    const saves = Array.from(root.querySelectorAll('button')).filter((b) => b.textContent!.trim().startsWith('Save'));
    expect(saves.length).toBe(2);
  });

  it('puts the scan and the form in panels the user can resize', () => {
    const group = root.querySelector('hlm-resizable-group')!;
    const panels = group.querySelectorAll('hlm-resizable-panel');
    expect(panels.length).toBe(2);
    expect(panels[0].querySelector('app-image-panel')).not.toBeNull();
    expect(panels[1].querySelector('[data-section="where"]')).not.toBeNull();
    expect(group.querySelector('hlm-resizable-handle')!.getAttribute('role')).toBe('separator');
  });

  it('opens every section on a new citation', () => {
    for (const section of ['where', 'names', 'facts', 'relationships']) {
      expect(root.querySelector(`[data-section="${section}"] button[brnAccordionTrigger]`)!.getAttribute('aria-expanded')).toBe('true');
    }
  });

  it('shows no link to a source on a new citation', () => {
    expect(root.querySelector('[data-source-link]')).toBeNull();
  });

  function typeLocators(): void {
    type('#citation-film', '1234');
    type('#citation-image-number', '57');
    type('#citation-entry-number', '112');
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

  it('saves a new citation in one request, then its image, then opens it', async () => {
    await chooseFoundSource();
    typeLocators();
    const file = new File([new Uint8Array([1, 2, 3])], 'page.png', { type: 'image/png' });
    drop(file);
    press('Save citation');
    const post = http.expectOne('/api/citations');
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

  async function chooseNewSource(title: string): Promise<void> {
    type('input[role="combobox"]', title);
    root.querySelector<HTMLElement>('[role="option"]')!.click();
    harness.detectChanges();
    press('More details');
  }

  function repositoryBox(): HTMLInputElement {
    return root.querySelectorAll<HTMLInputElement>('input[role="combobox"]')[1];
  }

  function typeRepository(text: string): void {
    const box = repositoryBox();
    box.value = text;
    box.dispatchEvent(new Event('input'));
    harness.detectChanges();
  }

  it('a new source sends its title and notes', async () => {
    await chooseNewSource('Libro de bautismos');
    type('#citation-source-notes', 'Damaged cover');
    typeLocators();
    press('Save citation');
    const post = http.expectOne('/api/citations');
    expect(post.request.body.source).toEqual({ title: 'Libro de bautismos', notes: 'Damaged cover' });
    expect('sourceId' in post.request.body).toBe(false);
    post.flush({ citationId: 'c9', sourceId: 's2' });
    http.expectNone('/api/citations/c9/media');
    await opened('c9');
  });

  it('a new source sends the repository picked and its note as one holding', async () => {
    await chooseNewSource('Libro de bautismos');
    typeRepository('Family');
    await answerRepositorySearch(http, 'Family', ['FamilySearch']);
    harness.detectChanges();
    root.querySelectorAll<HTMLElement>('[role="option"]')[0].click();
    harness.detectChanges();
    type('#citation-holding-note', 'film 1');
    typeLocators();
    press('Save citation');
    const post = http.expectOne('/api/citations');
    expect(post.request.body.source).toEqual({
      title: 'Libro de bautismos',
      holdings: [{ repositoryName: 'FamilySearch', note: 'film 1' }],
    });
    post.flush({ citationId: 'c9', sourceId: 's2' });
    await opened('c9');
  });

  it('a new source sends the repository link as its holding\'s url', async () => {
    await chooseNewSource('Libro de bautismos');
    typeRepository('Family');
    await answerRepositorySearch(http, 'Family', ['FamilySearch']);
    harness.detectChanges();
    root.querySelectorAll<HTMLElement>('[role="option"]')[0].click();
    harness.detectChanges();
    type('#citation-holding-note', 'film 1');
    type('#citation-holding-url', 'https://example.org/catalog/1');
    typeLocators();
    press('Save citation');
    const post = http.expectOne('/api/citations');
    expect(post.request.body.source).toEqual({
      title: 'Libro de bautismos',
      holdings: [{ repositoryName: 'FamilySearch', note: 'film 1', url: 'https://example.org/catalog/1' }],
    });
    post.flush({ citationId: 'c9', sourceId: 's2' });
    await opened('c9');
  });

  it('a new source sends a new repository by the name typed', async () => {
    await chooseNewSource('Libro de bautismos');
    typeRepository('Parish archive');
    await answerRepositorySearch(http, 'Parish archive', []);
    harness.detectChanges();
    const options = root.querySelectorAll<HTMLElement>('[role="option"]');
    expect(options[options.length - 1].textContent).toContain('New repository');
    options[options.length - 1].click();
    harness.detectChanges();
    typeLocators();
    press('Save citation');
    const post = http.expectOne('/api/citations');
    expect(post.request.body.source).toEqual({ title: 'Libro de bautismos', holdings: [{ repositoryName: 'Parish archive' }] });
    post.flush({ citationId: 'c9', sourceId: 's2' });
    await opened('c9');
  });

  it('a new source with a repository typed but not chosen says to choose one', async () => {
    await chooseNewSource('Libro de bautismos');
    typeRepository('Parish archive');
    typeLocators();
    press('Save citation');
    http.match((r) => r.url === '/api/search');
    http.expectNone('/api/citations');
    expect(root.textContent).toContain('Choose a repository or add a new one.');
  });

  it('counts a chosen image as an unsaved change', () => {
    const status = root.querySelector<HTMLElement>('[data-save-bar] [role="status"]')!;
    expect(status.textContent!.trim()).toBe('');
    drop(new File(['x'], 'page.png', { type: 'image/png' }));
    expect(status.textContent!.trim()).toBe('Unsaved changes');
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
    expect(root.querySelector('#citation-film')).not.toBeNull();
    expect(root.querySelector('#citation-folio')).not.toBeNull();
    const more = root.querySelector<HTMLElement>('hlm-collapsible-content')!;
    expect(more.getAttribute('data-state')).toBe('closed');
    expect(more.querySelector('#citation-book')).not.toBeNull();
    expect(more.querySelector('#citation-record-id')).not.toBeNull();
    press('More details');
    expect(more.getAttribute('data-state')).toBe('open');
    for (const id of ['#citation-book', '#citation-url', '#citation-access-date', '#citation-record-id', '#citation-notes']) {
      expect(more.querySelector(id)).not.toBeNull();
    }
    expect(root.querySelector('#citation-holding-note')).toBeNull();
  });

  it('does not save without a source or a way to find the citation', () => {
    press('Save citation');
    http.expectNone(() => true);
    expect(root.textContent).toContain('Choose a source or add a new one.');
    expect(root.textContent).toContain('Give a FamilySearch record ID, or all of film, image number and entry number.');
  });

  it('a save the server refuses shows why and keeps what was typed', async () => {
    await chooseFoundSource();
    typeLocators();
    press('Save citation');
    http
      .expectOne('/api/citations')
      .flush({ code: 'citation_exists', message: 'This citation is already in the tree.' }, { status: 400, statusText: 'Bad Request' });
    await harness.fixture.whenStable();
    harness.detectChanges();
    expect(root.textContent).toContain('This citation is already in the tree.');
    expect(root.querySelector<HTMLInputElement>('#citation-film')!.value).toBe('1234');
    expect(findButton(root, 'Save citation')!.disabled).toBe(false);
  });

  it('ignores a second press while a save runs', async () => {
    await chooseFoundSource();
    typeLocators();
    press('Save citation');
    press('Save citation');
    const post = http.expectOne('/api/citations');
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

  /** The line under a name's row, which holds its question, its search, its removed marker and its message. */
  function nameExtra(index: number): HTMLElement {
    return nameRow(index).nextElementSibling as HTMLElement;
  }


  function changeLink(index: number): void {
    menuItem(nameRow(index), 'Change link')!.click();
    harness.detectChanges();
  }

  it('a name typed once becomes a new person, a link or a name only', async () => {
    await chooseFoundSource();
    typeLocators();
    await typeName(0, 'Eleuterio Alagon', []);
    addToTree(nameRow(0));
    const select = nameRow(0).querySelector<HTMLSelectElement>('select')!;
    expect(select.options[0].value).toBe('unknown');
    select.value = 'male';
    select.dispatchEvent(new Event('change'));
    harness.detectChanges();
    expect(nameRow(0).textContent).toContain('New person');

    await typeName(1, 'Antonio Alagon', [personHit('p1', 'Antonio Alagon')]);
    expect(nameExtra(1).textContent).toContain('Same person?');
    pressIn(nameExtra(1), 'Yes, link');
    expect(nameExtra(1)?.textContent ?? '').not.toContain('Same person?');

    await typeName(2, 'Vicente Pantillana', [], 'padrino');
    expect(root.querySelectorAll('[data-name-row]').length).toBe(4);

    press('Save citation');
    const post = http.expectOne('/api/citations');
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
    press('Save citation');
    http.expectNone('/api/citations');
    expect(nameExtra(0).textContent).toContain('Answer whether this is the same person.');

    pressIn(nameExtra(0), 'No');
    expect(nameExtra(0)?.textContent ?? '').not.toContain('Same person?');
    press('Save citation');
    const post = http.expectOne('/api/citations');
    expect(post.request.body.names).toEqual([{ ref: 'n0', nameAsWritten: 'Antonio Alagon' }]);
    post.flush({ citationId: 'c9', sourceId: 's1' });
    await opened('c9');
  });

  it('says how many people share a name and a description with no name blocks saving', async () => {
    await chooseFoundSource();
    typeLocators();
    await typeName(0, 'Antonio Alagon', [personHit('p1', 'Antonio Alagon'), personHit('p2', 'antonio alagon'), personHit('p3', 'Antonio Alagon Sr')]);
    expect(nameExtra(0).textContent).toContain('2 people in the tree have this name');
    expect(nameExtra(0)?.textContent ?? '').not.toContain('Same person?');

    const described = nameRow(1).querySelector<HTMLInputElement>('[data-description-box]')!;
    described.value = 'padrino';
    described.dispatchEvent(new Event('input'));
    harness.detectChanges();
    press('Save citation');
    http.expectNone('/api/citations');
    expect(nameExtra(1).textContent).toContain('Type the name, or clear this row.');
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
    openPopoverFrom(findButton(nameRow(0), 'Link…')!);
    // Opening searches the tree for the name as written, at once.
    const first = http.expectOne((r) => r.url === '/api/search' && r.params.get('q') === 'Pbro. D. Silvestre Martinez' && r.params.get('kind') === 'person');
    first.flush({ kind: 'person', truncated: false, results: [] });
    TestBed.tick();
    expect(document.body.querySelector('.cdk-overlay-container')!.textContent).toContain('No one in the tree by that name.');
    const finder = document.body.querySelector<HTMLInputElement>('.cdk-overlay-container input[data-slot="command-input"]')!;
    expect(finder.value).toBe('Pbro. D. Silvestre Martinez');
    // The name is selected, so typing replaces it.
    expect([finder.selectionStart, finder.selectionEnd]).toEqual([0, finder.value.length]);
    finder.value = 'Silvestre';
    finder.dispatchEvent(new Event('input'));
    const request = await vi.waitFor(() =>
      http.expectOne((r) => r.url === '/api/search' && r.params.get('q') === 'Silvestre' && r.params.get('kind') === 'person'),
    );
    request.flush({ kind: 'person', truncated: false, results: [personHit('p7', 'Silvestre Martinez', 'Pbro. D. Silvestre')] });
    TestBed.tick();
    const [option] = commandItems().filter((item) => item.hasAttribute('data-person-option'));
    expect(option.textContent).toContain('Pbro. D. Silvestre');
    option.click();
    harness.detectChanges();
    expect(nameRow(0).querySelector('a[href="/persons/p7"]')).not.toBeNull();

    press('Save citation');
    const post = http.expectOne('/api/citations');
    expect(post.request.body.names).toEqual([{ ref: 'n0', nameAsWritten: 'Pbro. D. Silvestre Martinez', personId: 'p7' }]);
    post.flush({ citationId: 'c9', sourceId: 's1' });
    await opened('c9');
  });

  it('offers the people written the same way first when linking a name', async () => {
    await typeName(0, 'Eleuterio Alagon', []);
    const items = openPopoverFrom(findButton(nameRow(0), 'Link…')!);
    expect(items.map((item) => item.textContent?.trim())).toEqual(['Add “Eleuterio Alagon” to the tree']);
    http
      .expectOne((r) => r.url === '/api/search' && r.params.get('q') === 'Eleuterio Alagon')
      .flush({ kind: 'person', truncated: false, results: [personHit('p2', 'Antonio Alagon'), personHit('p1', 'Eleuterio Alagon')] });
    TestBed.tick();
    const overlay = document.body.querySelector<HTMLElement>('.cdk-overlay-container')!;
    expect(Array.from(overlay.querySelectorAll('[data-slot="command-group-label"]')).map((l) => l.textContent?.trim())).toEqual([
      'Same name',
      'Other people',
    ]);
    const people = commandItems().filter((item) => item.hasAttribute('data-person-option'));
    expect(people.map((item) => item.textContent?.trim())).toEqual(['Eleuterio Alagon', 'Antonio Alagon']);
    people[0].click();
    harness.detectChanges();
    expect(nameRow(0).querySelector('a[href="/persons/p1"]')).not.toBeNull();
    http.expectNone((r) => r.url === '/api/search');
  });

  it('Change returns a linked row to a name only', async () => {
    await typeName(0, 'Eleuterio Alagon', []);
    addToTree(nameRow(0));
    changeLink(0);
    expect(nameRow(0).textContent).toContain('Not linked');
    expect(findButton(nameRow(0), 'Link…')).toBeDefined();
  });

  async function newPerson(index: number, text: string): Promise<void> {
    await typeName(index, text, []);
    addToTree(nameRow(index));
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

  it('adds a fact from one list of types that narrows as a type is typed', () => {
    const items = openPopoverFrom(root.querySelector<HTMLElement>('[data-add-fact]')!);
    expect(items.map((item) => item.textContent?.trim())).toEqual([
      'Baptism',
      'Birth',
      'Legitimacy',
      'Marriage',
      'Residence',
      'Marital status',
      'Occupation',
      'Death',
      'Burial',
    ]);
    const box = document.body.querySelector<HTMLInputElement>('.cdk-overlay-container input[data-slot="command-input"]')!;
    box.value = 'bur';
    box.dispatchEvent(new Event('input'));
    TestBed.tick();
    expect(items.filter((item) => !item.hasAttribute('data-hidden')).map((item) => item.textContent?.trim())).toEqual(['Burial']);
    items.find((item) => item.textContent?.trim() === 'Burial')!.click();
    harness.detectChanges();
    expect(root.querySelectorAll('[data-fact-line]').length).toBe(1);
    expect(factLine(0).textContent).toContain('Burial');
  });

  it('a fact line shows only the boxes its type uses', () => {
    addFact('Baptism');
    let labels = boxLabels(factLine(0));
    expect(labels).toContain('Date');
    expect(labels).not.toContain('Quote');
    expect(labels).not.toContain('Value');
    expect(factLine(0).querySelector('app-typeahead')).not.toBeNull();

    addFact('Legitimacy');
    labels = boxLabels(factLine(0));
    expect(labels).toContain('Legitimacy');
    expect(labels).toContain('Date');
    expect(factLine(0).querySelector('app-typeahead')).toBeNull();

    addFact('Death');
    expect(boxLabels(factLine(0))).toContain('Cause');
    expect(boxLabels(factLine(0))).toContain('Date');
  });

  it('labels the value box with what the type\'s value is', () => {
    for (const [button, label] of [['Occupation', 'Occupation'], ['Legitimacy', 'Legitimacy'], ['Death', 'Cause'], ['Marital status', 'Status']]) {
      addFact(button);
      const labels = boxLabels(factLine(0));
      expect(labels).toContain(label);
      expect(labels).not.toContain('Value');
    }
  });

  it('a fact for two people is saved as one fact each, and a marriage as one fact for both', async () => {
    await chooseFoundSource();
    typeLocators();
    await newPerson(0, 'Eleuterio Alagon');
    await newPerson(1, 'Maria Lopez');

    addFact('Residence');
    tick(factLine(0), 'Eleuterio Alagon');
    tick(factLine(0), 'Maria Lopez');
    typeLabelled(factLine(0), 'Date', '1917');

    addFact('Marriage');
    const selects = factLine(0).querySelectorAll<HTMLSelectElement>('[data-who] select');
    expect(selects.length).toBe(2);
    choose(selects[0], '0');
    choose(selects[1], '1');
    typeLabelled(factLine(0), 'Date', '1914-02-03');

    press('Save citation');
    const post = http.expectOne('/api/citations');
    expect(post.request.body.facts).toEqual([
      { type: 'residence', participants: [{ name: 'n0', role: 'subject' }], date: '1917' },
      { type: 'residence', participants: [{ name: 'n1', role: 'subject' }], date: '1917' },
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
    addFact('Birth');
    addFact('Marriage');
    press('Save citation');
    http.expectNone('/api/citations');
    expect(factLine(1).textContent).toContain('Choose who this fact is about.');
    expect(factLine(0).textContent).toContain('A marriage needs two different people.');
    const selects = factLine(0).querySelectorAll<HTMLSelectElement>('[data-who] select');
    choose(selects[0], '0');
    choose(selects[1], '0');
    press('Save citation');
    http.expectNone('/api/citations');
    expect(factLine(0).textContent).toContain('A marriage needs two different people.');
  });

  it('an unreadable date blocks saving and a readable one is shown in words', async () => {
    await chooseFoundSource();
    typeLocators();
    await newPerson(0, 'Eleuterio Alagon');
    addFact('Birth');
    tick(factLine(0), 'Eleuterio Alagon');
    typeLabelled(factLine(0), 'Date', '1917-10-14');
    expect(factLine(0).textContent).toContain('Shown as 14 October 1917');

    typeLabelled(factLine(0), 'Date', '31 Feb 1900');
    expect(factLine(0).textContent).toContain('Use a date like 1917-10-14, 1917-10, 1917, 14 Oct 1917 or abt 1917.');
    press('Save citation');
    http.expectNone('/api/citations');

    addFact('Occupation');
    tick(factLine(0), 'Eleuterio Alagon');
    typeLabelled(factLine(0), 'Date', '1917-10-14');
    expect(factLine(0).textContent).toContain('Shown as 14 October 1917');
    typeLabelled(factLine(0), 'Date', '31 Feb 1900');
    expect(factLine(0).textContent).toContain('Use a date like');
  });

  it('saves the record date with the citation and blocks one it cannot read', async () => {
    await chooseFoundSource();
    typeLocators();
    type('#citation-date-as-written', 'catorce de Octubre');
    type('#citation-date', '1917-10-14');
    expect(root.textContent).toContain('Shown as 14 October 1917');
    press('Save citation');
    const post = http.expectOne('/api/citations');
    expect(post.request.body.citation.dateAsWritten).toBe('catorce de Octubre');
    expect(post.request.body.citation.date).toBe('1917-10-14');
    post.flush({ citationId: 'c9', sourceId: 's1' });
    await opened('c9');
  });

  it('sends no record date when both boxes are blank', async () => {
    await chooseFoundSource();
    typeLocators();
    press('Save citation');
    const post = http.expectOne('/api/citations');
    expect('dateAsWritten' in post.request.body.citation).toBe(false);
    expect('date' in post.request.body.citation).toBe(false);
    post.flush({ citationId: 'c9', sourceId: 's1' });
    await opened('c9');
  });

  it('does not save a record date it cannot read', async () => {
    await chooseFoundSource();
    typeLocators();
    type('#citation-date', 'sometime');
    press('Save citation');
    http.expectNone('/api/citations');
    expect(root.textContent).toContain('Use a date like 1917-10-14, 1917-10, 1917, 14 Oct 1917 or abt 1917.');
  });

  it('a fact the person already has can be cited instead of written again', async () => {
    await chooseFoundSource();
    typeLocators();
    await typeName(0, 'Antonio Alagon', [personHit('p1', 'Antonio Alagon')]);
    pressIn(nameExtra(0), 'Yes, link');
    await newPerson(1, 'Eleuterio Alagon');

    addFact('Birth');
    tick(factLine(0), 'Eleuterio Alagon');
    http.expectNone('/api/persons/p1');
    expect(factLine(0).textContent).not.toContain('Same as');

    addFact('Birth');
    tick(factLine(0), 'Antonio Alagon');
    const read = http.expectOne('/api/persons/p1');
    read.flush({
      id: 'p1',
      sex: 'male',
      livingStatus: 'unknown',
      version: 1,
      names: [],
      relationships: [],
      externalIds: [],
      namedIn: [],
      facts: [
        {
          id: 'f1',
          type: 'birth',
          kind: 'event',
          untrusted: { value: null },
          date: { normalized: 'abt 1891', sortDate: '1891-01-01', qualifier: 'about', calendar: 'gregorian' },
          participants: [],
          order: 0,
          unsourced: false,
          citations: [],
        },
        {
          id: 'f2',
          type: 'death',
          kind: 'event',
          untrusted: { value: null },
          date: { normalized: '1950', sortDate: '1950-01-01', qualifier: 'exact', calendar: 'gregorian' },
          participants: [],
          order: 1,
          unsourced: false,
          citations: [],
        },
      ],
    });
    harness.detectChanges();
    const line = factLine(0);
    expect(line.textContent).toContain('A new fact');
    expect(line.textContent).toContain('Same as: abt 1891');
    expect(line.textContent).not.toContain('1950');
    const same = Array.from(line.querySelectorAll<HTMLInputElement>('input[type="radio"]'))[1];
    same.click();
    harness.detectChanges();
    expect(boxLabels(line)).not.toContain('Date');

    // A second line for the same person asks nothing more of the server, and does not offer the fact the first line cites:
    // a citation cites a fact once.
    addFact('Birth');
    tick(factLine(0), 'Antonio Alagon');
    http.expectNone('/api/persons/p1');
    expect(factLine(0).textContent).not.toContain('Same as: abt 1891');
  });

  it('a cited fact is let go when its name stops being that person', async () => {
    await chooseFoundSource();
    typeLocators();
    await typeName(0, 'Antonio Alagon', [personHit('p1', 'Antonio Alagon')]);
    pressIn(nameExtra(0), 'Yes, link');
    addFact('Birth');
    tick(factLine(0), 'Antonio Alagon');
    http.expectOne('/api/persons/p1').flush({
      id: 'p1',
      sex: 'male',
      livingStatus: 'unknown',
      version: 1,
      names: [],
      relationships: [],
      externalIds: [],
      namedIn: [],
      facts: [
        {
          id: 'f1',
          type: 'birth',
          kind: 'event',
          untrusted: { value: null },
          date: { normalized: 'abt 1891', sortDate: '1891-01-01', qualifier: 'about', calendar: 'gregorian' },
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
    expect(boxLabels(factLine(0))).not.toContain('Date');

    changeLink(0);
    addToTree(nameRow(0));
    expect(boxLabels(factLine(0))).toContain('Date');
    press('Save citation');
    const post = http.expectOne('/api/citations');
    expect(post.request.body.facts).toEqual([{ type: 'birth', participants: [{ name: 'n0', role: 'child' }] }]);
    post.flush({ citationId: 'c9', sourceId: 's1' });
    await opened('c9');
  });

  it('saves a cited fact by its ID', async () => {
    await chooseFoundSource();
    typeLocators();
    await typeName(0, 'Antonio Alagon', [personHit('p1', 'Antonio Alagon')]);
    pressIn(nameExtra(0), 'Yes, link');
    addFact('Birth');
    tick(factLine(0), 'Antonio Alagon');
    http.expectOne('/api/persons/p1').flush({
      id: 'p1',
      sex: 'male',
      livingStatus: 'unknown',
      version: 1,
      names: [],
      relationships: [],
      externalIds: [],
      namedIn: [],
      facts: [
        {
          id: 'f1',
          type: 'birth',
          kind: 'event',
          untrusted: { value: null },
          date: { normalized: 'abt 1891', sortDate: '1891-01-01', qualifier: 'about', calendar: 'gregorian' },
          participants: [],
          order: 0,
          unsourced: false,
          citations: [],
        },
      ],
    });
    harness.detectChanges();
    typeLabelled(factLine(0), 'Date', '1891');
    factLine(0).querySelectorAll<HTMLInputElement>('input[type="radio"]')[1].click();
    harness.detectChanges();
    press('Save citation');
    const post = http.expectOne('/api/citations');
    expect(post.request.body.facts).toEqual([{ factId: 'f1' }]);
    post.flush({ citationId: 'c9', sourceId: 's1' });
    await opened('c9');
  });

  function familyLine(index: number): HTMLElement {
    return root.querySelectorAll<HTMLElement>('[data-family-line]')[index];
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
      namedIn: [],
    };
  }

  it('a family line saves one relationship per parent', async () => {
    await chooseFoundSource();
    typeLocators();
    await newPerson(0, 'Eleuterio Alagon');
    await typeName(1, 'Antonio Alagon', [personHit('p1', 'Antonio Alagon')]);
    pressIn(nameExtra(1), 'Yes, link');
    await typeName(2, 'Tomasa Pantillana', [personHit('p2', 'Tomasa Pantillana')]);
    pressIn(nameExtra(2), 'Yes, link');

    press('Add parents');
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
    expect(boxLabels(line)).not.toContain('Quote');

    harness.detectChanges();
    expect(root.textContent).toContain('3 names · 0 facts · 2 relationships');

    press('Save citation');
    const post = http.expectOne('/api/citations');
    expect(post.request.body.relationships).toEqual([
      { from: 'n1', to: 'n0', relationshipType: 'step' },
      { from: 'n2', to: 'n0', relationshipType: 'step' },
    ]);
    post.flush({ citationId: 'c9', sourceId: 's1' });
    await opened('c9');
  });

  it('has no married couple line and saves a family line without a kind', async () => {
    await chooseFoundSource();
    typeLocators();
    await newPerson(0, 'Eleuterio Alagon');
    await newPerson(1, 'Antonio Alagon');

    expect(Array.from(root.querySelectorAll('button')).map((b) => b.textContent?.trim())).not.toContain('Married couple');
    press('Add parents');
    const line = familyLine(0);
    choose(line.querySelector<HTMLSelectElement>('[data-child] select')!, '0');
    choose(line.querySelectorAll<HTMLSelectElement>('[data-parent] select')[0], '1');
    press('Save citation');
    const post = http.expectOne('/api/citations');
    expect(post.request.body.relationships).toEqual([{ from: 'n1', to: 'n0', relationshipType: 'birth' }]);
    post.flush({ citationId: 'c9', sourceId: 's1' });
    await opened('c9');
  });

  it('a line the tree already holds is marked and its type is fixed', async () => {
    await chooseFoundSource();
    typeLocators();
    await typeName(0, 'Antonio Alagon', [personHit('p1', 'Antonio Alagon')]);
    pressIn(nameExtra(0), 'Yes, link');
    await typeName(1, 'Agustin Alagon', [personHit('p2', 'Agustin Alagon')]);
    pressIn(nameExtra(1), 'Yes, link');
    await newPerson(2, 'Eleuterio Alagon');

    press('Add parents');
    press('Add parents');
    choose(familyLine(1).querySelector<HTMLSelectElement>('[data-child] select')!, '0');
    choose(familyLine(1).querySelectorAll<HTMLSelectElement>('[data-parent] select')[0], '1');
    choose(familyLine(0).querySelector<HTMLSelectElement>('[data-child] select')!, '2');
    choose(familyLine(0).querySelectorAll<HTMLSelectElement>('[data-parent] select')[0], '0');
    expect(familyLine(1).textContent).not.toContain('Already in the tree');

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
    expect(familyLine(1).textContent).toContain('Already in the tree');
    const type = familyLine(1).querySelector<HTMLSelectElement>('[data-type] select')!;
    expect(type.disabled).toBe(true);
    expect(type.value).toBe('adopted');
    expect(type.selectedOptions[0].textContent?.trim()).toBe('Adopted');
    expect(familyLine(0).textContent).toContain('New');
    expect(familyLine(0).textContent).not.toContain('Already in the tree');
  });

  it('a family line that is incomplete blocks saving', async () => {
    await chooseFoundSource();
    typeLocators();
    await newPerson(0, 'Eleuterio Alagon');
    await newPerson(1, 'Maria Lopez');

    press('Add parents');
    press('Save citation');
    http.expectNone('/api/citations');
    expect(familyLine(0).textContent).toContain('Choose the child and at least one parent.');

    choose(familyLine(0).querySelector<HTMLSelectElement>('[data-child] select')!, '0');
    choose(familyLine(0).querySelectorAll<HTMLSelectElement>('[data-parent] select')[0], '0');
    press('Save citation');
    http.expectNone('/api/citations');
    expect(familyLine(0).textContent).toContain('A person cannot be on one line twice.');

    choose(familyLine(0).querySelectorAll<HTMLSelectElement>('[data-parent] select')[0], '1');
    press('Save citation');
    http.expectOne('/api/citations').flush({ citationId: 'c9', sourceId: 's1' });
    await opened('c9');
  });

  it('two family lines for the same parent and child block saving', async () => {
    await chooseFoundSource();
    typeLocators();
    await newPerson(0, 'Eleuterio Alagon');
    await newPerson(1, 'Maria Lopez');

    for (let line = 0; line < 2; line++) {
      press('Add parents');
      choose(familyLine(0).querySelector<HTMLSelectElement>('[data-child] select')!, '0');
      choose(familyLine(0).querySelectorAll<HTMLSelectElement>('[data-parent] select')[0], '1');
    }
    press('Save citation');
    http.expectNone('/api/citations');
    expect(root.querySelectorAll('[data-family-line]').length).toBe(2);
    expect(root.textContent).toContain("This citation already states that a parent here is this child's parent.");
  });

  describe('starting the next citation', () => {
    beforeEach(() => vi.spyOn(window, 'scrollTo').mockImplementation(() => undefined));

    async function fillRegister(entryNumber: string): Promise<void> {
      await chooseFoundSource();
      press('More details');
      type('#citation-book', '2');
      type('#citation-film', '007768837');
      type('#citation-folio', '84');
      type('#citation-image-number', '113');
      type('#citation-entry-number', entryNumber);
      await typeName(0, 'Eleuterio Alagon', []);
    }

    async function settle(): Promise<void> {
      await harness.fixture.whenStable();
      harness.detectChanges();
    }

    it('keeps the register and moves the number on', async () => {
      await fillRegister('461');
      press('Save and start the next citation');
      const post = http.expectOne('/api/citations');
      expect(post.request.body.names.length).toBe(1);
      post.flush({ citationId: 'c9', sourceId: 's1' });
      await settle();

      expect(TestBed.inject(Router).url).toBe('/citations/new');
      expect(root.querySelector<HTMLInputElement>('input[role="combobox"]')!.value).toBe('Maribojoc baptisms');
      expect(root.querySelector<HTMLInputElement>('#citation-film')!.value).toBe('007768837');
      expect(root.querySelector<HTMLInputElement>('#citation-folio')!.value).toBe('84');
      expect(root.querySelector<HTMLInputElement>('#citation-book')!.value).toBe('2');
      expect(root.querySelector<HTMLInputElement>('#citation-image-number')!.value).toBe('113');
      expect(root.querySelector<HTMLInputElement>('#citation-entry-number')!.value).toBe('462');
      expect(root.querySelectorAll<HTMLInputElement>('[data-name-box]').length).toBe(1);
      expect(nameRow(0).querySelector<HTMLInputElement>('[data-name-box]')!.value).toBe('');

      type('#citation-entry-number', '463');
      press('Save and start the next citation');
      const next = http.expectOne('/api/citations');
      expect(next.request.body.sourceId).toBe('s1');
      expect(next.request.body.citation.entryNumber).toBe('463');
      expect(next.request.body.names).toEqual([]);
      next.flush({ citationId: 'c10', sourceId: 's1' });
      await settle();
    });

    it('reads a person again for the next citation, since the save may have changed them', async () => {
      const person = { id: 'p1', sex: 'male', livingStatus: 'unknown', version: 1, names: [], relationships: [], externalIds: [], namedIn: [], facts: [] };
      await chooseFoundSource();
      typeLocators();
      await typeName(0, 'Antonio Alagon', [personHit('p1', 'Antonio Alagon')]);
      pressIn(nameExtra(0), 'Yes, link');
      addFact('Birth');
      tick(factLine(0), 'Antonio Alagon');
      http.expectOne('/api/persons/p1').flush(person);
      press('Save and start the next citation');
      http.expectOne('/api/citations').flush({ citationId: 'c9', sourceId: 's1' });
      await settle();

      await typeName(0, 'Antonio Alagon', [personHit('p1', 'Antonio Alagon')]);
      pressIn(nameExtra(0), 'Yes, link');
      addFact('Birth');
      tick(factLine(0), 'Antonio Alagon');
      http.expectOne('/api/persons/p1').flush(person);
    });

    it('leaves the entry number empty when it was not all digits', async () => {
      await fillRegister('461-A');
      press('Save and start the next citation');
      http.expectOne('/api/citations').flush({ citationId: 'c9', sourceId: 's1' });
      await settle();
      expect(root.querySelector<HTMLInputElement>('#citation-entry-number')!.value).toBe('');
      expect(root.querySelector<HTMLInputElement>('#citation-film')!.value).toBe('007768837');
    });

    it('keeps the width of a number written with leading zeros', async () => {
      await fillRegister('0099');
      press('Save and start the next citation');
      http.expectOne('/api/citations').flush({ citationId: 'c9', sourceId: 's1' });
      await settle();
      expect(root.querySelector<HTMLInputElement>('#citation-entry-number')!.value).toBe('0100');
    });

    it('chooses a source made by the save by its new ID', async () => {
      type('input[role="combobox"]', 'Libro de bautismos');
      root.querySelector<HTMLElement>('[role="option"]')!.click();
      harness.detectChanges();
      typeLocators();
      press('Save and start the next citation');
      http.expectOne('/api/citations').flush({ citationId: 'c9', sourceId: 's2' });
      await settle();
      expect(root.querySelector<HTMLInputElement>('input[role="combobox"]')!.value).toBe('Libro de bautismos');
      expect(root.textContent).not.toContain('is made when you save');
      type('#citation-entry-number', '113');
      press('Save and start the next citation');
      const body = http.expectOne('/api/citations').request.body;
      expect(body.sourceId).toBe('s2');
      expect('source' in body).toBe(false);
    });

    it('moves on and says so when the image did not save', async () => {
      await fillRegister('461');
      drop(new File([new Uint8Array([1])], 'page.png', { type: 'image/png' }));
      press('Save and start the next citation');
      http.expectOne('/api/citations').flush({ citationId: 'c9', sourceId: 's1' });
      http.expectOne('/api/citations/c9/media').flush({ message: 'no' }, { status: 500, statusText: 'Server Error' });
      await settle();

      expect(TestBed.inject(Router).url).toBe('/citations/new');
      expect(root.querySelector<HTMLInputElement>('#citation-entry-number')!.value).toBe('462');
      expect(root.textContent).toContain('Entry 461 was saved, but its image was not.');
      expect(root.querySelector<HTMLAnchorElement>('a[href="/citations/c9"]')).not.toBeNull();
      expect(root.querySelector('img')).toBeNull();
    });

    it('does not send the image of the last citation with the next one', async () => {
      await fillRegister('461');
      drop(new File([new Uint8Array([1])], 'page.png', { type: 'image/png' }));
      press('Save and start the next citation');
      http.expectOne('/api/citations').flush({ citationId: 'c9', sourceId: 's1' });
      http.expectOne('/api/citations/c9/media').flush({ id: 'm1', created: true });
      await settle();
      press('Save and start the next citation');
      http.expectOne('/api/citations').flush({ citationId: 'c10', sourceId: 's1' });
      http.expectNone('/api/citations/c10/media');
      await settle();
    });
  });
});

describe('CitationPage on an existing citation', () => {
  function stored(overrides: Partial<CitationView> = {}): CitationView {
    const alagon = { personId: 'p1', sex: 'male', untrusted: { nameAsWritten: 'Eleuterio Alagon' } };
    return {
      id: 'c1',
      version: 1,
      source: { id: 's1', holdings: [], untrusted: { title: 'Libro de bautismos', notes: null, dateAsWritten: null } },
      folioSide: null,
      accessDate: null,
      untrusted: { book: null, folio: '84', entryNumber: '461', film: '007768837', imageNumber: '113', url: null, notes: null, dateAsWritten: null },
      media: [{ mediaId: 'm1', citationId: 'c1', contentType: 'image/png', byteSize: 3, sha256: 'x', untrusted: { caption: null } }],
      externalIds: [],
      names: [
        { id: 'n1', position: 0, untrusted: { nameAsWritten: 'Eleuterio Alagon', description: null }, person: alagon },
        { id: 'n2', position: 1, untrusted: { nameAsWritten: 'Vicente Pantillana', description: 'padrino' }, person: null },
      ],
      cites: [
        {
          citationLinkId: 'l1',
          position: 0,
          targetType: 'fact',
          targetId: 'f1',
          conclusionType: 'baptism',
          targetDeleted: false,
          persons: [alagon],
          fact: {
            untrusted: { value: null },
            participants: [{ personId: 'p1', role: 'child', untrusted: { roleAsWritten: null, nameAsWritten: 'Eleuterio' } }],
            date: { normalized: '1917-10-14', sortDate: '1917-10-14', qualifier: 'exact', calendar: 'gregorian' },
            place: { id: 'pl1', untrusted: { name: 'Jandig' } },
          },
          citedByCount: 1,
        },
        {
          citationLinkId: 'l2',
          position: 1,
          targetType: 'fact',
          targetId: 'f2',
          conclusionType: 'legitimacy',
          targetDeleted: false,
          persons: [alagon],
          fact: {
            untrusted: { value: 'legitimate' },
            participants: [{ personId: 'p1', role: 'child', untrusted: { roleAsWritten: null, nameAsWritten: 'Eleuterio' } }],
            date: null,
            place: null,
          },
          citedByCount: 1,
        },
        {
          citationLinkId: 'l3',
          position: 2,
          targetType: 'fact',
          targetId: 'f3',
          conclusionType: null,
          targetDeleted: true,
          persons: [],
          citedByCount: 0,
        },
      ],
      ...overrides,
    };
  }

  async function open(search = '', body: CitationView = stored()): Promise<void> {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter(routes)] });
    http = TestBed.inject(HttpTestingController);
    harness = await RouterTestingHarness.create();
    const navigation = harness.navigateByUrl(`/citations/c1${search}`);
    await vi.waitFor(() => http.expectOne('/api/auth/me').flush({ userId: 'u1', userName: 'owner' }));
    (await pendingRequest(http, '/api/citations/c1')).flush(body);
    await navigation;
    await settle();
    root = harness.routeNativeElement as HTMLElement;
  }

  async function settle(): Promise<void> {
    await harness.fixture.whenStable();
    harness.detectChanges();
  }

  const saveChanges = () => findButton(root, 'Save changes')!;

  /** Opens a stored fact's editor with the line's Edit button, which is an icon named for the fact and its people. */
  function pressEdit(line: HTMLElement): void {
    line.querySelector<HTMLButtonElement>('button[aria-label^="Edit "]')!.click();
    harness.detectChanges();
  }

  /** Removes a stored fact with the Remove in its menu. */
  function removeFact(line: HTMLElement): void {
    menuItem(line, 'Remove')!.click();
    harness.detectChanges();
  }

  /** Whether the section's heading says it is open. */
  function isOpen(section: string): boolean {
    return root.querySelector(`[data-section="${section}"] button[brnAccordionTrigger]`)!.getAttribute('aria-expanded') === 'true';
  }

  it('folds where it is away under a heading that sums it up, and keeps the rest open', async () => {
    await open();
    expect(isOpen('where')).toBe(false);
    expect(isOpen('names')).toBe(true);
    expect(isOpen('facts')).toBe(true);
    expect(isOpen('relationships')).toBe(true);
    const where = root.querySelector<HTMLElement>('[data-section="where"]')!;
    expect(where.querySelector('h2')!.textContent).toContain('Where it is');
    expect(where.querySelector('[data-summary]')!.textContent).toBe('Folio 84 · Entry 461 · Film 007768837 · Image 113');

    // Open, its fields are right below, so the summary steps aside until it folds again.
    const trigger = where.querySelector<HTMLButtonElement>('button[brnAccordionTrigger]')!;
    trigger.click();
    await settle();
    expect(isOpen('where')).toBe(true);
    expect(where.querySelector('[data-summary]')).toBeNull();
    type('#citation-folio', '85');
    trigger.click();
    await settle();
    expect(where.querySelector('[data-summary]')!.textContent).toBe('Folio 85 · Entry 461 · Film 007768837 · Image 113');
  });

  it('opens and flags a folded section when a save finds something to fix in it', async () => {
    await open();
    type('#citation-film', '');
    expect(isOpen('where')).toBe(false);
    press('Save changes');
    expect(isOpen('where')).toBe(true);
    expect(root.querySelector('[data-section="where"] h2')!.textContent).toContain('Needs attention');
    expect(root.querySelector('[data-section="names"] h2')!.textContent).not.toContain('Needs attention');
    http.expectNone('/api/citations/c1');
  });

  it('keeps the sections as they were when the citation is read again after a save', async () => {
    await open();
    root.querySelector<HTMLButtonElement>('[data-section="where"] button[brnAccordionTrigger]')!.click();
    root.querySelector<HTMLButtonElement>('[data-section="facts"] button[brnAccordionTrigger]')!.click();
    await settle();
    type('#citation-folio', '85');
    press('Save changes');
    http.expectOne((r) => r.url === '/api/citations/c1' && r.method === 'PUT').flush(null, noContent);
    (await pendingRequest(http, '/api/citations/c1')).flush(stored());
    await settle();
    expect(isOpen('where')).toBe(true);
    expect(isOpen('facts')).toBe(false);
  });

  it('keeps the save buttons in a bar that says when something is unsaved', async () => {
    await open();
    const bar = root.querySelector<HTMLElement>('[data-save-bar]')!;
    expect(bar.textContent).not.toContain('Unsaved changes');
    expect(findButton(bar, 'Discard changes')!.disabled).toBe(true);
    expect(findButton(bar, 'Save changes')!.disabled).toBe(true);

    type('#citation-folio', '85');
    expect(bar.querySelector('[role="status"]')!.textContent!.trim()).toBe('Unsaved changes');
    expect(findButton(bar, 'Discard changes')!.disabled).toBe(false);
    expect(findButton(bar, 'Save changes')!.disabled).toBe(false);

    // The bar is the one place to save: it stays in view while the form scrolls under it.
    const form = root.querySelector('form')!;
    expect(form.firstElementChild).toBe(bar);
    const saves = Array.from(form.querySelectorAll('button')).filter((b) => b.textContent!.trim() === 'Save changes');
    expect(saves.length).toBe(1);
    expect(bar.contains(saves[0])).toBe(true);
  });

  it('shows each name as a table row with its link and moves linking and removing into menus', async () => {
    const linked = { personId: 'p2', sex: 'male', untrusted: { nameAsWritten: 'Antonio Alagon' } };
    await open('', {
      ...stored(),
      names: [
        { id: 'n1', position: 0, untrusted: { nameAsWritten: 'Antonio Alagon', description: null }, person: linked },
        { id: 'n2', position: 1, untrusted: { nameAsWritten: 'Vicente Pantillana', description: 'padrino' }, person: null },
      ],
    });
    const table = root.querySelector('table')!;
    expect(Array.from(table.querySelectorAll('th')).map((h) => h.textContent?.trim())).toEqual(['Name as written', 'Described as', 'Person']);
    const heading = root.querySelector('[data-section="names"] h2')!;
    expect(heading.querySelector('[data-summary]')!.textContent).toBe('2 names');
    expect(heading.textContent).toContain('1 not linked');
    const rows = Array.from(root.querySelectorAll<HTMLElement>('tr[data-name-row]'));
    expect(rows.length).toBe(3);

    const link = rows[0].querySelector<HTMLAnchorElement>('a[href="/persons/p2"]')!;
    expect(link.textContent?.trim()).toBe('Antonio Alagon');
    expect(rows[1].textContent).toContain('Not linked');
    expect(rows[0].textContent).not.toContain('Not linked');

    const items = openPopoverFrom(findButton(rows[1], 'Link…')!);
    expect(items.map((i) => i.textContent?.trim())).toEqual(['Add “Vicente Pantillana” to the tree']);
    items[0].click();
    harness.detectChanges();
    expect(rows[1].textContent).toContain('New person');
    expect(rows[1].querySelector('select')).not.toBeNull();

    const menu = rows[0].querySelector<HTMLButtonElement>('button[aria-label="Actions for Antonio Alagon"]')!;
    expect(menu).not.toBeNull();
    expect(openRowMenu(rows[0]).map((i) => i.textContent?.trim())).toEqual(['Change link', 'Remove from this citation']);
    for (const row of rows) {
      const texts = Array.from(row.querySelectorAll('button')).map((b) => b.textContent?.trim());
      expect(texts).not.toContain('Remove');
      expect(texts).not.toContain('Change');
    }

    expect(rows[2].querySelector<HTMLInputElement>('[data-name-box]')!.placeholder).toBe('Add another name…');
    expect(rows[1].querySelector('[data-name-box]')!.getAttribute('aria-label')).toBe('Name as written, row 2');
    expect(rows[1].querySelector('[data-description-box]')!.getAttribute('aria-label')).toBe('Described as, row 2');
  });

  it('editing the source from a citation keeps its holdings', async () => {
    const base = stored();
    const parish = { id: 'h1', repositoryId: 'r1', untrusted: { repositoryName: 'Parish', note: 'original', url: null } };
    await open('', { ...base, source: { ...base.source, holdings: [parish] } });
    citationMenuItem('Edit source').click();
    await dialogDrawn('app-source-dialog');
    const title = document.body.querySelector<HTMLInputElement>('#source-title')!;
    title.value = 'Libro de bautismos 1917';
    title.dispatchEvent(new Event('input'));
    document.body.querySelector<HTMLButtonElement>('app-source-dialog button[type="submit"]')!.click();
    const first = http.expectOne('/api/sources/s1');
    expect(first.request.method).toBe('PUT');
    expect(first.request.body.holdings).toEqual([{ repositoryName: 'Parish', note: 'original', url: null }]);
    first.flush(null, noContent);
    const filmSearch = { id: 'h2', repositoryId: 'r2', untrusted: { repositoryName: 'FamilySearch', note: null, url: null } };
    (await pendingRequest(http, '/api/citations/c1')).flush({
      ...base,
      source: { ...base.source, holdings: [parish, filmSearch], untrusted: { title: 'Libro de bautismos 1917', notes: null, dateAsWritten: null } },
    });
    await settle();

    citationMenuItem('Edit source').click();
    await vi.waitFor(() => expect(document.body.querySelectorAll('app-source-dialog').length).toBe(1));
    await dialogDrawn('app-source-dialog');
    document.body.querySelector<HTMLButtonElement>('app-source-dialog button[type="submit"]')!.click();
    const second = http.expectOne('/api/sources/s1');
    expect(second.request.body.holdings).toEqual([
      { repositoryName: 'Parish', note: 'original', url: null },
      { repositoryName: 'FamilySearch', note: null, url: null },
    ]);
    second.flush(null, noContent);
    await pendingRequest(http, '/api/citations/c1');
  });

  it('editing the source from a citation sends its date back', async () => {
    const base = stored();
    const date = { normalized: '1903', sortDate: '1903-01-01', qualifier: 'exact', calendar: 'gregorian' };
    const source = { ...base.source, date, untrusted: { ...base.source.untrusted, dateAsWritten: 'Censo' } };
    await open('', { ...base, source });
    citationMenuItem('Edit source').click();
    await dialogDrawn('app-source-dialog');
    expect(document.body.querySelector<HTMLInputElement>('#source-date')!.value).toBe('1903');
    expect(document.body.querySelector<HTMLInputElement>('#source-date-as-written')!.value).toBe('Censo');
    const title = document.body.querySelector<HTMLInputElement>('#source-title')!;
    title.value = 'Libro de bautismos 1917';
    title.dispatchEvent(new Event('input'));
    document.body.querySelector<HTMLButtonElement>('app-source-dialog button[type="submit"]')!.click();
    const put = http.expectOne('/api/sources/s1');
    expect(put.request.body.date).toBe('1903');
    expect(put.request.body.dateAsWritten).toBe('Censo');
    put.flush(null, noContent);
    await pendingRequest(http, '/api/citations/c1');
  });

  it("editing the source from a citation keeps its holdings' links", async () => {
    const base = stored();
    const parish = { id: 'h1', repositoryId: 'r1', untrusted: { repositoryName: 'Parish', note: null, url: 'https://example.org/parish' } };
    await open('', { ...base, source: { ...base.source, holdings: [parish] } });
    citationMenuItem('Edit source').click();
    await dialogDrawn('app-source-dialog');
    document.body.querySelector<HTMLButtonElement>('app-source-dialog button[type="submit"]')!.click();
    const put = http.expectOne('/api/sources/s1');
    expect(put.request.body.holdings).toEqual([{ repositoryName: 'Parish', note: null, url: 'https://example.org/parish' }]);
    put.flush(null, noContent);
    await pendingRequest(http, '/api/citations/c1');
  });

  it('hides the scan on request below the wide layout and shows it again', async () => {
    await open();
    const panel = root.querySelector('app-image-panel')!;
    const figure = () => panel.querySelector('figure')!;
    const controls = () => panel.querySelector('button[aria-label="Zoom in"]')!.parentElement!;
    const hideButton = findButton(root, 'Hide scan')!;
    // One row of controls: the panel's buttons sit in the viewer's toolbar, above the image.
    const toolbar = controls().parentElement!;
    expect(findButton(toolbar, 'Hide scan')).toBe(hideButton);
    expect(findButton(toolbar, 'Add an image')).toBeDefined();
    expect(hideButton.compareDocumentPosition(figure()) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
    expect(hideButton.classList).toContain('lg:hidden');
    expect(figure().classList).toContain('lg:flex-1');
    expect(figure().classList).not.toContain('max-lg:hidden');

    hideButton.click();
    await settle();
    expect(figure().classList).toContain('max-lg:hidden');
    expect(figure().classList).toContain('lg:flex-1');
    expect(controls().classList).toContain('max-lg:hidden');
    expect(findButton(root, 'Hide scan')).toBeUndefined();

    findButton(root, 'Show scan')!.click();
    await settle();
    expect(figure().classList).not.toContain('max-lg:hidden');
    expect(findButton(root, 'Hide scan')).toBeDefined();
  });

  it('opens with the split the user last dragged to', async () => {
    window.localStorage.setItem(splitKey, JSON.stringify([35, 65]));
    try {
      await open();
      const panels = root.querySelectorAll<HTMLElement>('hlm-resizable-panel');
      expect(panels[0].style.flex).toMatch(/^35 1 0/);
      expect(panels[1].style.flex).toMatch(/^65 1 0/);
    } finally {
      window.localStorage.clear();
    }
  });

  it('restores a draft kept before fact lines carried person IDs without marking its stored facts changed', async () => {
    const kept = formFromCitation(stored());
    // Such a draft had the names alone, where the people are now.
    const oldLine = (line: object) =>
      Object.fromEntries(Object.entries(line).map(([field, value]) => (field === 'citedPersons' ? ['personNames', (value as { name: string }[]).map((p) => p.name)] : [field, value])));
    const old = { ...kept, facts: kept.facts.map(oldLine) };
    window.localStorage.setItem('kapwa.citationDraft.c1', JSON.stringify({ savedAt: 1, form: old }));
    try {
      await open();
      press('Restore');
      harness.detectChanges();
      expect(root.querySelector('[data-save-bar]')!.textContent).not.toContain('Unsaved changes');
      expect(root.textContent).not.toContain('Changed · not saved yet');
      expect(root.textContent).toContain('Eleuterio Alagon');
    } finally {
      window.localStorage.clear();
    }
  });

  describe('its source\'s holding links', () => {
    const parish = { id: 'h1', repositoryId: 'r1', untrusted: { repositoryName: 'Parish', note: null, url: null } };
    const familySearch = { id: 'h2', repositoryId: 'r2', untrusted: { repositoryName: 'FamilySearch', note: null, url: 'https://example.org/catalog/1' } };

    function withHoldings(holdings: HoldingView[], url: string | null): CitationView {
      const base = stored();
      return { ...base, source: { ...base.source, holdings }, untrusted: { ...base.untrusted, url } };
    }

    it('a citation with no link lists the links of its source\'s holdings', async () => {
      await open('', withHoldings([parish, familySearch], null));
      const items = root.querySelectorAll<HTMLElement>('[data-source-links] li');
      expect(items.length).toBe(1);
      expect(items[0].textContent).toContain('FamilySearch');
      expect(items[0].querySelector('a[href="/repositories/r2"]')).not.toBeNull();
      const anchor = items[0].querySelector<HTMLAnchorElement>('app-web-link a')!;
      expect(anchor.getAttribute('href')).toBe('https://example.org/catalog/1');
    });

    it('a citation with a link of its own does not list its source\'s holding links', async () => {
      await open('', withHoldings([parish, familySearch], 'https://example.org/image/5'));
      expect(root.querySelector('[data-source-links]')).toBeNull();
    });

    it('a citation lists no holding links when no holding has one', async () => {
      await open('', withHoldings([parish], null));
      expect(root.querySelector('[data-source-links]')).toBeNull();
    });
  });

  it("links the source title under the heading to the source's page", async () => {
    await open();
    const link = root.querySelector<HTMLAnchorElement>('[data-source-link]')!;
    expect(link.textContent!.trim()).toBe('Libro de bautismos');
    expect(link.getAttribute('href')).toBe('/sources/s1');
    expect(root.querySelector('h1')!.contains(link)).toBe(false);
  });

  it("links the source title to the source's page when it is the heading", async () => {
    const base = stored();
    await open('', { ...base, untrusted: { ...base.untrusted, entryNumber: null, folio: null } });
    const link = root.querySelector<HTMLAnchorElement>('h1 [data-source-link]')!;
    expect(link.textContent!.trim()).toBe('Libro de bautismos');
    expect(link.getAttribute('href')).toBe('/sources/s1');
  });

  it('opens filled and saves only what changed', async () => {
    await open();
    expect(root.querySelector('h1')!.textContent).toContain('Entry 461, folio 84');
    expect(root.textContent).toContain('Libro de bautismos');
    expect(root.querySelector<HTMLInputElement>('#name-0')!.value).toBe('Eleuterio Alagon');
    expect(root.querySelector<HTMLInputElement>('#name-1')!.value).toBe('Vicente Pantillana');
    const baptism = root.querySelector<HTMLElement>('#link-l1')!;
    expect(baptism.textContent).toContain('14 October 1917');
    expect(saveChanges().disabled).toBe(true);

    pressEdit(baptism);
    type('#fact-0-date', '1917-10-15');
    type('#citation-folio', '85');
    expect(baptism.textContent).toContain('Changed · not saved yet');
    expect(root.querySelector('#link-l2')!.textContent).not.toContain('Changed');
    expect(saveChanges().disabled).toBe(false);

    press('Save changes');
    const put = http.expectOne((r) => r.url === '/api/citations/c1' && r.method === 'PUT');
    expect(put.request.method).toBe('PUT');
    const body = put.request.body;
    expect('source' in body || 'sourceId' in body).toBe(false);
    expect(body.citation.folio).toBe('85');
    expect(body.facts).toEqual([
      { citationLinkId: 'l1', value: undefined, date: '1917-10-15', placeId: 'pl1' },
    ].map((fact) => JSON.parse(JSON.stringify(fact))));
    expect(body.names.map((n: { id: string }) => n.id)).toEqual(['n1', 'n2']);
    expect(body.names[0].personId).toBe('p1');
    put.flush(null, noContent);
    const reload = await pendingRequest(http, '/api/citations/c1');
    // Until the citation is read again the form still differs from what was loaded, and a second press must not save it twice.
    harness.detectChanges();
    expect(saveChanges().disabled).toBe(true);
    root.querySelector('form')!.dispatchEvent(new Event('submit'));
    http.expectNone((r) => r.url === '/api/citations/c1' && r.method === 'PUT');
    reload.flush(stored({ untrusted: { ...stored().untrusted, folio: '85' } }));
    await settle();
    expect(saveChanges().disabled).toBe(true);

    type('#citation-folio', '86');
    press('Save changes');
    const second = http.expectOne((r) => r.url === '/api/citations/c1' && r.method === 'PUT');
    expect(second.request.body.citation.folio).toBe('86');
    expect('facts' in second.request.body && second.request.body.facts.length).toBeFalsy();
    second.flush(null, noContent);
    (await pendingRequest(http, '/api/citations/c1')).flush(stored());
  });

  it("says the source's date under a stored citation that has none", async () => {
    const dated = { ...stored().source, date: { normalized: '1903', sortDate: '1903-01-01', qualifier: 'exact', calendar: 'gregorian' } };
    await open('', stored({ source: dated }));
    expect(root.textContent).toContain('The source is dated 1903');

    http.verify();
    TestBed.resetTestingModule();
    const own = { normalized: '1917-10-14', sortDate: '1917-10-14', qualifier: 'exact', calendar: 'gregorian' };
    await open('', stored({ source: dated, date: own, untrusted: { ...stored().untrusted, dateAsWritten: 'catorce de Octubre' } }));
    expect(root.textContent).not.toContain('The source is dated');
    expect(root.querySelector<HTMLInputElement>('#citation-date')!.value).toBe('1917-10-14');
    expect(root.querySelector<HTMLInputElement>('#citation-date-as-written')!.value).toBe('catorce de Octubre');
  });

  it('says why beside a closed line whose date cannot be read', async () => {
    await open();
    const baptism = root.querySelector<HTMLElement>('#link-l1')!;
    pressEdit(baptism);
    type('#fact-0-date', '14 Octo 1917');
    press('Close', baptism);
    press('Save changes');
    http.expectNone((r) => r.url === '/api/citations/c1' && r.method === 'PUT');
    expect(baptism.querySelector('[role="alert"]')!.textContent).toContain('Use a date like');
  });

  it('chooses the side of the folio with one press, and clears it with another', async () => {
    await open();
    const side = root.querySelector<HTMLElement>('[data-side]')!;
    expect(side.getAttribute('aria-labelledby')).toBe('citation-side-label');
    press('Verso', side);
    expect(findButton(side, 'Verso')!.getAttribute('data-state')).toBe('on');
    press('Save changes');
    const put = http.expectOne((r) => r.url === '/api/citations/c1' && r.method === 'PUT');
    expect(put.request.body.citation.folioSide).toBe('verso');
    put.flush(null, noContent);
    (await pendingRequest(http, '/api/citations/c1')).flush({ ...stored(), folioSide: 'verso' });
    await settle();
    press('Verso', side);
    expect(findButton(side, 'Verso')!.getAttribute('data-state')).toBe('off');
    expect(root.querySelector('[data-save-bar] [role="status"]')!.textContent!.trim()).toBe('Unsaved changes');
  });

  it('names the parent and child on the button that edits a stored relationship', async () => {
    await open('', related());
    const buttons = Array.from(root.querySelectorAll<HTMLButtonElement>('button[data-edit-relationship]'));
    expect(buttons.length).toBeGreaterThan(0);
    expect(buttons[0].getAttribute('aria-label')).toMatch(/^Edit relationship of .+ to .+$/);
    expect(buttons[0].textContent?.trim()).toBe('');
  });

  it('returns what was loaded when changes are discarded', async () => {
    await open();
    type('#name-1', 'Someone else');
    expect(saveChanges().disabled).toBe(false);
    press('Discard changes');
    expect(root.querySelector<HTMLInputElement>('#name-1')!.value).toBe('Vicente Pantillana');
    expect(saveChanges().disabled).toBe(true);
    http.expectNone(() => true);
  });

  it('uploads an image added to a saved citation at once and keeps unsaved edits', async () => {
    await open('?imageFailed=1');
    const sentence = 'The citation was saved, but its image was not. Add it again in the image panel.';
    expect(root.textContent).toContain(sentence);
    type('#name-1', 'Someone else');
    const file = new File([new Uint8Array([1, 2, 3])], 'page.png', { type: 'image/png' });
    const area = root.querySelector<HTMLElement>('[data-drop-area]')!;
    const drop = new Event('drop', { bubbles: true, cancelable: true });
    Object.defineProperty(drop, 'dataTransfer', { value: { files: [file] } });
    area.dispatchEvent(drop);
    const upload = http.expectOne('/api/citations/c1/media');
    expect(upload.request.method).toBe('POST');
    expect(upload.request.body).toBe(file);
    upload.flush({ id: 'm2', created: true });
    const media = { mediaId: 'm2', citationId: 'c1', contentType: 'image/png', byteSize: 3, sha256: 'y', untrusted: { caption: null } };
    (await pendingRequest(http, '/api/citations/c1')).flush(stored({ media: [...stored().media, media] }));
    await vi.waitFor(() => {
      harness.detectChanges();
      expect(root.textContent).not.toContain(sentence);
    });
    expect(root.querySelector<HTMLInputElement>('#name-1')!.value).toBe('Someone else');
    expect(root.textContent).toContain('1 of 2');
  });

  it('shows what a stored line holds, and a cite of a deleted fact as a line to remove', async () => {
    await open();
    const legitimacy = root.querySelector<HTMLElement>('#link-l2')!;
    expect(legitimacy.querySelector('#fact-1-value')).toBeNull();
    pressEdit(legitimacy);
    expect(legitimacy.querySelector<HTMLInputElement>('#fact-1-value')!.value).toBe('legitimate');

    const deleted = root.querySelector<HTMLElement>('#link-l3')!;
    expect(deleted.textContent).toContain('Cites a deleted fact');
    expect(Array.from(deleted.querySelectorAll('button')).map((b) => b.textContent?.trim())).toEqual(['Remove']);
    press('Remove', deleted);
    press('Save changes');
    const body = http.expectOne((r) => r.url === '/api/citations/c1' && r.method === 'PUT').request.body;
    expect(body.remove).toEqual({ citationLinkIds: ['l3'] });
    expect(root.querySelector('#link-l1')).not.toBeNull();
  });

  const person = (id: string, name: string) => ({ personId: id, sex: null, untrusted: { nameAsWritten: name } });

  /** The citation's baptism, then father to child, mother to child and grandfather to father, as the read gives them. */
  function related(types: string[] = ['birth', 'birth', 'adopted'], counts: number[] = [1, 1, 2], notes: string | null = null): CitationView {
    const child = person('p1', 'Eleuterio Alagon');
    const father = person('p2', 'Antonio Alagon');
    const mother = person('p3', 'Tomasa Pantillana');
    const grandfather = person('p4', 'Agustin Alagon');
    const cite = (link: string, target: string, position: number, from: typeof child, to: typeof child, index: number) => ({
      citationLinkId: link,
      position,
      targetType: 'relationship',
      targetId: target,
      conclusionType: 'parent_child',
      targetDeleted: false,
      persons: [from, to],
      relationship: { relationshipType: types[index], status: 'proven', untrusted: { notes } },
      citedByCount: counts[index],
    });
    const body = stored();
    return {
      ...body,
      cites: [
        body.cites[0],
        cite('l4', 'r1', 0, father, child, 0),
        cite('l5', 'r2', 1, mother, child, 1),
        cite('l6', 'r3', 2, grandfather, father, 2),
      ],
    };
  }

  const compact = (element: Element): string => (element.textContent ?? '').replace(/\s+/g, ' ');
  const familyLines = () => Array.from(root.querySelectorAll<HTMLElement>('[data-family-line]'));

  it('lists stored facts under the people they are about, each on one line with its edit button', async () => {
    const antonio = person('p2', 'Antonio Alagon');
    const aleja = person('p3', 'Aleja Ramasola');
    const cite = (link: string, type: string, position: number, persons: (typeof antonio)[]) => ({
      citationLinkId: link,
      position,
      targetType: 'fact',
      targetId: `f-${link}`,
      conclusionType: type,
      targetDeleted: false,
      persons,
      fact: {
        untrusted: { value: null },
        participants: persons.map((p) => ({ personId: p.personId, role: 'subject', untrusted: { roleAsWritten: null, nameAsWritten: null } })),
        date: null,
        place: null,
      },
      citedByCount: 1,
    });
    const body = stored();
    await open('', {
      ...body,
      names: [
        { id: 'n1', position: 0, untrusted: { nameAsWritten: 'Antonio Alagon', description: null }, person: antonio },
        { id: 'n2', position: 1, untrusted: { nameAsWritten: 'Aleja Ramasola', description: null }, person: aleja },
      ],
      cites: [
        cite('l1', 'marriage', 0, [antonio, aleja]),
        cite('l2', 'residence', 1, [aleja]),
        cite('l3', 'birth', 2, [antonio]),
      ],
    });
    const section = root.querySelector<HTMLElement>('app-fact-lines')!;
    expect(Array.from(section.querySelectorAll('h3')).map((h) => h.textContent?.trim())).toEqual([
      'Antonio Alagon and Aleja Ramasola',
      'Antonio Alagon',
      'Aleja Ramasola',
    ]);
    const birth = root.querySelector<HTMLElement>('#link-l3')!;
    // The heading names the people, so the line does not name them again.
    expect(birth.querySelector('[data-summary]')).not.toBeNull();
    expect(birth.querySelector('[data-summary]')!.textContent).not.toContain('Antonio Alagon');
    expect(birth.querySelector('input')).toBeNull();
    birth.querySelector<HTMLButtonElement>('button[aria-label="Edit Birth of Antonio Alagon"]')!.click();
    harness.detectChanges();
    expect(birth.querySelector('#fact-2-date')).not.toBeNull();
    expect(findButton(birth, 'Close')).toBeDefined();
    expect(birth.textContent).not.toContain('Changed');
    type('#fact-2-date', '1890');
    expect(birth.textContent).toContain('Changed · not saved yet');
    expect(openRowMenu(birth).map((item) => item.textContent?.trim())).toEqual(['Remove']);
  });

  it('opens a new fact and a new family right under the buttons that add them, with the cursor in their first field', async () => {
    const body = related();
    const vicente = person('p5', 'Vicente Pantillana');
    const names = body.names.map((name) => (name.id === 'n2' ? { ...name, person: vicente } : name));
    await open('', { ...body, names, cites: [...stored().cites.slice(0, 2), ...body.cites.slice(1, 3)] });
    const scrolled = vi.fn();
    const before = Element.prototype.scrollIntoView;
    Element.prototype.scrollIntoView = scrolled;
    try {
      const factLines = () => Array.from(root.querySelectorAll<HTMLElement>('[data-fact-line]'));
      const newFacts = () => factLines().filter((line) => line.hasAttribute('data-new'));
      expect(factLines().length).toBe(2);

      addFact('Baptism');
      await settle();
      const baptism = factLines()[0];
      expect(baptism.hasAttribute('data-new')).toBe(true);
      expect(baptism.textContent).toContain('New · not saved yet');
      expect(factLines().length).toBe(3);
      expect(baptism.contains(document.activeElement)).toBe(true);
      expect(scrolled.mock.contexts).toContain(baptism);

      addFact('Birth');
      await settle();
      expect(newFacts().map((line) => line.querySelector('.font-medium')!.textContent!.trim().slice(0, 5))).toEqual(['Birth', 'Bapti']);
      expect(factLines()[0]).toBe(newFacts()[0]);
      expect(factLines()[0].contains(document.activeElement)).toBe(true);

      press('Add parents');
      await settle();
      const lines = Array.from(root.querySelectorAll<HTMLElement>('[data-family-line]'));
      expect(lines.length).toBe(2);
      expect(lines[0].hasAttribute('data-stored')).toBe(false);
      expect(lines[0].contains(document.activeElement)).toBe(true);
      expect(document.activeElement).toBe(lines[0].querySelector('[data-child] select'));
      expect(scrolled.mock.contexts).toContain(lines[0]);

      // The lines are filled in where they now sit, and the page still sends them in the order they were added.
      for (const line of newFacts()) {
        const who = Array.from(line.querySelectorAll('label')).find((l) => l.textContent?.trim() === 'Eleuterio Alagon')!;
        who.querySelector<HTMLInputElement>('input[type="checkbox"]')!.click();
        harness.detectChanges();
      }
      http.match('/api/persons/p1').forEach((request) =>
        request.flush({ id: 'p1', sex: 'male', livingStatus: 'unknown', version: 1, names: [], facts: [], relationships: [], externalIds: [], namedIn: [] }),
      );
      harness.detectChanges();
      const choose = (select: HTMLSelectElement, value: string) => {
        select.value = value;
        select.dispatchEvent(new Event('change'));
        harness.detectChanges();
      };
      choose(lines[0].querySelector<HTMLSelectElement>('[data-child] select')!, '0');
      choose(lines[0].querySelectorAll<HTMLSelectElement>('[data-parent] select')[0], '1');
      press('Save changes');
      const sent = http.expectOne((r) => r.url === '/api/citations/c1' && r.method === 'PUT').request.body;
      expect(sent.facts.map((fact: { type: string }) => fact.type)).toEqual(['baptism', 'birth']);
      expect(sent.relationships.length).toBe(1);
    } finally {
      Element.prototype.scrollIntoView = before;
    }
  });

  describe('its stored relationships', () => {
    afterEach(() => {
      document.body.querySelectorAll('.cdk-overlay-container').forEach((c) => (c.innerHTML = ''));
    });

    async function editRelationship(line: HTMLElement, type: string, flushed: CitationView, id: string): Promise<void> {
      line.querySelector<HTMLButtonElement>('button[data-edit-relationship]')!.click();
      harness.detectChanges();
      await dialogDrawn('app-relationship-dialog');
      const select = document.body.querySelector<HTMLSelectElement>('#relationship-type')!;
      select.value = type;
      select.dispatchEvent(new Event('change'));
      TestBed.tick();
      document.body.querySelector<HTMLButtonElement>('app-relationship-dialog button[type="submit"]')!.click();
      const put = http.expectOne(`/api/relationships/${id}`);
      expect(put.request.method).toBe('PUT');
      expect(put.request.body.relationshipType).toBe(type);
      put.flush(null, noContent);
      (await pendingRequest(http, '/api/citations/c1')).flush(flushed);
      await settle();
    }

    it('shows as one line per family with what the tree holds', async () => {
      await open('', related());
      const lines = familyLines();
      expect(lines.length).toBe(2);
      for (const name of ['Eleuterio Alagon', 'Antonio Alagon', 'Tomasa Pantillana']) {
        expect(lines[0].textContent).toContain(name);
      }
      expect(compact(lines[0])).toContain('By birth · proven · cited by this citation only');
      expect(compact(lines[1])).toContain('Adopted · proven · cited by 2 citations');
      expect(lines[0].querySelector('select')).toBeNull();
      expect(lines[1].querySelector('select')).toBeNull();
      expect(root.querySelector('#link-l4')).not.toBeNull();
      expect(root.querySelector('#link-l5')).not.toBeNull();
      expect(root.querySelector('#link-l6')).not.toBeNull();
      expect(lines[0].querySelector('input')).toBeNull();
      expect(lines[1].querySelector('input')).toBeNull();
    });

    it('sends its notes back when edited from the citation', async () => {
      await open('', related(['birth', 'birth', 'adopted'], [1, 1, 2], 'kept'));
      root.querySelector<HTMLButtonElement>('#link-l4 button[data-edit-relationship]')!.click();
      harness.detectChanges();
      await dialogDrawn('app-relationship-dialog');
      expect(document.body.querySelector<HTMLTextAreaElement>('#relationship-notes')!.value).toBe('kept');
      const select = document.body.querySelector<HTMLSelectElement>('#relationship-status')!;
      select.value = 'challenged';
      select.dispatchEvent(new Event('change'));
      TestBed.tick();
      document.body.querySelector<HTMLButtonElement>('app-relationship-dialog button[type="submit"]')!.click();
      const first = http.expectOne('/api/relationships/r1');
      expect(first.request.body).toEqual({ relationshipType: 'birth', status: 'challenged', notes: 'kept' });
      first.flush(null, noContent);
      (await pendingRequest(http, '/api/citations/c1')).flush(related(['birth', 'birth', 'adopted'], [1, 1, 2], 'newer'));
      await settle();

      root.querySelector<HTMLButtonElement>('#link-l4 button[data-edit-relationship]')!.click();
      harness.detectChanges();
      await dialogDrawn('app-relationship-dialog');
      document.body.querySelector<HTMLButtonElement>('app-relationship-dialog button[type="submit"]')!.click();
      expect(http.expectOne('/api/relationships/r1').request.body.notes).toBe('newer');
    });

    it('sends the notes the tree holds, not those of a restored draft', async () => {
      const kept = formFromCitation(related(['birth', 'birth', 'adopted'], [1, 1, 2], 'older'));
      window.localStorage.setItem('kapwa.citationDraft.c1', JSON.stringify({ savedAt: 1, form: kept }));
      try {
        await open('', related(['birth', 'birth', 'adopted'], [1, 1, 2], 'current'));
        press('Restore');
        harness.detectChanges();
        root.querySelector<HTMLButtonElement>('#link-l4 button[data-edit-relationship]')!.click();
        harness.detectChanges();
        await dialogDrawn('app-relationship-dialog');
        expect(document.body.querySelector<HTMLTextAreaElement>('#relationship-notes')!.value).toBe('current');
        document.body.querySelector<HTMLButtonElement>('app-relationship-dialog button[type="submit"]')!.click();
        expect(http.expectOne('/api/relationships/r1').request.body.notes).toBe('current');
      } finally {
        window.localStorage.clear();
      }
    });

    it('is edited at once and keeps unsaved edits', async () => {
      await open('', related());
      type('#name-1', 'Someone else');
      await editRelationship(familyLines()[1], 'step', related(['birth', 'birth', 'step']), 'r3');
      expect(compact(familyLines()[1])).toContain('Step · proven · cited by 2 citations');
      expect(root.querySelector<HTMLInputElement>('#name-1')!.value).toBe('Someone else');
      expect(saveChanges().disabled).toBe(false);

      await editRelationship(root.querySelector<HTMLElement>('#link-l4')!, 'adopted', related(['adopted', 'birth', 'step']), 'r1');
      expect(familyLines().length).toBe(3);
      expect(compact(familyLines()[0])).toContain('Antonio Alagon');
      expect(compact(familyLines()[0])).not.toContain('Tomasa Pantillana');
      expect(compact(familyLines()[1])).toContain('Tomasa Pantillana');
      expect(root.querySelector<HTMLInputElement>('#name-1')!.value).toBe('Someone else');
    });
  });

  describe('deleting the citation', () => {
    afterEach(() => {
      document.body.querySelectorAll('.cdk-overlay-container').forEach((c) => (c.innerHTML = ''));
    });

    const dialog = () => document.body.querySelector<HTMLElement>('app-delete-citation-dialog')!;
    const startPageOpened = async () => {
      await vi.waitFor(() => http.expectOne('/api/auth/me').flush({ userId: 'u1', userName: 'owner' }));
      await vi.waitFor(() => expect(TestBed.inject(Router).url).toBe('/'));
    };
    const deleteRequest = (conclusions: string) =>
      http.expectOne((r) => r.url === '/api/citations/c1' && r.method === 'DELETE' && r.params.get('conclusions') === conclusions);

    it('deleting a citation asks what to do with what only it supports', async () => {
      await open('', related());
      type('#citation-folio', '90');
      citationMenuItem('Delete citation').click();
      await dialogDrawn('app-delete-citation-dialog');
      const text = (dialog().textContent ?? '').replace(/\s+/g, ' ');
      expect(text).toContain('Its 2 names and 4 citation links go with it.');
      expect(text).toContain('3 facts and relationships are cited by this citation only.');
      const [keep, remove] = Array.from(dialog().querySelectorAll<HTMLInputElement>('input[type="radio"]'));
      expect(keep.checked).toBe(true);
      expect(remove.checked).toBe(false);

      remove.click();
      TestBed.tick();
      findButton(dialog(), 'Delete')!.click();
      const request = deleteRequest('remove');
      request.flush(null, noContent);
      await startPageOpened();
    });

    it('shows no choice when other citations cite everything, and keeps it', async () => {
      const shared = related(['birth', 'birth', 'adopted'], [2, 2, 2]);
      await open('', { ...shared, cites: shared.cites.map((cite) => ({ ...cite, citedByCount: 2 })) });
      citationMenuItem('Delete citation').click();
      await dialogDrawn('app-delete-citation-dialog');
      expect(dialog().querySelector('input[type="radio"]')).toBeNull();
      expect(dialog().textContent).not.toContain('cited by this citation only');
      findButton(dialog(), 'Delete')!.click();
      deleteRequest('keep').flush(null, noContent);
      await startPageOpened();
    });

    it('shows the refusal and stays', async () => {
      await open();
      citationMenuItem('Delete citation').click();
      await dialogDrawn('app-delete-citation-dialog');
      findButton(dialog(), 'Delete')!.click();
      deleteRequest('keep').flush({ message: 'No.' }, { status: 409, statusText: 'Conflict' });
      TestBed.tick();
      expect(dialog().querySelector('[role="alert"]')).not.toBeNull();
      expect(TestBed.inject(Router).url).toBe('/citations/c1');
    });
  });

  describe('removing stored rows', () => {
    const marked = (element: Element) => compact(element).includes('Will be removed');
    const nameRow = (index: number) => root.querySelectorAll<HTMLElement>('[data-name-row]')[index];
    const nameExtra = (index: number) => nameRow(index).nextElementSibling as HTMLElement;
    const removeName = (index: number) => {
      menuItem(nameRow(index), 'Remove from this citation')!.click();
      harness.detectChanges();
    };

    it('waits for the save and can be brought back', async () => {
      await open('', related());
      removeName(1);
      press('Remove', familyLines()[1]);
      expect(marked(nameExtra(1))).toBe(true);
      expect(marked(familyLines()[1])).toBe(true);
      expect(familyLines()[1].textContent).not.toContain('only evidence');
      http.expectNone(() => true);

      press('Undo', nameExtra(1));
      expect(nameExtra(1)?.textContent ?? '').not.toContain('Will be removed');
      press('Save changes');
      const body = http.expectOne((r) => r.url === '/api/citations/c1' && r.method === 'PUT').request.body;
      expect(body.remove).toEqual({ citationLinkIds: ['l6'] });
      expect(body.names.map((n: { id: string }) => n.id)).toEqual(['n1', 'n2']);
    });

    it('sends a removed name by its ID and leaves it out of the names', async () => {
      await open('', related());
      removeName(1);
      press('Save changes');
      const body = http.expectOne((r) => r.url === '/api/citations/c1' && r.method === 'PUT').request.body;
      expect(body.remove).toEqual({ nameIds: ['n2'] });
      expect(body.names.map((n: { id: string }) => n.id)).toEqual(['n1']);
    });

    it('asks what to do with what only this citation supports, and keeps or removes as chosen', async () => {
      await open('', related());
      const first = familyLines()[0];
      press('Remove', first);
      expect(first.textContent).toContain('This citation is the only evidence for these 2 relationships.');
      press('Remove them too', first);
      expect(first.textContent).not.toContain('only evidence');
      expect(marked(first)).toBe(true);

      const baptism = root.querySelector<HTMLElement>('#link-l1')!;
      removeFact(baptism);
      expect(baptism.textContent).toContain('This citation is the only evidence for this fact.');
      press('Keep them, uncited', baptism);
      expect(marked(baptism)).toBe(true);

      press('Save changes');
      const body = http.expectOne((r) => r.url === '/api/citations/c1' && r.method === 'PUT').request.body;
      expect(body.remove).toEqual({ citationLinkIds: ['l1'], citationLinkIdsWithConclusion: ['l4', 'l5'] });
      expect(body.facts).toEqual([]);
    });

    it('puts a line back when its prompt is cancelled', async () => {
      await open('', related());
      press('Remove', familyLines()[0]);
      press('Cancel', familyLines()[0]);
      expect(marked(familyLines()[0])).toBe(false);
      expect(saveChanges().disabled).toBe(true);
    });

    it('does not offer a fact another line of the citation still cites', async () => {
      const body = stored();
      const twice = { ...body.cites[0], citationLinkId: 'l9', position: 5 };
      await open('', { ...body, cites: [...body.cites, twice] });
      removeFact(root.querySelector<HTMLElement>('#link-l1')!);
      expect(root.querySelector('#link-l1')!.textContent).not.toContain('only evidence');
      press('Save changes');
      expect(http.expectOne((r) => r.url === '/api/citations/c1' && r.method === 'PUT').request.body.remove).toEqual({ citationLinkIds: ['l1'] });
    });

    it('does not save while a new line still uses a removed name', async () => {
      await open('', related());
      addToTree(nameRow(1));
      addFact('Residence');
      const line = root.querySelector<HTMLElement>('[data-fact-line][data-new]')!;
      const who = line.querySelectorAll<HTMLInputElement>('input[type="checkbox"]');
      who[1].click();
      harness.detectChanges();
      removeName(1);
      press('Save changes');
      http.expectNone((r) => r.url === '/api/citations/c1' && r.method === 'PUT');
      expect(root.textContent).toContain('A fact or relationship below still uses this name.');
    });
  });
});

describe('CitationPage draft', () => {
  function stored(id: string): CitationView {
    return {
      id,
      version: 1,
      source: { id: 's1', holdings: [], untrusted: { title: 'Libro de bautismos', notes: null, dateAsWritten: null } },
      folioSide: null,
      accessDate: null,
      untrusted: { book: null, folio: '84', entryNumber: '461', film: '007768837', imageNumber: '113', url: null, notes: null, dateAsWritten: null },
      media: [],
      externalIds: [],
      names: [{ id: `n-${id}`, position: 0, untrusted: { nameAsWritten: `Name of ${id}`, description: null }, person: null }],
      cites: [],
    };
  }

  async function go(url: string, body?: CitationView): Promise<void> {
    const navigation = harness.navigateByUrl(url);
    await vi.waitFor(() => http.expectOne('/api/auth/me').flush({ userId: 'u1', userName: 'owner' }));
    if (body) {
      (await pendingRequest(http, `/api/citations/${body.id}`)).flush(body);
    }
    await navigation;
    await harness.fixture.whenStable();
    harness.detectChanges();
    root = harness.routeNativeElement as HTMLElement;
  }

  beforeEach(async () => {
    window.localStorage.clear();
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter(routes)] });
    http = TestBed.inject(HttpTestingController);
    harness = await RouterTestingHarness.create();
    const navigation = harness.navigateByUrl('/citations/new');
    await vi.waitFor(() => http.expectOne('/api/auth/me').flush({ userId: 'u1', userName: 'owner' }));
    await navigation;
    root = harness.routeNativeElement as HTMLElement;
  });

  afterEach(() => window.localStorage.clear());

  async function typeNewName(text: string): Promise<void> {
    type('[data-name-box]', text);
    const request = await vi.waitFor(() => http.expectOne((r) => r.url === '/api/search' && r.params.get('q') === text));
    request.flush({ kind: 'person', truncated: false, results: [] });
    harness.detectChanges();
  }

  const afterDebounce = () => new Promise<void>((resolve) => setTimeout(resolve, 600));
  const nameBox = () => root.querySelector<HTMLInputElement>('[data-name-box]')!;
  const noticeShown = () => root.textContent!.includes('Restore unsaved work from');

  it('offers kept work back as a question', async () => {
    await typeNewName('Eleuterio Alagon');
    await afterDebounce();
    await go('/');
    http.match(() => true);
    await go('/citations/new');
    const notice = root.querySelector<HTMLElement>('[data-draft-notice]')!;
    expect(notice.textContent).toMatch(/Restore unsaved work from .+\?/);
    expect(findButton(notice, 'Restore')).toBeDefined();
    expect(findButton(notice, 'Dismiss')).toBeDefined();
    expect(findButton(notice, 'Discard')).toBeUndefined();
  });

  it('what was typed is offered again after leaving', async () => {
    await typeNewName('Eleuterio Alagon');
    await afterDebounce();
    await go('/');
    http.match(() => true);
    await go('/citations/new');

    expect(noticeShown()).toBe(true);
    expect(nameBox().value).toBe('');
    press('Restore');
    expect(nameBox().value).toBe('Eleuterio Alagon');
    expect(noticeShown()).toBe(false);
  });

  it('a draft belongs to its citation', async () => {
    await go('/citations/a', stored('a'));
    type('#name-0', 'Typed on a');
    await afterDebounce();

    await go('/citations/b', stored('b'));
    expect(noticeShown()).toBe(false);
    expect(root.textContent).not.toContain('Typed on a');
    expect(root.querySelector<HTMLInputElement>('#name-0')!.value).toBe('Name of b');

    await go('/citations/new');
    expect(noticeShown()).toBe(false);
    expect(root.textContent).not.toContain('Typed on a');

    await go('/citations/a', stored('a'));
    expect(noticeShown()).toBe(true);
  });

  it('typing past the notice keeps what is typed in place of the older draft', async () => {
    await typeNewName('Eleuterio Alagon');
    await afterDebounce();
    await go('/');
    http.match(() => true);
    await go('/citations/new');
    expect(noticeShown()).toBe(true);

    await typeNewName('Vicente Pantillana');
    expect(noticeShown()).toBe(false);
    await afterDebounce();
    await go('/');
    http.match(() => true);
    await go('/citations/new');
    press('Restore');
    expect(nameBox().value).toBe('Vicente Pantillana');
  });

  it('keeps what was typed just before moving to another citation', async () => {
    await go('/citations/a', stored('a'));
    type('#name-0', 'Typed on a');
    await go('/citations/b', stored('b'));
    expect(noticeShown()).toBe(false);

    await go('/citations/a', stored('a'));
    expect(noticeShown()).toBe(true);
    press('Restore');
    expect(root.querySelector<HTMLInputElement>('#name-0')!.value).toBe('Typed on a');
  });

  it('a draft kept with a repository name opens with it chosen', async () => {
    await go('/');
    http.match(() => true);
    const { repositoryChosen: _chosen, holdingNote: _note, holdingUrl: _url, ...source } = {
      ...emptyForm().source,
      mode: 'new' as const,
      title: 'Libro de bautismos',
      repositoryName: 'Old archive',
    };
    window.localStorage.setItem('kapwa.citationDraft.new', JSON.stringify({ savedAt: 1, form: { ...emptyForm(), source } }));
    await go('/citations/new');
    expect(noticeShown()).toBe(true);
    press('Restore');
    type('#citation-film', '1234');
    type('#citation-image-number', '57');
    type('#citation-entry-number', '112');
    press('Save citation');
    const post = http.expectOne('/api/citations');
    expect(post.request.body.source).toEqual({ title: 'Libro de bautismos', holdings: [{ repositoryName: 'Old archive' }] });
  });

  it('a draft kept before the repository link opens with its holding', async () => {
    await go('/');
    http.match(() => true);
    const { holdingUrl: _url, ...source } = {
      ...emptyForm().source,
      mode: 'new' as const,
      title: 'Libro de bautismos',
      repositoryName: 'Old archive',
      repositoryChosen: true,
      holdingNote: 'film 2',
    };
    window.localStorage.setItem('kapwa.citationDraft.new', JSON.stringify({ savedAt: 1, form: { ...emptyForm(), source } }));
    await go('/citations/new');
    expect(noticeShown()).toBe(true);
    press('Restore');
    type('#citation-film', '1234');
    type('#citation-image-number', '57');
    type('#citation-entry-number', '112');
    press('Save citation');
    const post = http.expectOne('/api/citations');
    expect(post.request.body.source).toEqual({ title: 'Libro de bautismos', holdings: [{ repositoryName: 'Old archive', note: 'film 2' }] });
  });

  it('does not offer a draft kept by a screen whose form had other parts', async () => {
    await go('/');
    http.match(() => true);
    window.localStorage.setItem('kapwa.citationDraft.new', JSON.stringify({ savedAt: 1, form: { names: [] } }));
    await go('/citations/new');
    expect(noticeShown()).toBe(false);
  });

  it('does not offer a draft whose parts lack a field the form has now', async () => {
    const { recordId: _recordId, ...locator } = emptyForm().locator;
    const old = [
      { ...emptyForm(), names: [{ key: 0, id: null, nameAsWritten: 'Old' }] },
      { ...emptyForm(), locator },
      { ...emptyForm(), storedRelationships: [{ citationLinkId: 'l1', relationshipId: 'r1', quote: '' }] },
    ];
    for (const form of old) {
      await go('/');
      http.match(() => true);
      window.localStorage.setItem('kapwa.citationDraft.new', JSON.stringify({ savedAt: 1, form }));
      await go('/citations/new');
      expect(noticeShown()).toBe(false);
    }

    await go('/');
    http.match(() => true);
    const whole = { ...emptyForm(), names: [{ ...emptyName(0), nameAsWritten: 'Kept' }] };
    window.localStorage.setItem('kapwa.citationDraft.new', JSON.stringify({ savedAt: 1, form: whole }));
    await go('/citations/new');
    expect(noticeShown()).toBe(true);
    press('Restore');
    expect(root.querySelector<HTMLInputElement>('#name-0')!.value).toBe('Kept');
  });

  it('offers a draft kept before the record date', async () => {
    await go('/');
    http.match(() => true);
    const { dateAsWritten: _written, date: _date, ...locator } = emptyForm().locator;
    const form = { ...emptyForm(), locator: { ...locator, film: '1234' }, names: [{ ...emptyName(0), nameAsWritten: 'Kept' }] };
    window.localStorage.setItem('kapwa.citationDraft.new', JSON.stringify({ savedAt: 1, form }));
    await go('/citations/new');
    expect(noticeShown()).toBe(true);
    press('Restore');
    expect(root.querySelector<HTMLInputElement>('#citation-film')!.value).toBe('1234');
    expect(root.querySelector<HTMLInputElement>('#citation-date')!.value).toBe('');
  });

  it('offers a draft kept before fact lines carried person IDs', async () => {
    await go('/');
    http.match(() => true);
    const { citedPersons: _citedPersons, ...line } = { ...emptyFact(0, 'birth'), quote: 'Kept quote' };
    const fact = { ...line, personNames: [] };
    const form = { ...emptyForm(), names: [{ ...emptyName(0), nameAsWritten: 'Kept' }], facts: [fact] };
    window.localStorage.setItem('kapwa.citationDraft.new', JSON.stringify({ savedAt: 1, form }));
    await go('/citations/new');
    expect(noticeShown()).toBe(true);
    press('Restore');
    expect(root.querySelector<HTMLInputElement>('#name-0')!.value).toBe('Kept');
    expect(root.querySelectorAll('[data-fact-line]').length).toBe(1);
  });

  it('offers a draft kept with couple lines and drops them', async () => {
    await go('/');
    http.match(() => true);
    const couple = { citationLinkId: 'l1', relationshipId: 'r1', kind: 'couple', from: { personId: 'p1', name: 'A' }, to: { personId: 'p2', name: 'B' }, relationshipType: 'marriage', status: null, notes: '', quote: '', citedByCount: 1, removal: null };
    const source = { ...emptyForm().source, mode: 'new' as const, title: 'Libro de bautismos', repositoryName: 'Old archive', repositoryChosen: true };
    const form = { ...emptyForm(), source, names: [{ ...emptyName(0), nameAsWritten: 'Kept' }], couples: [{ key: 0, people: [-1, -1], quote: '' }], storedRelationships: [couple] };
    window.localStorage.setItem('kapwa.citationDraft.new', JSON.stringify({ savedAt: 1, form }));
    await go('/citations/new');
    expect(noticeShown()).toBe(true);
    press('Restore');
    expect(root.textContent).not.toContain('Married couple');
    expect(root.querySelector('[data-family-line]')).toBeNull();
    type('#citation-film', '1234');
    type('#citation-image-number', '57');
    type('#citation-entry-number', '112');
    press('Save citation');
    const post = http.expectOne('/api/citations');
    expect(post.request.body.relationships ?? []).toEqual([]);
  });

  it('offers a draft kept under the old key and moves it to the new one', async () => {
    await go('/');
    http.match(() => true);
    const kept = JSON.stringify({ savedAt: 1, form: { ...emptyForm(), names: [{ ...emptyName(0), nameAsWritten: 'Kept before' }] } });
    window.localStorage.setItem('kapwa.entryDraft.new', kept);
    await go('/citations/new');
    expect(noticeShown()).toBe(true);
    press('Restore');
    expect(root.querySelector<HTMLInputElement>('#name-0')!.value).toBe('Kept before');
    expect(window.localStorage.getItem('kapwa.citationDraft.new')).toBe(kept);
    expect(window.localStorage.getItem('kapwa.entryDraft.new')).toBeNull();
  });

  it('prefers the draft under the new key', async () => {
    await go('/');
    http.match(() => true);
    const draft = (name: string) => JSON.stringify({ savedAt: 1, form: { ...emptyForm(), names: [{ ...emptyName(0), nameAsWritten: name }] } });
    window.localStorage.setItem('kapwa.entryDraft.new', draft('Under the old key'));
    window.localStorage.setItem('kapwa.citationDraft.new', draft('Under the new key'));
    await go('/citations/new');
    expect(noticeShown()).toBe(true);
    press('Restore');
    expect(root.querySelector<HTMLInputElement>('#name-0')!.value).toBe('Under the new key');
    expect(window.localStorage.getItem('kapwa.entryDraft.new')).toBe(draft('Under the old key'));
  });

  it('saving or discarding clears the draft', async () => {
    await typeNewName('Eleuterio Alagon');
    await afterDebounce();
    await go('/');
    await go('/citations/new');
    press('Restore');
    type('input[role="combobox"]', 'Libro');
    root.querySelector<HTMLElement>('[role="option"]')!.click();
    harness.detectChanges();
    type('#citation-film', '1234');
    type('#citation-image-number', '57');
    type('#citation-entry-number', '112');
    press('Save citation');
    http.expectOne('/api/citations').flush({ citationId: 'c9', sourceId: 's1' });
    await vi.waitFor(() => http.expectOne('/api/auth/me').flush({ userId: 'u1', userName: 'owner' }));
    await vi.waitFor(() => expect(TestBed.inject(Router).url).toBe('/citations/c9'));
    http.match(() => true);
    await afterDebounce();
    await go('/citations/new');
    expect(noticeShown()).toBe(false);

    await go('/citations/a', stored('a'));
    type('#name-0', 'Typed on a');
    press('Discard changes');
    await afterDebounce();
    await go('/');
    await go('/citations/a', stored('a'));
    expect(noticeShown()).toBe(false);
  });
});
