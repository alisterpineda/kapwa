import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Router, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { routes } from '../app.routes';
import { splitKey } from './citation.page';
import { emptyFact, emptyForm, emptyName, emptyRepositoryRow, formFromCitation } from './citation-form';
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

/** Adds the name of the row to the tree as a new person, from the list its Link to a person… button opens. */
function addToTree(row: HTMLElement): void {
  openPopoverFrom(findButton(row, 'Link to a person…')!)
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
    type('#citation-locator', 'f. 84, no. 461');
  }

  /** Adds a row to the Repositories list and gives the number of rows there are. */
  function addRepositoryRow(): number {
    press('Add repository');
    return root.querySelectorAll('[data-repository-row]').length;
  }

  /** The Repository box of the row, which is the only search box of a row. */
  function repositoryBox(index: number): HTMLInputElement {
    return root.querySelectorAll<HTMLElement>('[data-repository-row]')[index].querySelector<HTMLInputElement>('input[role="combobox"]')!;
  }

  function typeRepository(index: number, text: string): void {
    const box = repositoryBox(index);
    box.value = text;
    box.dispatchEvent(new Event('input'));
    harness.detectChanges();
  }

  /** Picks the first repository the search for `text` finds in the row, which is named `name`. */
  async function pickRepository(index: number, text: string, name: string): Promise<void> {
    typeRepository(index, text);
    await answerRepositorySearch(http, text, [name]);
    harness.detectChanges();
    root.querySelectorAll<HTMLElement>('[data-repository-row]')[index].querySelector<HTMLElement>('[role="option"]')!.click();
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

  it('saves a new citation in one request, then its image, then opens it', async () => {
    await chooseFoundSource();
    typeLocators();
    addRepositoryRow();
    await pickRepository(0, 'Family', 'FamilySearch');
    const file = new File([new Uint8Array([1, 2, 3])], 'page.png', { type: 'image/png' });
    drop(file);
    press('Save citation');
    const post = http.expectOne('/api/citations');
    expect(post.request.method).toBe('POST');
    expect(post.request.body.sourceId).toBe('s1');
    expect('source' in post.request.body).toBe(false);
    expect(post.request.body.citation).toEqual({ locator: 'f. 84, no. 461', repositories: [{ repositoryId: 'r0' }] });
    post.flush({ citationId: 'c9', sourceId: 's1' });
    // With one row the server takes the only copy, so the upload names none and nothing more is read.
    http.expectNone('/api/citations/c9');
    const upload = http.expectOne('/api/citations/c9/media?fileName=page.png');
    expect(upload.request.method).toBe('POST');
    expect(upload.request.body).toBe(file);
    upload.flush({ id: 'm1', created: true });
    await opened('c9');
  });

  async function chooseNewSource(title: string): Promise<void> {
    type('input[role="combobox"]', title);
    root.querySelector<HTMLElement>('[role="option"]')!.click();
    harness.detectChanges();
  }

  it('a new source sends its title and notes, and no holding of its own', async () => {
    await chooseNewSource('Libro de bautismos');
    type('#citation-source-notes', 'Damaged cover');
    typeLocators();
    press('Save citation');
    const post = http.expectOne('/api/citations');
    expect(post.request.body.source).toEqual({ title: 'Libro de bautismos', notes: 'Damaged cover' });
    expect('sourceId' in post.request.body).toBe(false);
    post.flush({ citationId: 'c9', sourceId: 's2' });
    http.expectNone((r) => r.url.startsWith('/api/citations/c9/media'));
    await opened('c9');
  });

  it('a repository picked in a row is saved with its place in that copy and its link, and a new source takes it as a holding on the server', async () => {
    await chooseNewSource('Libro de bautismos');
    addRepositoryRow();
    await pickRepository(0, 'Family', 'FamilySearch');
    type('#repository-0-locator', 'film 1, image 4');
    type('#repository-0-url', 'https://example.org/catalog/1');
    typeLocators();
    press('Save citation');
    const post = http.expectOne('/api/citations');
    expect(post.request.body.source).toEqual({ title: 'Libro de bautismos' });
    expect(post.request.body.citation.repositories).toEqual([
      { repositoryId: 'r0', locator: 'film 1, image 4', url: 'https://example.org/catalog/1' },
    ]);
    post.flush({ citationId: 'c9', sourceId: 's2' });
    await opened('c9');
  });

  it('a row sends a new repository by the name typed, and rows can be removed', async () => {
    await chooseNewSource('Libro de bautismos');
    addRepositoryRow();
    addRepositoryRow();
    typeRepository(1, 'Parish archive');
    await answerRepositorySearch(http, 'Parish archive', []);
    harness.detectChanges();
    const options = root.querySelectorAll<HTMLElement>('[data-repository-row]')[1].querySelectorAll<HTMLElement>('[role="option"]');
    expect(options[options.length - 1].textContent).toContain('New repository');
    options[options.length - 1].click();
    harness.detectChanges();
    findButton(root.querySelectorAll<HTMLElement>('[data-repository-row]')[0], 'Remove')!.click();
    harness.detectChanges();
    expect(root.querySelectorAll('[data-repository-row]').length).toBe(1);
    press('Save citation');
    const post = http.expectOne('/api/citations');
    expect(post.request.body.citation.repositories).toEqual([{ repositoryName: 'Parish archive' }]);
    post.flush({ citationId: 'c9', sourceId: 's2' });
    await opened('c9');
  });

  it('a row with a repository typed but not chosen says to choose one', async () => {
    await chooseNewSource('Libro de bautismos');
    addRepositoryRow();
    typeRepository(0, 'Parish archive');
    typeLocators();
    press('Save citation');
    http.match((r) => r.url === '/api/search');
    http.expectNone('/api/citations');
    expect(root.textContent).toContain('Choose a repository or add a new one.');
  });

  it('sends a new citation\'s image to the copy of the repository picked in the image panel', async () => {
    await chooseFoundSource();
    typeLocators();
    addRepositoryRow();
    await pickRepository(0, 'Family', 'FamilySearch');
    addRepositoryRow();
    typeRepository(1, 'Parish archive');
    await answerRepositorySearch(http, 'Parish archive', []);
    harness.detectChanges();
    const options = root.querySelectorAll<HTMLElement>('[data-repository-row]')[1].querySelectorAll<HTMLElement>('[role="option"]');
    options[options.length - 1].click();
    harness.detectChanges();
    const file = new File([new Uint8Array([1, 2, 3])], 'page.png', { type: 'image/png' });
    drop(file);
    const select = root.querySelector<HTMLSelectElement>('#image-repository')!;
    expect(Array.from(select.options).map((o) => o.textContent!.trim())).toEqual(['Choose a repository', 'FamilySearch', 'Parish archive']);

    // Saving without saying which copy the image is of keeps the form as it is.
    press('Save citation');
    http.expectNone('/api/citations');
    expect(root.textContent).toContain('Choose the repository the image is from.');

    select.value = select.options[2].value;
    select.dispatchEvent(new Event('change'));
    harness.detectChanges();
    press('Save citation');
    http.expectOne('/api/citations').flush({ citationId: 'c9', sourceId: 's1' });
    const copy = (id: string, repositoryId: string, repositoryName: string) => ({
      id,
      holdingId: 'hd-' + id,
      repositoryId,
      untrusted: { repositoryName, locator: null, url: null, holdingUrl: null },
    });
    const read = await pendingRequest(http, '/api/citations/c9');
    // A repository whose name differs only in case is another repository, so its copy is not the one picked.
    read.flush({
      ...formlessCitation('c9'),
      repositories: [copy('h1', 'r0', 'FamilySearch'), copy('h3', 'r8', 'PARISH ARCHIVE'), copy('h2', 'r7', 'Parish archive')],
    });
    const upload = await pendingRequest(http, '/api/citations/c9/media?citationHoldingId=h2&fileName=page.png');
    expect(upload.request.body).toBe(file);
    upload.flush({ id: 'm1', created: true });
    await opened('c9');
  });

  /** The parts of a stored citation the page needs to find a copy by repository. */
  function formlessCitation(id: string): Record<string, unknown> {
    return { id, repositories: [], media: [] };
  }

  it('counts a chosen image as an unsaved change', async () => {
    await pickCopy();
    const status = root.querySelector<HTMLElement>('[data-save-bar] [role="status"]')!;
    drop(new File(['x'], 'page.png', { type: 'image/png' }));
    // With the row taken out the form is as it began, so only the image is unsaved.
    press('Remove', root.querySelector<HTMLElement>('[data-repository-row]')!);
    expect(status.textContent!.trim()).toBe('Unsaved changes');
  });

  async function pickCopy(): Promise<void> {
    addRepositoryRow();
    await pickRepository(0, 'Family', 'FamilySearch');
  }

  it('says to add a repository before an image, and takes none without one', () => {
    expect(root.textContent).toContain('Add a repository to attach an image');
    drop(new File(['x'], 'page.png', { type: 'image/png' }));
    expect(root.querySelector('img')).toBeNull();
  });

  it('shows a dropped image before saving and refuses a text file', async () => {
    await pickCopy();
    drop(new File(['x'], 'page.png', { type: 'image/png' }));
    expect(root.querySelector<HTMLImageElement>('img')!.getAttribute('src')).toContain('blob:');
    http.expectNone(() => true);

    drop(new File(['x'], 'notes.txt', { type: 'text/plain' }));
    expect(root.textContent).toContain('Use a JPEG, PNG or WebP image.');
    http.expectNone(() => true);
  });

  it('holds where in the source, the record date, the repositories and the notes, with no more details', () => {
    expect(root.querySelector('#citation-locator')).not.toBeNull();
    expect(root.querySelector('#citation-date')).not.toBeNull();
    expect(root.querySelector('[data-repositories]')).not.toBeNull();
    expect(root.querySelector('#citation-notes')).not.toBeNull();
    for (const gone of ['#citation-film', '#citation-folio', '#citation-entry-number', '#citation-book', '#citation-url', '#citation-access-date', '#citation-record-id', '#citation-date-as-written']) {
      expect(root.querySelector(gone)).toBeNull();
    }
    expect(root.querySelector('hlm-collapsible-content')).toBeNull();
    expect(findButton(root, 'More details')).toBeUndefined();
    expect(root.querySelectorAll('[data-repository-row]').length).toBe(0);
    expect(addRepositoryRow()).toBe(1);
    const row = root.querySelector<HTMLElement>('[data-repository-row]')!;
    expect(row.querySelector('input[role="combobox"]')).not.toBeNull();
    expect(row.querySelector('label[for="repository-0-locator"]')!.textContent).toContain('Where in this copy');
    expect(row.querySelector('label[for="repository-0-url"]')!.textContent).toContain('Link');
  });

  it('does not save without a source, and asks for no place in it', () => {
    press('Save citation');
    http.expectNone(() => true);
    expect(root.textContent).toContain('Choose a source or add a new one.');
    expect(root.textContent).not.toContain('record ID');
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
    expect(root.querySelector<HTMLInputElement>('#citation-locator')!.value).toBe('f. 84, no. 461');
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

  async function typeName(index: number, text: string, hits: ReturnType<typeof personHit>[], notes?: string): Promise<void> {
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
    if (notes !== undefined) {
      const notesBox = nameRow(index).querySelector<HTMLInputElement>('[data-notes-box]')!;
      notesBox.value = notes;
      notesBox.dispatchEvent(new Event('input'));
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


  /** Opens the menu of a new person's sex and gives its choices, in order. */
  function openSexMenu(row: HTMLElement): HTMLButtonElement[] {
    document.body.querySelectorAll('.cdk-overlay-container [data-slot="dropdown-menu"]').forEach((menu) => menu.remove());
    row.querySelector<HTMLButtonElement>('[data-sex-menu]')!.click();
    return Array.from(document.body.querySelectorAll<HTMLButtonElement>('button[hlmDropdownMenuRadio]'));
  }

  function changeLink(index: number): void {
    menuItem(nameRow(index), 'Unlink')!.click();
    harness.detectChanges();
  }

  it('a name typed once becomes a new person, a link or a name only', async () => {
    await chooseFoundSource();
    typeLocators();
    await typeName(0, 'Eleuterio Alagon', []);
    addToTree(nameRow(0));
    expect(findButton(nameRow(0), 'New person · Sex unknown')).toBeDefined();
    const sexes = openSexMenu(nameRow(0));
    expect(sexes[0].textContent?.trim()).toBe('Unknown');
    expect(sexes[0].getAttribute('aria-checked')).toBe('true');
    sexes.find((item) => item.textContent?.trim() === 'Male')!.click();
    harness.detectChanges();
    expect(findButton(nameRow(0), 'New person · Male')).toBeDefined();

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
      { ref: 'n2', nameAsWritten: 'Vicente Pantillana', notes: 'padrino' },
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

  it('says how many people share a name and notes with no name block saving', async () => {
    await chooseFoundSource();
    typeLocators();
    await typeName(0, 'Antonio Alagon', [personHit('p1', 'Antonio Alagon'), personHit('p2', 'antonio alagon'), personHit('p3', 'Antonio Alagon Sr')]);
    expect(nameExtra(0).textContent).toContain('2 people in the tree have this name');
    expect(nameExtra(0)?.textContent ?? '').not.toContain('Same person?');

    const notesBox = nameRow(1).querySelector<HTMLInputElement>('[data-notes-box]')!;
    notesBox.value = 'padrino';
    notesBox.dispatchEvent(new Event('input'));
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
    openPopoverFrom(findButton(nameRow(0), 'Link to a person…')!);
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
    expect(findButton(nameRow(0), 'Silvestre Martinez')!.getAttribute('aria-label')).toBe('Linked to Silvestre Martinez. Change link');

    press('Save citation');
    const post = http.expectOne('/api/citations');
    expect(post.request.body.names).toEqual([{ ref: 'n0', nameAsWritten: 'Pbro. D. Silvestre Martinez', personId: 'p7' }]);
    post.flush({ citationId: 'c9', sourceId: 's1' });
    await opened('c9');
  });

  it('offers the people written the same way first when linking a name', async () => {
    await typeName(0, 'Eleuterio Alagon', []);
    const items = openPopoverFrom(findButton(nameRow(0), 'Link to a person…')!);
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
    expect(findButton(nameRow(0), 'Eleuterio Alagon')).toBeDefined();
    http.expectNone((r) => r.url === '/api/search');
  });

  it('Unlink returns a linked row to a name only', async () => {
    await typeName(0, 'Eleuterio Alagon', []);
    addToTree(nameRow(0));
    changeLink(0);
    expect(nameRow(0).querySelector('[data-sex-menu]')).toBeNull();
    expect(findButton(nameRow(0), 'Link to a person…')).toBeDefined();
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
      'Marriage',
      'Residence',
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
    expect(factLine(0).querySelector('app-place-picker')).not.toBeNull();

    addFact('Occupation');
    labels = boxLabels(factLine(0));
    expect(labels).toContain('Occupation');
    expect(labels).toContain('Date');
    expect(factLine(0).querySelector('app-place-picker')).toBeNull();

    addFact('Death');
    expect(boxLabels(factLine(0))).toContain('Cause');
    expect(boxLabels(factLine(0))).toContain('Date');
  });

  it('labels the value box with what the type\'s value is', () => {
    for (const [button, label] of [['Occupation', 'Occupation'], ['Death', 'Cause']]) {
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
    type('#citation-date', '1917-10-14');
    expect(root.textContent).toContain('Shown as 14 October 1917');
    press('Save citation');
    const post = http.expectOne('/api/citations');
    expect(post.request.body.citation.date).toBe('1917-10-14');
    expect('dateAsWritten' in post.request.body.citation).toBe(false);
    post.flush({ citationId: 'c9', sourceId: 's1' });
    await opened('c9');
  });

  it('sends no record date when its box is blank', async () => {
    await chooseFoundSource();
    typeLocators();
    press('Save citation');
    const post = http.expectOne('/api/citations');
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

  it('reveals a mid-typing record date error when saving is blocked', async () => {
    await chooseFoundSource();
    typeLocators();
    const input = root.querySelector<HTMLInputElement>('#citation-date')!;
    input.dispatchEvent(new FocusEvent('focusin', { bubbles: true }));
    type('#citation-date', '191');
    expect(root.querySelector('[data-date-error]')).toBeNull();
    press('Save citation');
    http.expectNone('/api/citations');
    expect(root.querySelector('[data-date-error]')!.textContent).toContain('Use a date like');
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

    async function fillRegister(locator: string): Promise<void> {
      await chooseFoundSource();
      type('#citation-locator', locator);
      addRepositoryRow();
      await pickRepository(0, 'Family', 'FamilySearch');
      type('#repository-0-locator', 'film 007768837, image 113');
      type('#repository-0-url', 'https://example.org/ark/1');
      await typeName(0, 'Eleuterio Alagon', []);
    }

    async function settle(): Promise<void> {
      await harness.fixture.whenStable();
      harness.detectChanges();
    }

    it('raises the place in the source by one and keeps the repositories, without their links', async () => {
      await fillRegister('bk. 2, f. 84, no. 461');
      press('Save and start the next citation');
      const post = http.expectOne('/api/citations');
      expect(post.request.body.names.length).toBe(1);
      expect(post.request.body.citation.repositories).toEqual([
        { repositoryId: 'r0', locator: 'film 007768837, image 113', url: 'https://example.org/ark/1' },
      ]);
      post.flush({ citationId: 'c9', sourceId: 's1' });
      await settle();

      expect(TestBed.inject(Router).url).toBe('/citations/new');
      expect(root.querySelector<HTMLInputElement>('input[role="combobox"]')!.value).toBe('Maribojoc baptisms');
      expect(root.querySelector<HTMLInputElement>('#citation-locator')!.value).toBe('bk. 2, f. 84, no. 462');
      expect(root.querySelectorAll('[data-repository-row]').length).toBe(1);
      expect(repositoryBox(0).value).toBe('FamilySearch');
      expect(root.querySelector<HTMLInputElement>('#repository-0-locator')!.value).toBe('film 007768837, image 113');
      expect(root.querySelector<HTMLInputElement>('#repository-0-url')!.value).toBe('');
      expect(root.querySelectorAll<HTMLInputElement>('[data-name-box]').length).toBe(1);
      expect(nameRow(0).querySelector<HTMLInputElement>('[data-name-box]')!.value).toBe('');

      press('Save and start the next citation');
      const next = http.expectOne('/api/citations');
      expect(next.request.body.sourceId).toBe('s1');
      expect(next.request.body.citation.locator).toBe('bk. 2, f. 84, no. 462');
      expect(next.request.body.citation.repositories).toEqual([{ repositoryId: 'r0', locator: 'film 007768837, image 113' }]);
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
      type('#citation-locator', 'no. 113');
      press('Save and start the next citation');
      const body = http.expectOne('/api/citations').request.body;
      expect(body.sourceId).toBe('s2');
      expect('source' in body).toBe(false);
    });

    it('moves on and says so when the image did not save', async () => {
      await fillRegister('no. 461');
      drop(new File([new Uint8Array([1])], 'page.png', { type: 'image/png' }));
      press('Save and start the next citation');
      http.expectOne('/api/citations').flush({ citationId: 'c9', sourceId: 's1' });
      http.expectOne('/api/citations/c9/media?fileName=page.png').flush({ message: 'no' }, { status: 500, statusText: 'Server Error' });
      await settle();

      expect(TestBed.inject(Router).url).toBe('/citations/new');
      expect(root.querySelector<HTMLInputElement>('#citation-locator')!.value).toBe('no. 462');
      expect(root.textContent).toContain('Citation no. 461 was saved, but its image was not.');
      expect(root.querySelector<HTMLAnchorElement>('a[href="/citations/c9"]')).not.toBeNull();
      expect(root.querySelector('img')).toBeNull();
    });

    it('does not send the image of the last citation with the next one', async () => {
      await fillRegister('no. 461');
      drop(new File([new Uint8Array([1])], 'page.png', { type: 'image/png' }));
      press('Save and start the next citation');
      http.expectOne('/api/citations').flush({ citationId: 'c9', sourceId: 's1' });
      http.expectOne('/api/citations/c9/media?fileName=page.png').flush({ id: 'm1', created: true });
      await settle();
      press('Save and start the next citation');
      http.expectOne('/api/citations').flush({ citationId: 'c10', sourceId: 's1' });
      http.expectNone((r) => r.url.startsWith('/api/citations/c10/media'));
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
      untrusted: { locator: 'f. 84, no. 461', notes: null },
      repositories: [],
      media: [{ mediaId: 'm1', citationId: 'c1', citationHoldingId: 'h1', holdingId: null, contentType: 'image/png', byteSize: 3, sha256: 'x', untrusted: { caption: null, fileName: null } }],
      names: [
        { id: 'n1', position: 0, untrusted: { nameAsWritten: 'Eleuterio Alagon', notes: null }, person: alagon },
        { id: 'n2', position: 1, untrusted: { nameAsWritten: 'Vicente Pantillana', notes: 'padrino' }, person: null },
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
          conclusionType: 'occupation',
          targetDeleted: false,
          persons: [alagon],
          fact: {
            untrusted: { value: 'carpenter' },
            participants: [{ personId: 'p1', role: 'subject', untrusted: { roleAsWritten: null, nameAsWritten: 'Eleuterio' } }],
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
    expect(where.querySelector('[data-summary]')!.textContent).toBe('f. 84, no. 461');

    // Open, its fields are right below, so the summary steps aside until it folds again.
    const trigger = where.querySelector<HTMLButtonElement>('button[brnAccordionTrigger]')!;
    trigger.click();
    await settle();
    expect(isOpen('where')).toBe(true);
    expect(where.querySelector('[data-summary]')).toBeNull();
    type('#citation-locator', 'f. 85, no. 461');
    trigger.click();
    await settle();
    expect(where.querySelector('[data-summary]')!.textContent).toBe('f. 85, no. 461');
  });

  it('opens and flags a folded section when a save finds something to fix in it', async () => {
    await open();
    type('#citation-date', 'sometime');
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
    type('#citation-locator', 'f. 85, no. 461');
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

    type('#citation-locator', 'f. 85, no. 461');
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
        { id: 'n1', position: 0, untrusted: { nameAsWritten: 'Antonio Alagon', notes: null }, person: linked },
        { id: 'n2', position: 1, untrusted: { nameAsWritten: 'Vicente Pantillana', notes: 'padrino' }, person: null },
      ],
    });
    const table = root.querySelector('table')!;
    expect(Array.from(table.querySelectorAll('th')).map((h) => h.textContent?.trim())).toEqual(['Name as written', 'Notes', 'Person']);
    const heading = root.querySelector('[data-section="names"] h2')!;
    expect(heading.querySelector('[data-summary]')!.textContent).toBe('2 names');
    expect(heading.textContent).toContain('1 not linked');
    const rows = Array.from(root.querySelectorAll<HTMLElement>('tr[data-name-row]'));
    expect(rows.length).toBe(3);

    expect(findButton(rows[0], 'Antonio Alagon')).toBeDefined();
    expect(findButton(rows[1], 'Link to a person…')).toBeDefined();
    expect(findButton(rows[0], 'Link to a person…')).toBeUndefined();

    const items = openPopoverFrom(findButton(rows[1], 'Link to a person…')!);
    expect(items.map((i) => i.textContent?.trim())).toEqual(['Add “Vicente Pantillana” to the tree']);
    items[0].click();
    harness.detectChanges();
    expect(rows[1].textContent).toContain('New person');
    expect(findButton(rows[1], 'New person · Sex unknown')).toBeDefined();

    const menu = rows[0].querySelector<HTMLButtonElement>('button[aria-label="Actions for Antonio Alagon"]')!;
    expect(menu).not.toBeNull();
    expect(openRowMenu(rows[0]).map((i) => i.textContent?.trim())).toEqual(['Unlink', 'Remove from this citation']);
    const page = document.body.querySelector<HTMLAnchorElement>('.cdk-overlay-container a[hlmDropdownMenuItem]')!;
    expect(page.textContent?.trim()).toBe('Open person page');
    expect(page.getAttribute('href')).toBe('/persons/p2');
    expect(page.target).toBe('_blank');
    for (const row of rows) {
      const texts = Array.from(row.querySelectorAll('button')).map((b) => b.textContent?.trim());
      expect(texts).not.toContain('Remove');
      expect(texts).not.toContain('Change');
    }

    expect(rows[2].querySelector<HTMLInputElement>('[data-name-box]')!.placeholder).toBe('Add another name…');
    expect(rows[1].querySelector('[data-name-box]')!.getAttribute('aria-label')).toBe('Name as written, row 2');
    expect(rows[1].querySelector('[data-notes-box]')!.getAttribute('aria-label')).toBe('Notes, row 2');
  });

  it('editing the source from a citation keeps its holdings', async () => {
    const base = stored();
    const parish = { id: 'h1', repositoryId: 'r1', untrusted: { repositoryName: 'Parish', note: 'original', url: null }, files: [] };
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
    const filmSearch = { id: 'h2', repositoryId: 'r2', untrusted: { repositoryName: 'FamilySearch', note: null, url: null }, files: [] };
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

  it('asks before a source save from a citation drops a holding that has files', async () => {
    const base = stored();
    const file = { mediaId: 'm1', citationId: null, citationHoldingId: null, holdingId: 'h1', contentType: 'application/pdf', byteSize: 10, sha256: 'm1', untrusted: { caption: null, fileName: 'a.pdf' } };
    const parish = { id: 'h1', repositoryId: 'r1', untrusted: { repositoryName: 'Parish', note: null, url: null }, files: [file] };
    await open('', { ...base, source: { ...base.source, holdings: [parish] } });
    citationMenuItem('Edit source').click();
    await dialogDrawn('app-source-dialog');
    const remove = Array.from(document.body.querySelectorAll<HTMLButtonElement>('app-source-dialog app-holding-rows button')).find(
      (b) => b.textContent?.trim() === 'Remove',
    )!;
    remove.click();
    document.body.querySelector<HTMLButtonElement>('app-source-dialog button[type="submit"]')!.click();
    await dialogDrawn('app-confirm-dialog');
    expect(document.body.querySelector('app-confirm-dialog')!.textContent).toContain('Saving will remove Parish from this source, and its 1 file with it.');
    http.expectNone('/api/sources/s1');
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
    const parish = { id: 'h1', repositoryId: 'r1', untrusted: { repositoryName: 'Parish', note: null, url: 'https://example.org/parish' }, files: [] };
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

  it('restores a draft over the copies stored now, so saving it removes none added since', async () => {
    const copy = (id: string, repositoryId: string, name: string, url: string | null) => ({
      id,
      holdingId: `hd-${id}`,
      repositoryId,
      untrusted: { repositoryName: name, locator: null, url, holdingUrl: null },
    });
    const base = stored();
    const kept = formFromCitation({ ...base, repositories: [copy('h1', 'r1', 'FamilySearch', 'https://example.org/ark/1')] });
    const draft = {
      ...kept,
      locator: {
        ...kept.locator,
        repositories: [
          { ...kept.locator.repositories[0], url: 'https://example.org/ark/2' },
          { ...emptyRepositoryRow(1), repositoryName: 'Diocese C', chosen: true },
        ],
      },
    };
    window.localStorage.setItem('kapwa.citationDraft.c1', JSON.stringify({ savedAt: 1, form: draft }));
    try {
      await open('', {
        ...base,
        repositories: [copy('h1', 'r1', 'FamilySearch', 'https://example.org/ark/1'), copy('h2', 'r2', 'Parish B', null)],
        media: [{ ...base.media[0], citationHoldingId: 'h2' }],
      });
      press('Restore');
      harness.detectChanges();
      expect(root.querySelectorAll('[data-repository-row]').length).toBe(3);

      press('Save changes');
      const put = http.expectOne((r) => r.url === '/api/citations/c1' && r.method === 'PUT');
      expect(put.request.body.citation.repositories).toEqual([
        { id: 'h1', repositoryId: 'r1', url: 'https://example.org/ark/2' },
        { id: 'h2', repositoryId: 'r2' },
        { repositoryName: 'Diocese C' },
      ]);
      put.flush(null, noContent);
      await pendingRequest(http, '/api/citations/c1');
    } finally {
      window.localStorage.clear();
    }
  });

  describe('its copies under the source title', () => {
    const copy = (id: string, repositoryId: string, name: string, url: string | null, holdingUrl: string | null) => ({
      id,
      holdingId: `hd-${id}`,
      repositoryId,
      untrusted: { repositoryName: name, locator: null, url, holdingUrl },
    });

    it('lists each copy with its own link, or its holding\'s link when it has none', async () => {
      const base = stored();
      await open('', {
        ...base,
        repositories: [
          copy('h1', 'r1', 'FamilySearch', 'https://example.org/image/5', 'https://example.org/catalog/1'),
          copy('h2', 'r2', 'Parish', null, 'https://example.org/catalog/2'),
          copy('h3', 'r3', 'Diocese', null, null),
        ],
      });
      const items = root.querySelectorAll<HTMLElement>('[data-copies] li');
      expect(items.length).toBe(3);
      expect(items[0].querySelector('a[href="/repositories/r1"]')!.textContent).toContain('FamilySearch');
      expect(items[0].querySelector('app-web-link a')!.getAttribute('href')).toBe('https://example.org/image/5');
      expect(items[1].querySelector('app-web-link a')!.getAttribute('href')).toBe('https://example.org/catalog/2');
      expect(items[2].querySelector('a[href="/repositories/r3"]')).not.toBeNull();
      expect(items[2].querySelector('app-web-link a')).toBeNull();
    });

    it('lists nothing when the citation has no copy', async () => {
      await open();
      expect(root.querySelector('[data-copies]')).toBeNull();
    });
  });

  it('creates the places a stored line typed before it saves the citation, and only once', async () => {
    await open();
    const baptism = root.querySelector<HTMLElement>('#link-l1')!;
    pressEdit(baptism);
    baptism.querySelector<HTMLButtonElement>('app-place-picker button.clear')!.click();
    harness.detectChanges();
    type('#link-l1 app-place-picker input', 'Tinago, Jandig');
    (await pendingRequest(http, '/api/places/match?q=Tinago,%20Jandig')).flush({
      matches: [{ placeId: 'pl1', untrusted: { placeNames: ['Jandig', 'Maribojoc'], newNames: ['Tinago'] } }],
    });
    harness.detectChanges();
    baptism.querySelector<HTMLElement>('[role="option"]')!.click();
    harness.detectChanges();

    press('Save changes');
    const post = http.expectOne('/api/places/path');
    expect(post.request.body).toEqual({ names: ['Tinago'], parentPlaceId: 'pl1' });
    http.expectNone((r) => r.url === '/api/citations/c1' && r.method === 'PUT');
    // What is typed while the places are being created stays on the screen.
    type('#citation-locator', 'f. 99, no. 461');
    post.flush({ id: 'pl9' });
    harness.detectChanges();
    expect(root.querySelector<HTMLInputElement>('#citation-locator')!.value).toBe('f. 99, no. 461');
    const put = http.expectOne((r) => r.url === '/api/citations/c1' && r.method === 'PUT');
    expect(put.request.body.facts).toEqual([{ citationLinkId: 'l1', date: '1917-10-14', placeId: 'pl9' }]);

    // A refused save leaves the line on the place now created, so saving again creates nothing.
    put.flush({ code: 'invalid_value', message: 'No.' }, { status: 400, statusText: 'Bad Request' });
    harness.detectChanges();
    press('Save changes');
    http.expectNone('/api/places/path');
    const again = http.expectOne((r) => r.url === '/api/citations/c1' && r.method === 'PUT');
    expect(again.request.body.facts[0].placeId).toBe('pl9');
    expect(again.request.body.citation.locator).toBe('f. 99, no. 461');
    again.flush(null, noContent);
    (await pendingRequest(http, '/api/citations/c1')).flush(stored());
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
    await open('', { ...base, untrusted: { ...base.untrusted, locator: null } });
    const link = root.querySelector<HTMLAnchorElement>('h1 [data-source-link]')!;
    expect(link.textContent!.trim()).toBe('Libro de bautismos');
    expect(link.getAttribute('href')).toBe('/sources/s1');
  });

  it('opens filled and saves only what changed', async () => {
    await open();
    expect(root.querySelector('h1')!.textContent).toContain('f. 84, no. 461');
    expect(root.textContent).toContain('Libro de bautismos');
    expect(root.querySelector<HTMLInputElement>('#name-0')!.value).toBe('Eleuterio Alagon');
    expect(root.querySelector<HTMLInputElement>('#name-1')!.value).toBe('Vicente Pantillana');
    const baptism = root.querySelector<HTMLElement>('#link-l1')!;
    expect(baptism.textContent).toContain('14 October 1917');
    expect(saveChanges().disabled).toBe(true);

    pressEdit(baptism);
    type('#fact-0-date', '1917-10-15');
    type('#citation-locator', 'f. 85, no. 461');
    expect(baptism.textContent).toContain('Changed · not saved yet');
    expect(root.querySelector('#link-l2')!.textContent).not.toContain('Changed');
    expect(saveChanges().disabled).toBe(false);

    press('Save changes');
    const put = http.expectOne((r) => r.url === '/api/citations/c1' && r.method === 'PUT');
    expect(put.request.method).toBe('PUT');
    const body = put.request.body;
    expect('source' in body || 'sourceId' in body).toBe(false);
    expect(body.citation.locator).toBe('f. 85, no. 461');
    expect('repositories' in body.citation).toBe(false);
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
    reload.flush(stored({ untrusted: { ...stored().untrusted, locator: 'f. 85, no. 461' } }));
    await settle();
    expect(saveChanges().disabled).toBe(true);

    type('#citation-locator', 'f. 86, no. 461');
    press('Save changes');
    const second = http.expectOne((r) => r.url === '/api/citations/c1' && r.method === 'PUT');
    expect(second.request.body.citation.locator).toBe('f. 86, no. 461');
    expect('facts' in second.request.body && second.request.body.facts.length).toBeFalsy();
    second.flush(null, noContent);
    (await pendingRequest(http, '/api/citations/c1')).flush(stored());
  });

  it('edits the place in the source and the repository rows, and asks before removing a copy with images', async () => {
    const base = stored();
    const familySearch = {
      id: 'h1',
      holdingId: 'hd1',
      repositoryId: 'r1',
      untrusted: { repositoryName: 'FamilySearch', locator: 'film 7, image 12', url: 'https://example.org/ark/1', holdingUrl: 'https://example.org/familysearch' },
    };
    const parish = {
      id: 'h2',
      holdingId: 'hd2',
      repositoryId: 'r2',
      untrusted: { repositoryName: 'Parish B', locator: null, url: null, holdingUrl: 'https://example.org/parish' },
    };
    const image = (mediaId: string) => ({ ...base.media[0], mediaId, citationHoldingId: 'h1' });
    await open('', {
      ...base,
      untrusted: { ...base.untrusted, locator: 'f. 84, no. 461' },
      repositories: [familySearch, parish],
      media: [image('m1'), image('m2')],
    });
    expect(root.querySelector<HTMLInputElement>('#citation-locator')!.value).toBe('f. 84, no. 461');
    for (const gone of ['#citation-film', '#citation-record-id', '#citation-url', '#citation-access-date', '#citation-book']) {
      expect(root.querySelector(gone)).toBeNull();
    }
    expect(findButton(root, 'More details')).toBeUndefined();

    const copies = root.querySelectorAll<HTMLElement>('[data-copies] li');
    expect(copies.length).toBe(2);
    expect(copies[0].querySelector('a[href="/repositories/r1"]')!.textContent).toContain('FamilySearch');
    expect(copies[0].querySelector('app-web-link a')!.getAttribute('href')).toBe('https://example.org/ark/1');
    expect(copies[1].querySelector('a[href="/repositories/r2"]')!.textContent).toContain('Parish B');
    expect(copies[1].querySelector('app-web-link a')!.getAttribute('href')).toBe('https://example.org/parish');

    const rows = () => root.querySelectorAll<HTMLElement>('[data-repository-row]');
    expect(rows().length).toBe(2);
    expect(rows()[0].querySelector('input[role="combobox"]')).toBeNull();
    expect(rows()[0].textContent).toContain('FamilySearch');
    expect(root.querySelector<HTMLInputElement>('#repository-0-locator')!.value).toBe('film 7, image 12');
    expect(root.querySelector<HTMLInputElement>('#repository-0-url')!.value).toBe('https://example.org/ark/1');

    type('#citation-locator', 'f. 85, no. 461');
    type('#repository-1-locator', 'image 4');
    findButton(rows()[0], 'Remove')!.click();
    harness.detectChanges();
    await dialogDrawn('app-confirm-dialog');
    const prompt = (document.body.querySelector('app-confirm-dialog')!.textContent ?? '').replace(/\s+/g, ' ');
    expect(prompt).toContain('FamilySearch');
    expect(prompt).toContain('2 images');
    expect(rows().length).toBe(2);
    findButton(document.body.querySelector('app-confirm-dialog')!, 'Remove')!.click();
    await vi.waitFor(() => {
      harness.detectChanges();
      expect(rows().length).toBe(1);
    });

    press('Save changes');
    const put = http.expectOne((r) => r.url === '/api/citations/c1' && r.method === 'PUT');
    expect(put.request.body.citation.locator).toBe('f. 85, no. 461');
    expect(put.request.body.citation.repositories).toEqual([{ id: 'h2', repositoryId: 'r2', locator: 'image 4' }]);
    expect(put.request.body.remove).toEqual({ citationHoldingIds: ['h1'] });
    put.flush(null, noContent);
    await pendingRequest(http, '/api/citations/c1');
  });

  it("says the source's date under a stored citation that has none", async () => {
    const dated = { ...stored().source, date: { normalized: '1903', sortDate: '1903-01-01', qualifier: 'exact', calendar: 'gregorian' } };
    await open('', stored({ source: dated }));
    expect(root.textContent).toContain('The source is dated 1903');

    http.verify();
    TestBed.resetTestingModule();
    const own = { normalized: '1917-10-14', sortDate: '1917-10-14', qualifier: 'exact', calendar: 'gregorian' };
    await open('', stored({ source: dated, date: own }));
    expect(root.textContent).not.toContain('The source is dated');
    expect(root.querySelector<HTMLInputElement>('#citation-date')!.value).toBe('1917-10-14');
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
    await open('?imageFailed=1', stored({ repositories: [{ id: 'h1', holdingId: 'hd1', repositoryId: 'r1', untrusted: { repositoryName: 'FamilySearch', locator: null, url: null, holdingUrl: null } }] }));
    const sentence = 'The citation was saved, but its image was not. Add it again in the image panel.';
    expect(root.textContent).toContain(sentence);
    type('#name-1', 'Someone else');
    const file = new File([new Uint8Array([1, 2, 3])], 'page.png', { type: 'image/png' });
    const area = root.querySelector<HTMLElement>('[data-drop-area]')!;
    const drop = new Event('drop', { bubbles: true, cancelable: true });
    Object.defineProperty(drop, 'dataTransfer', { value: { files: [file] } });
    area.dispatchEvent(drop);
    const upload = http.expectOne('/api/citations/c1/media?citationHoldingId=h1&fileName=page.png');
    expect(upload.request.method).toBe('POST');
    expect(upload.request.body).toBe(file);
    upload.flush({ id: 'm2', created: true });
    const media = { mediaId: 'm2', citationId: 'c1', citationHoldingId: 'h1', holdingId: null, contentType: 'image/png', byteSize: 3, sha256: 'y', untrusted: { caption: null, fileName: null } };
    (await pendingRequest(http, '/api/citations/c1')).flush(stored({ media: [...stored().media, media] }));
    await vi.waitFor(() => {
      harness.detectChanges();
      expect(root.textContent).not.toContain(sentence);
    });
    expect(root.querySelector<HTMLInputElement>('#name-1')!.value).toBe('Someone else');
    expect(root.textContent).toContain('1 of 2');
  });

  it('uploads an image to the repository picked, and to the only one without asking', async () => {
    const copy = (id: string, name: string) => ({
      id,
      holdingId: 'hd-' + id,
      repositoryId: 'r-' + id,
      untrusted: { repositoryName: name, locator: null, url: null, holdingUrl: null },
    });
    const withCopies = (copies: ReturnType<typeof copy>[], holdingId = 'h1') => {
      const media = { mediaId: 'm1', citationId: 'c1', citationHoldingId: holdingId, holdingId: null, contentType: 'image/png', byteSize: 3, sha256: 'x', untrusted: { caption: null, fileName: null } };
      return stored({ repositories: copies, media: copies.length ? [media] : [] });
    };
    const dropped = (file: File) => {
      const drop = new Event('drop', { bubbles: true, cancelable: true });
      Object.defineProperty(drop, 'dataTransfer', { value: { files: [file] } });
      root.querySelector<HTMLElement>('[data-drop-area]')!.dispatchEvent(drop);
      harness.detectChanges();
    };
    const file = new File([new Uint8Array([1, 2, 3])], 'page.png', { type: 'image/png' });

    // Two copies: the image waits for a repository, and the viewer says which repository the shown image is from.
    await open('', withCopies([copy('h1', 'FamilySearch'), copy('h2', 'Parish B')], 'h2'));
    expect(root.querySelector('[data-image-repository]')!.textContent).toContain('Parish B');
    dropped(file);
    http.expectNone((r) => r.url.startsWith('/api/citations/c1/media'));
    const select = root.querySelector<HTMLSelectElement>('#image-repository')!;
    select.value = 'h2';
    select.dispatchEvent(new Event('change'));
    harness.detectChanges();
    const upload = http.expectOne('/api/citations/c1/media?citationHoldingId=h2&fileName=page.png');
    expect(upload.request.method).toBe('POST');
    expect(upload.request.body).toBe(file);
    upload.flush({ id: 'm2', created: true });
    (await pendingRequest(http, '/api/citations/c1')).flush(withCopies([copy('h1', 'FamilySearch'), copy('h2', 'Parish B')], 'h2'));

    // One copy: no question.
    http.verify();
    TestBed.resetTestingModule();
    await open('', withCopies([copy('h1', 'FamilySearch')]));
    expect(root.querySelector('#image-repository')).toBeNull();
    dropped(file);
    http.expectOne('/api/citations/c1/media?citationHoldingId=h1&fileName=page.png').flush({ id: 'm2', created: true });
    (await pendingRequest(http, '/api/citations/c1')).flush(withCopies([copy('h1', 'FamilySearch')]));

    // No copy: it says to add a repository, and takes nothing.
    http.verify();
    TestBed.resetTestingModule();
    await open('', withCopies([]));
    expect(root.textContent).toContain('Add a repository to attach an image');
    dropped(file);
    http.expectNone((r) => r.url.startsWith('/api/citations/c1/media'));
  });

  it('asks before removing a copy that took an image since the citation was read, and takes no image on a removed copy', async () => {
    const familySearch = {
      id: 'h1',
      holdingId: 'hd-h1',
      repositoryId: 'r1',
      untrusted: { repositoryName: 'FamilySearch', locator: null, url: null, holdingUrl: null },
    };
    const image = { mediaId: 'm2', citationId: 'c1', citationHoldingId: 'h1', holdingId: null, contentType: 'image/png', byteSize: 3, sha256: 'y', untrusted: { caption: null, fileName: null } };
    const dropped = () => {
      const drop = new Event('drop', { bubbles: true, cancelable: true });
      Object.defineProperty(drop, 'dataTransfer', { value: { files: [new File([new Uint8Array([1, 2, 3])], 'page.png', { type: 'image/png' })] } });
      root.querySelector<HTMLElement>('[data-drop-area]')!.dispatchEvent(drop);
      harness.detectChanges();
    };
    await open('', stored({ repositories: [familySearch], media: [] }));
    dropped();
    http.expectOne('/api/citations/c1/media?citationHoldingId=h1&fileName=page.png').flush({ id: 'm2', created: true });
    (await pendingRequest(http, '/api/citations/c1')).flush(stored({ repositories: [familySearch], media: [image] }));
    await settle();

    const row = root.querySelector<HTMLElement>('[data-repository-row]')!;
    findButton(row, 'Remove')!.click();
    harness.detectChanges();
    await dialogDrawn('app-confirm-dialog');
    expect((document.body.querySelector('app-confirm-dialog')!.textContent ?? '').replace(/\s+/g, ' ')).toContain('1 image');
    findButton(document.body.querySelector('app-confirm-dialog')!, 'Remove')!.click();
    await vi.waitFor(() => {
      harness.detectChanges();
      expect(root.querySelectorAll('[data-repository-row]').length).toBe(0);
    });

    // Until the save, the image still shows with its repository's name.
    expect(root.querySelector('[data-image-repository]')!.textContent).toContain('FamilySearch');
    expect(root.textContent).toContain('Add a repository to attach an image');
    dropped();
    http.expectNone((r) => r.url.startsWith('/api/citations/c1/media'));
  });

  it('shows what a stored line holds, and a cite of a deleted fact as a line to remove', async () => {
    await open();
    const occupation = root.querySelector<HTMLElement>('#link-l2')!;
    expect(occupation.querySelector('#fact-1-value')).toBeNull();
    pressEdit(occupation);
    expect(occupation.querySelector<HTMLInputElement>('#fact-1-value')!.value).toBe('carpenter');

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
        { id: 'n1', position: 0, untrusted: { nameAsWritten: 'Antonio Alagon', notes: null }, person: antonio },
        { id: 'n2', position: 1, untrusted: { nameAsWritten: 'Aleja Ramasola', notes: null }, person: aleja },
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
      type('#citation-locator', 'f. 90, no. 461');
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
      untrusted: { locator: 'f. 84, no. 461', notes: null },
      repositories: [],
      media: [],
      names: [{ id: `n-${id}`, position: 0, untrusted: { nameAsWritten: `Name of ${id}`, notes: null }, person: null }],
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

  const repositoryBox = (index: number) =>
    root.querySelectorAll<HTMLElement>('[data-repository-row]')[index].querySelector<HTMLInputElement>('input[role="combobox"]')!;

  /** A draft as kept when the form had book, folio, film and the like, and a new source's repository, note and link. */
  const oldLocator = {
    book: '2',
    folio: '84',
    folioSide: 'verso',
    entryNumber: '461',
    film: '007768837',
    imageNumber: '113',
    dateAsWritten: 'catorce de Octubre',
    date: '1917-10-14',
    url: 'https://example.org/image/5',
    accessDate: '2026-12-01',
    recordId: '',
    notes: 'Faded',
  };
  const oldSource = {
    mode: 'new',
    id: null,
    title: 'Libro de bautismos',
    repositoryName: 'Old archive',
    repositoryChosen: true,
    holdingNote: 'film 2',
    holdingUrl: '',
    notes: '',
  };

  async function keepOldDraft(locator: object, source: object = oldSource): Promise<void> {
    await go('/');
    http.match(() => true);
    const { repositories: _repositories, ...blank } = emptyForm().locator;
    const form = { ...emptyForm(), source, locator: { ...blank, ...locator } };
    window.localStorage.setItem('kapwa.citationDraft.new', JSON.stringify({ savedAt: 1, form }));
    await go('/citations/new');
    expect(noticeShown()).toBe(true);
    press('Restore');
  }

  it('opens a draft kept in the old shape with its place in the source as text and a FamilySearch row', async () => {
    await keepOldDraft(oldLocator);
    expect(root.querySelector<HTMLInputElement>('#citation-locator')!.value).toBe('bk. 2, f. 84v, no. 461');
    expect(root.querySelector<HTMLInputElement>('#citation-date')!.value).toBe('1917-10-14');
    expect(root.querySelector<HTMLTextAreaElement>('#citation-notes')!.value).toBe('Faded\n\nAccessed: 2026-12-01\nDate as written: catorce de Octubre');
    expect(root.querySelectorAll('[data-repository-row]').length).toBe(2);
    expect(repositoryBox(0).value).toBe('Old archive');
    expect(repositoryBox(1).value).toBe('FamilySearch');
    expect(root.querySelector<HTMLInputElement>('#repository-1-locator')!.value).toBe('film 007768837, image 113');
    expect(root.querySelector<HTMLInputElement>('#repository-1-url')!.value).toBe('https://example.org/image/5');

    press('Save citation');
    const post = http.expectOne('/api/citations');
    expect(post.request.body.source).toEqual({ title: 'Libro de bautismos' });
    expect(post.request.body.citation).toEqual({
      locator: 'bk. 2, f. 84v, no. 461',
      date: '1917-10-14',
      notes: 'Faded\n\nAccessed: 2026-12-01\nDate as written: catorce de Octubre',
      repositories: [
        { repositoryName: 'Old archive' },
        { repositoryName: 'FamilySearch', locator: 'film 007768837, image 113', url: 'https://example.org/image/5' },
      ],
    });
  });

  it('opens an old draft\'s record ID as the FamilySearch row\'s link, a side with no folio as recto or verso, and no row when it had nothing for one', async () => {
    const source = { ...oldSource, repositoryName: '', repositoryChosen: false };
    await keepOldDraft({ ...oldLocator, book: '', folio: '', folioSide: 'recto', film: '', imageNumber: '', url: '', recordId: 'ABCD-123' }, source);
    expect(root.querySelector<HTMLInputElement>('#citation-locator')!.value).toBe('recto, no. 461');
    expect(root.querySelectorAll('[data-repository-row]').length).toBe(1);
    expect(repositoryBox(0).value).toBe('FamilySearch');
    expect(root.querySelector<HTMLInputElement>('#repository-0-locator')!.value).toBe('');
    expect(root.querySelector<HTMLInputElement>('#repository-0-url')!.value).toBe('https://www.familysearch.org/ark:/61903/ABCD-123');

    await keepOldDraft({ ...oldLocator, film: '', imageNumber: '', url: '' }, source);
    expect(root.querySelectorAll('[data-repository-row]').length).toBe(0);
  });

  it('opens a draft kept before a new source had a holding with its repository as a chosen row', async () => {
    const { repositoryChosen: _chosen, holdingNote: _note, holdingUrl: _url, ...kept } = oldSource;
    await keepOldDraft({ ...oldLocator, film: '', imageNumber: '', url: '' }, kept);
    expect(root.querySelectorAll('[data-repository-row]').length).toBe(1);
    expect(repositoryBox(0).value).toBe('Old archive');
    press('Save citation');
    const post = http.expectOne('/api/citations');
    expect(post.request.body.citation.repositories).toEqual([{ repositoryName: 'Old archive' }]);
  });

  it('does not offer a draft kept by a screen whose form had other parts', async () => {
    await go('/');
    http.match(() => true);
    window.localStorage.setItem('kapwa.citationDraft.new', JSON.stringify({ savedAt: 1, form: { names: [] } }));
    await go('/citations/new');
    expect(noticeShown()).toBe(false);
  });

  it('does not offer a draft whose parts lack a field the form has now', async () => {
    const { date: _date, ...locator } = emptyForm().locator;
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
    const { dateAsWritten: _written, date: _date, ...locator } = oldLocator;
    await keepOldDraft(locator, { ...oldSource, repositoryName: '', repositoryChosen: false });
    expect(root.querySelector<HTMLInputElement>('#repository-0-locator')!.value).toBe('film 007768837, image 113');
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
    const source = { ...emptyForm().source, mode: 'new' as const, title: 'Libro de bautismos' };
    const form = { ...emptyForm(), source, names: [{ ...emptyName(0), nameAsWritten: 'Kept' }], couples: [{ key: 0, people: [-1, -1], quote: '' }], storedRelationships: [couple] };
    window.localStorage.setItem('kapwa.citationDraft.new', JSON.stringify({ savedAt: 1, form }));
    await go('/citations/new');
    expect(noticeShown()).toBe(true);
    press('Restore');
    expect(root.textContent).not.toContain('Married couple');
    expect(root.querySelector('[data-family-line]')).toBeNull();
    type('#citation-locator', 'f. 1');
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
    type('#citation-locator', 'f. 1');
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
