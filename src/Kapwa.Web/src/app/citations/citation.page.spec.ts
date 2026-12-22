import '../testing/layout';
import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Router, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { routes } from '../app.routes';
import { splitKey } from './citation.page';
import { emptyFact, emptyForm, emptyName, emptyRepositoryRow, formFromCitation } from './citation-form';
import { CitationView } from '../core/models';
import { Toasts } from '../core/toasts';
import { Confirmations } from '../edit/confirm-dialog';
import { commandItems, dialogDrawn, findButton, menuItem, noContent, openMenuFrom, openPopoverFrom, openRowMenu } from '../testing/dialog';
import { answerRepositorySearch, pendingRequest } from '../testing/http';
import { answerLinkedResearch } from '../testing/research-note';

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

/** Adds the name of the row to the tree as a new person, from the list its Link person button opens. */
function addToTree(row: HTMLElement): void {
  openPopoverFrom(findButton(row, 'Link person')!)
    .find((item) => item.hasAttribute('data-add-person'))!
    .click();
  harness.detectChanges();
}

/** The item with this text in the menu beside the save buttons, which it opens. */
function citationMenuItem(text: string): HTMLButtonElement {
  const items = openMenuFrom(root.querySelector<HTMLElement>('[data-citation-header] button.row-menu')!);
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
    await vi.waitFor(() => http.expectOne('/api/auth/me').flush({ userId: 'u1', userName: 'owner', role: 'editor' }));
    await navigation;
    root = harness.routeNativeElement as HTMLElement;
  });

  it('pins both saves in a bar once a new citation has something unsaved, and keeps Cancel in the header', () => {
    const header = root.querySelector<HTMLElement>('[data-citation-header]')!;
    expect(Array.from(header.querySelectorAll('a')).some((a) => a.textContent!.trim() === 'Cancel')).toBe(true);
    expect(root.querySelector('[data-save-bar]')).toBeNull();
    const headerSaves = header.querySelector<HTMLElement>('[data-header-saves]')!;
    expect(headerSaves.classList).toContain('flex');
    expect(headerSaves.classList).not.toContain('invisible');

    type('#citation-locator', 'f. 85');
    expect(headerSaves.classList).toContain('invisible');
    const bar = root.querySelector<HTMLElement>('[data-save-bar]')!;
    expect(findButton(bar, 'Save citation')).toBeDefined();
    expect(findButton(bar, 'Save and start the next citation')).toBeDefined();
  });

  it('starts centered without an image and opens resizable panels once an image is attached', () => {
    const imagePane = root.querySelector<HTMLElement>('[data-image-pane]')!;
    expect(imagePane.classList).toContain('hidden');
    expect(findButton(root, 'Attach image')).toBeDefined();

    drop(new File([new Uint8Array([1, 2, 3])], 'page.png', { type: 'image/png' }));
    const group = root.querySelector('hlm-resizable-group')!;
    const panels = group.querySelectorAll(':scope > hlm-resizable-panel');
    expect(panels.length).toBe(2);
    expect(imagePane.classList).not.toContain('hidden');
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
    // The row's list floats in an overlay on the page, and is the only list open.
    document.body.querySelector<HTMLElement>('[role="option"]')!.click();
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
      results: [{ id: 's1', sex: null, lifeStatus: null, parentPlaceId: null, untrusted: { nameAsWritten: 'Maribojoc baptisms', writtenAs: null, writtenInSourceTitle: null } }],
    });
    harness.detectChanges();
    document.body.querySelector<HTMLElement>('[role="option"]')!.click();
    harness.detectChanges();
  }

  async function opened(id: string, search = ''): Promise<void> {
    await vi.waitFor(() => http.expectOne('/api/auth/me').flush({ userId: 'u1', userName: 'owner', role: 'editor' }));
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
    document.body.querySelector<HTMLElement>('[role="option"]')!.click();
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

  it('a new source keeps the notes typed for it when its title is changed', async () => {
    await chooseNewSource('Libro');
    type('#citation-source-notes', 'Damaged cover');
    await chooseNewSource('Libro de bautismos');
    expect(root.querySelector<HTMLTextAreaElement>('#citation-source-notes')!.value).toBe('Damaged cover');
    typeLocators();
    press('Save citation');
    const post = http.expectOne('/api/citations');
    expect(post.request.body.source).toEqual({ title: 'Libro de bautismos', notes: 'Damaged cover' });
    post.flush({ citationId: 'c9', sourceId: 's2' });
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
    const options = document.body.querySelectorAll<HTMLElement>('[role="option"]');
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

  it('counts a chosen image as an unsaved change', async () => {
    await pickCopy();
    const status = root.querySelector<HTMLElement>('[data-citation-header] [role="status"]')!;
    drop(new File(['x'], 'page.png', { type: 'image/png' }));
    // With the row taken out the form is as it began, so only the image is unsaved.
    press('Remove', root.querySelector<HTMLElement>('[data-repository-row]')!);
    expect(status.textContent!.trim()).toBe('Unsaved changes');
  });

  async function pickCopy(): Promise<void> {
    addRepositoryRow();
    await pickRepository(0, 'Family', 'FamilySearch');
  }

  it('takes an image on a citation with no repositories and saves it after the citation', async () => {
    await chooseFoundSource();
    typeLocators();
    expect(root.querySelector('[data-no-repository]')).toBeNull();
    expect(root.textContent).not.toContain('Add a repository');
    const file = new File([new Uint8Array([1, 2, 3])], 'page.png', { type: 'image/png' });
    drop(file);
    expect(root.querySelector<HTMLImageElement>('img')!.getAttribute('src')).toContain('blob:');
    expect(findButton(root, 'Choose a different image')!.disabled).toBe(false);
    press('Save citation');
    http.expectOne('/api/citations').flush({ citationId: 'c9', sourceId: 's1' });
    const upload = http.expectOne('/api/citations/c9/media?fileName=page.png');
    expect(upload.request.body).toBe(file);
    upload.flush({ id: 'm1', created: true });
    await opened('c9');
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
    return { id, sex: 'male', lifeStatus: null, parentPlaceId: null, untrusted: { nameAsWritten: name, writtenAs, writtenInSourceTitle: null } };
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
    openPopoverFrom(findButton(nameRow(0), 'Link person')!);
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
    const items = openPopoverFrom(findButton(nameRow(0), 'Link person')!);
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
    expect(findButton(nameRow(0), 'Link person')).toBeDefined();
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
    line.querySelector<HTMLButtonElement>(`#${label.getAttribute('for')}`)!.click();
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
      'Engagement',
      'Intention to marry',
      'Separation',
      'Divorce',
      'Annulment',
      'Residence',
      'Partnership',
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

  it('adds a divorce between two named people in the spouse role and a marriage of a kind from a list', async () => {
    await chooseFoundSource();
    typeLocators();
    await newPerson(0, 'Eleuterio Alagon');
    await newPerson(1, 'Maria Lopez');

    addFact('Divorce');
    let selects = factLine(0).querySelectorAll<HTMLSelectElement>('[data-who] select');
    expect(selects.length).toBe(2);
    choose(selects[0], '0');
    choose(selects[1], '1');
    typeLabelled(factLine(0), 'Date', '1930');

    addFact('Marriage');
    selects = factLine(0).querySelectorAll<HTMLSelectElement>('[data-who] select');
    choose(selects[0], '0');
    choose(selects[1], '1');
    const kind = factLine(0).querySelector<HTMLSelectElement>('select#fact-1-value')!;
    expect(Array.from(kind.options).map((o) => o.textContent?.trim())).toEqual(['', 'Civil', 'Religious', 'Customary', 'Civil union']);
    expect(factLine(0).querySelector('input#fact-1-value')).toBeNull();
    choose(kind, 'civil_union');

    press('Save citation');
    const post = http.expectOne('/api/citations');
    expect(post.request.body.facts).toEqual([
      {
        type: 'divorce',
        participants: [
          { name: 'n0', role: 'spouse' },
          { name: 'n1', role: 'spouse' },
        ],
        date: '1930',
      },
      {
        type: 'marriage',
        participants: [
          { name: 'n0', role: 'spouse' },
          { name: 'n1', role: 'spouse' },
        ],
        value: 'civil_union',
      },
    ]);
    post.flush({ citationId: 'c9', sourceId: 's1' });
    await opened('c9');
  });

  it('gives a partnership and an intention to marry a free-text kind and two partners', async () => {
    await chooseFoundSource();
    typeLocators();
    await newPerson(0, 'Eleuterio Alagon');
    await newPerson(1, 'Maria Lopez');
    addFact('Partnership');
    const selects = factLine(0).querySelectorAll<HTMLSelectElement>('[data-who] select');
    choose(selects[0], '0');
    choose(selects[1], '1');
    expect(boxLabels(factLine(0))).toContain('Kind');
    expect(factLine(0).querySelector('select#fact-0-value')).toBeNull();
    typeLabelled(factLine(0), 'Kind', 'common law');
    press('Save citation');
    const post = http.expectOne('/api/citations');
    expect(post.request.body.facts).toEqual([
      {
        type: 'partnership',
        participants: [
          { name: 'n0', role: 'partner' },
          { name: 'n1', role: 'partner' },
        ],
        value: 'common law',
      },
    ]);
    post.flush({ citationId: 'c9', sourceId: 's1' });
    await opened('c9');
  });

  it('a fact needs someone, and a pair fact two different people', async () => {
    await chooseFoundSource();
    typeLocators();
    await newPerson(0, 'Eleuterio Alagon');
    addFact('Birth');
    addFact('Divorce');
    press('Save citation');
    http.expectNone('/api/citations');
    expect(factLine(1).textContent).toContain('Choose who this fact is about.');
    expect(factLine(0).textContent).toContain('A divorce needs two different people.');
    const selects = factLine(0).querySelectorAll<HTMLSelectElement>('[data-who] select');
    choose(selects[0], '0');
    choose(selects[1], '0');
    press('Save citation');
    http.expectNone('/api/citations');
    expect(factLine(0).textContent).toContain('A divorce needs two different people.');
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
      lifeStatus: null,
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
      lifeStatus: null,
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
      lifeStatus: null,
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
      lifeStatus: null,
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
    harness.detectChanges();
    expect(root.textContent).toContain('3 names · 0 facts · 1 relationship');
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
          status: null,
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

      // Prefilled, it can be saved as it stands, so its saves show although nothing is unsaved.
      expect(root.querySelector('[data-save-bar]')).toBeNull();
      expect(root.querySelector('[data-header-saves]')!.classList).not.toContain('invisible');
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
      const person = { id: 'p1', sex: 'male', lifeStatus: null, version: 1, names: [], relationships: [], externalIds: [], namedIn: [], facts: [] };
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
      document.body.querySelector<HTMLElement>('[role="option"]')!.click();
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
      source: { id: 's1', holdings: [], untrusted: { title: 'Libro de bautismos', notes: null } },
      untrusted: { locator: 'f. 84, no. 461', notes: null, transcription: null },
      translations: [],
      repositories: [],
      media: [{ mediaId: 'm1', citationId: 'c1', citationHoldingId: 'h1', sourceId: null, holdingIds: [], contentType: 'image/png', byteSize: 3, sha256: 'x', untrusted: { name: null, originalFileName: null, notes: null } }],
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
          factOrRelationshipType: 'baptism',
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
          factOrRelationshipType: 'occupation',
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
          factOrRelationshipType: null,
          targetDeleted: true,
          persons: [],
          citedByCount: 0,
        },
      ],
      ...overrides,
    };
  }

  async function open(search = '', body: CitationView = stored(), role = 'editor'): Promise<void> {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter(routes)] });
    http = TestBed.inject(HttpTestingController);
    harness = await RouterTestingHarness.create();
    const navigation = harness.navigateByUrl(`/citations/c1${search}`);
    await vi.waitFor(() => http.expectOne('/api/auth/me').flush({ userId: 'u1', userName: 'owner', role }));
    (await pendingRequest(http, '/api/citations/c1')).flush(body);
    await navigation;
    await settle();
    await answerLinkedResearch(http);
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

  it('shows a viewer the citation without a way to change it', async () => {
    await open('', stored(), 'viewer');
    const inputs = Array.from(root.querySelectorAll<HTMLInputElement | HTMLTextAreaElement>('[data-section] input, [data-section] textarea'));
    expect(inputs.length).toBeGreaterThan(0);
    expect(inputs.filter((box) => !box.matches(':disabled'))).toEqual([]);
    expect(root.querySelector('#citation-locator')!.matches(':disabled')).toBe(true);
    expect(findButton(root, 'Save changes')).toBeUndefined();
    expect(findButton(root, 'Discard changes')).toBeUndefined();
    expect(root.querySelector('[data-citation-header] button.row-menu')).toBeNull();
    expect(root.querySelector('[data-add-fact]')).toBeNull();
    const names = root.querySelector('app-name-rows')!;
    expect(names.textContent).toContain('Eleuterio Alagon');
    expect(names.querySelector('a[href="/persons/p1"]')).not.toBeNull();
    expect(names.querySelector('app-row-menu')).toBeNull();
    expect(names.querySelector('app-person-picker')).toBeNull();
    expect(findButton(names, 'Yes, link')).toBeUndefined();
    expect(names.querySelectorAll('[data-name-row]').length).toBe(2);
  });

  it('folds where it is away under a heading that sums it up, and keeps the rest open', async () => {
    await open();
    expect(isOpen('where')).toBe(false);
    expect(isOpen('names')).toBe(true);
    expect(isOpen('facts')).toBe(true);
    expect(isOpen('relationships')).toBe(true);
    const where = root.querySelector<HTMLElement>('[data-section="where"]')!;
    expect(where.querySelector('h3')!.textContent).toContain('Where it is');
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

  it('lays out each accordion section inside its fieldset without inert contentClass attributes', async () => {
    await open();
    for (const section of ['where', 'names', 'facts', 'relationships']) {
      const content = root.querySelector<HTMLElement>(`[data-section="${section}"] hlm-accordion-content`)!;
      expect(content.hasAttribute('contentClass')).toBe(false);
      const fieldset = content.querySelector<HTMLFieldSetElement>('fieldset')!;
      expect(fieldset.classList.contains('grid')).toBe(true);
    }
  });

  it('opens and flags a folded section when a save finds something to fix in it', async () => {
    await open();
    type('#citation-date', 'sometime');
    expect(isOpen('where')).toBe(false);
    press('Save changes');
    expect(isOpen('where')).toBe(true);
    expect(root.querySelector('[data-section="where"] h3')!.textContent).toContain('Needs attention');
    expect(root.querySelector('[data-section="names"] h3')!.textContent).not.toContain('Needs attention');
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

  it('pins a save bar only while something is unsaved, and lets the header scroll away', async () => {
    await open();
    const header = root.querySelector<HTMLElement>('[data-citation-header]')!;
    const status = header.querySelector('[role="status"]')!;
    const saveBar = () => root.querySelector<HTMLElement>('[data-save-bar]');
    expect(header.classList).not.toContain('sticky');
    expect(status.textContent!.trim()).toBe('');
    expect(saveBar()).toBeNull();

    type('#citation-locator', 'f. 85, no. 461');
    expect(status.textContent!.trim()).toBe('Unsaved changes');
    expect(saveBar()!.classList).toContain('sticky');
    expect(findButton(saveBar()!, 'Save changes')!.disabled).toBe(false);

    press('Discard changes', saveBar()!);
    expect(saveBar()).toBeNull();
    expect(status.textContent!.trim()).toBe('');
  });

  it('says in a toast that a stored citation was saved, once it has been read again', async () => {
    await open();
    const shown = vi.spyOn(TestBed.inject(Toasts), 'success').mockImplementation(() => undefined);
    type('#citation-locator', 'f. 85, no. 461');
    press('Save changes');
    http.expectOne((r) => r.url === '/api/citations/c1' && r.method === 'PUT').flush(null, noContent);
    const read = await pendingRequest(http, '/api/citations/c1');
    expect(shown).not.toHaveBeenCalled();
    read.flush(stored());
    await settle();
    expect(shown).toHaveBeenCalledExactlyOnceWith('Saved');
  });

  it('saves from the header instead of the bar in the wide split', async () => {
    await open();
    const headerSaves = root.querySelector<HTMLElement>('[data-header-saves]')!;
    type('#citation-locator', 'f. 85, no. 461');
    const split = !root.querySelector('[data-image-pane]')!.classList.contains('hidden');
    expect(headerSaves.classList.contains('lg:flex')).toBe(split);
    expect(root.querySelector('[data-save-bar]')!.classList.contains('lg:hidden')).toBe(split);

    root.querySelector<HTMLButtonElement>('[data-toggle-image-pane]')!.click();
    await settle();
    expect(headerSaves.classList.contains('lg:flex')).toBe(!split);
    expect(root.querySelector('[data-save-bar]')!.classList.contains('lg:hidden')).toBe(!split);
  });

  it("sets a name's role and sends it with the citation", async () => {
    const witnessed = (role: string | null): CitationView => {
      const base = stored();
      return { ...base, names: base.names.map((name, index) => (index === 0 ? { ...name, role } : name)) };
    };
    const roleSelect = (index: number) => root.querySelectorAll<HTMLElement>('[data-name-row]')[index].querySelector<HTMLSelectElement>('[data-role] select')!;
    const choose = (select: HTMLSelectElement, value: string) => {
      select.value = value;
      select.dispatchEvent(new Event('change'));
      harness.detectChanges();
    };
    await open('', witnessed('witness'));
    expect(Array.from(roleSelect(0).options).map((o) => [o.value, o.textContent?.trim()])).toEqual([
      ['', ''],
      ['godparent', 'Godparent'],
      ['witness', 'Witness'],
      ['officiant', 'Officiant'],
      ['other', 'Other'],
    ]);
    expect(roleSelect(0).value).toBe('witness');
    expect(roleSelect(1).value).toBe('');

    choose(roleSelect(0), 'godparent');
    press('Save changes');
    const first = http.expectOne((r) => r.url === '/api/citations/c1' && r.method === 'PUT');
    expect(first.request.body.names[0].role).toBe('godparent');
    expect('role' in first.request.body.names[1]).toBe(false);
    first.flush(null, noContent);
    (await pendingRequest(http, '/api/citations/c1')).flush(witnessed('godparent'));
    await settle();
    expect(roleSelect(0).value).toBe('godparent');

    choose(roleSelect(0), '');
    press('Save changes');
    const second = http.expectOne((r) => r.url === '/api/citations/c1' && r.method === 'PUT');
    expect('role' in second.request.body.names[0]).toBe(false);
    second.flush(null, noContent);
    await pendingRequest(http, '/api/citations/c1');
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
    expect(Array.from(table.querySelectorAll('th')).map((h) => h.textContent?.trim())).toEqual(['Name as written & notes', 'Role', 'Person']);
    const heading = root.querySelector('[data-section="names"] h3')!;
    expect(heading.querySelector('[data-summary]')!.textContent).toBe('2 names');
    expect(heading.textContent).toContain('1 not linked');
    const rows = Array.from(root.querySelectorAll<HTMLElement>('tr[data-name-row]'));
    expect(rows.length).toBe(3);

    expect(findButton(rows[0], 'Antonio Alagon')).toBeDefined();
    expect(findButton(rows[1], 'Link person')).toBeDefined();
    expect(findButton(rows[0], 'Link person')).toBeUndefined();

    const items = openPopoverFrom(findButton(rows[1], 'Link person')!);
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

  it('offers no source editing on a stored citation, only a link to its source', async () => {
    await open();
    const items = openMenuFrom(root.querySelector<HTMLElement>('[data-citation-header] button.row-menu')!).map((item) => item.textContent!.trim());
    expect(items).toContain('Delete citation');
    expect(items).not.toContain('Edit source');
    expect(root.querySelector('[data-source-link]')!.getAttribute('href')).toBe('/sources/s1');
  });

  it('hides the image on request below the wide layout and shows it again', async () => {
    await open();
    const panel = root.querySelector('app-image-panel')!;
    const figure = () => panel.querySelector('figure')!;
    const controls = () => panel.querySelector('button[aria-label="Zoom in"]')!.parentElement!;
    const toolbar = controls().parentElement!;
    const hideButton = findButton(toolbar, 'Hide image')!;
    // One row of controls: the panel's buttons sit in the viewer's toolbar, above the image.
    expect(hideButton).toBeDefined();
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
    expect(findButton(toolbar, 'Hide image')).toBeUndefined();

    findButton(toolbar, 'Show image')!.click();
    await settle();
    expect(figure().classList).not.toContain('max-lg:hidden');
    expect(findButton(toolbar, 'Hide image')).toBeDefined();
  });

  describe('with texts', () => {
    const texted = (overrides: Partial<CitationView> = {}) =>
      stored({
        untrusted: { locator: 'f. 84, no. 461', notes: null, transcription: 'Die 3 Maii\nbaptizavi' },
        translations: [
          { id: 't1', language: 'en', languageName: 'English', transcriptionChanged: false, untrusted: { text: 'On May 3\nI baptised' } },
          { id: 't2', language: 'es', languageName: 'Spanish', transcriptionChanged: false, untrusted: { text: 'El 3 de mayo\nbauticé' } },
        ],
        ...overrides,
      });
    const tabs = () => Array.from(root.querySelectorAll<HTMLElement>('[data-image-pane] [role="tab"]'));
    const shownText = () => root.querySelector<HTMLElement>('[data-image-pane] [role="tabpanel"]:not([hidden]) [data-text]')!;

    afterEach(() => window.localStorage.clear());

    it("shows the texts in the record pane, opening on the reader's language", async () => {
      vi.spyOn(navigator, 'languages', 'get').mockReturnValue(['fr-FR', 'es-PH', 'en']);
      await open('', texted(), 'viewer');
      const pane = root.querySelector<HTMLElement>('[data-image-pane]')!;
      expect(pane.querySelector('app-image-viewer, app-image-panel')).not.toBeNull();
      expect(tabs().map((tab) => tab.textContent!.trim())).toEqual(['Transcription', 'English', 'Spanish']);
      expect(tabs().find((tab) => tab.getAttribute('aria-selected') === 'true')!.textContent!.trim()).toBe('Spanish');
      expect(shownText().textContent).toBe('El 3 de mayo\nbauticé');
      expect(shownText().classList).toContain('whitespace-pre-wrap');
      expect(root.querySelectorAll('[data-section]').length).toBe(4);
      expect(root.querySelector('[data-section="text"]')).toBeNull();
      expect(pane.querySelector('textarea')).toBeNull();
    });

    it('opens on the transcription when no browser language has a translation', async () => {
      vi.spyOn(navigator, 'languages', 'get').mockReturnValue(['fr-FR']);
      await open('', texted(), 'viewer');
      expect(tabs().find((tab) => tab.getAttribute('aria-selected') === 'true')!.textContent!.trim()).toBe('Transcription');
      expect(shownText().textContent).toBe('Die 3 Maii\nbaptizavi');
    });

    it('shows the record pane for a text with no image and hides it when there is neither', async () => {
      await open('', texted({ media: [] }), 'viewer');
      const pane = root.querySelector<HTMLElement>('[data-image-pane]')!;
      expect(pane.classList).not.toContain('hidden');
      expect(tabs().length).toBe(3);
      expect(pane.querySelector('app-image-panel')).toBeNull();
      expect(root.querySelector('[data-toggle-image-pane]')!.textContent!.trim()).toBe('Hide text');
    });

    it('hides the record pane for a citation with neither an image nor a text', async () => {
      await open('', stored({ media: [] }), 'viewer');
      expect(root.querySelector('[data-image-pane]')!.classList).toContain('hidden');
      expect(root.querySelector('[data-toggle-image-pane]')).toBeNull();
    });

    const typeIn = (box: HTMLTextAreaElement, text: string): void => {
      box.value = text;
      box.dispatchEvent(new Event('input'));
      harness.detectChanges();
    };
    const shownBox = () => root.querySelector<HTMLTextAreaElement>('[data-image-pane] [role="tabpanel"]:not([hidden]) textarea')!;
    const tab = (name: string) => tabs().find((t) => t.textContent!.trim() === name)!;
    const selectTab = (name: string) => {
      tab(name).click();
      harness.detectChanges();
    };
    const selected = () => tabs().find((t) => t.getAttribute('aria-selected') === 'true')!.textContent!.trim();
    const addLanguage = async (typed: string, name: string) => {
      const add = root.querySelector<HTMLElement>('[data-add-translation]')!;
      add.click();
      TestBed.tick();
      await vi.waitFor(() => expect(commandItems().length).toBeGreaterThan(0));
      if (typed !== '') {
        const input = document.body.querySelector<HTMLInputElement>('.cdk-overlay-container input')!;
        input.value = typed;
        input.dispatchEvent(new Event('input'));
        TestBed.tick();
      }
      commandItems().find((item) => item.textContent!.includes(name))!.click();
      harness.detectChanges();
    };
    const languages = [
      { tag: 'en', name: 'English' },
      { tag: 'es', name: 'Spanish' },
      { tag: 'la', name: 'Latin' },
    ];

    it("saves a transcription, a new translation and a removed one in the page's one save", async () => {
      vi.spyOn(navigator, 'languages', 'get').mockReturnValue(['fr']);
      await open('', texted({ untrusted: { locator: 'f. 84, no. 461', notes: null, transcription: 'Die 3 Maii' }, translations: [texted().translations[0]] }));
      typeIn(shownBox(), 'Die 3 Maii\nbaptizavi');
      root.querySelector<HTMLElement>('[data-add-translation]')!.click();
      TestBed.tick();
      http.expectOne('/api/languages').flush(languages);
      await vi.waitFor(() => expect(commandItems().map((i) => i.textContent!.trim())).toEqual(['Latinla', 'Spanishes']));
      const input = document.body.querySelector<HTMLInputElement>('.cdk-overlay-container input')!;
      input.value = 'lat';
      input.dispatchEvent(new Event('input'));
      TestBed.tick();
      await vi.waitFor(() => expect(commandItems().map((i) => i.textContent!.trim())).toEqual(['Latinla']));
      commandItems()[0].click();
      harness.detectChanges();
      expect(selected()).toBe('Latin');
      typeIn(shownBox(), 'Die tertia Maii');
      selectTab('English');
      press('Remove translation', root.querySelector('[data-image-pane]')!);
      expect(selected()).toBe('Transcription');
      press('Save changes');
      const put = http.expectOne((r) => r.url === '/api/citations/c1' && r.method === 'PUT');
      expect(put.request.body.citation.transcription).toBe('Die 3 Maii\nbaptizavi');
      expect(put.request.body.citation.translations).toEqual([{ language: 'la', text: 'Die tertia Maii' }]);
      expect(put.request.body.remove.translationLanguages).toEqual(['en']);
    });

    it('blocks a save that leaves a translation without text', async () => {
      vi.spyOn(navigator, 'languages', 'get').mockReturnValue(['fr']);
      await open('', texted({ translations: [] }));
      root.querySelector<HTMLElement>('[data-add-translation]')!.click();
      TestBed.tick();
      http.expectOne('/api/languages').flush(languages);
      await vi.waitFor(() => expect(commandItems().length).toBe(3));
      commandItems().find((i) => i.textContent!.includes('Latin'))!.click();
      harness.detectChanges();
      await addLanguage('', 'Spanish');
      selectTab('Transcription');
      press('Save changes');
      http.expectNone((r) => r.method === 'PUT');
      harness.detectChanges();
      expect(selected()).toBe('Latin');
      expect(root.querySelector('[data-image-pane]')!.textContent).toContain('Write the translation or remove it.');
      selectTab('Spanish');
      typeIn(shownBox(), 'a');
      expect(selected()).toBe('Spanish');
    });

    const hint = () => root.querySelector<HTMLElement>('[data-image-pane] [role="tabpanel"]:not([hidden]) [data-transcription-changed]');
    const spanishChanged = () => texted({ translations: [texted().translations[0], { ...texted().translations[1], transcriptionChanged: true }] });

    it('clears the changed-transcription hint when the translation is said to still match', async () => {
      vi.spyOn(navigator, 'languages', 'get').mockReturnValue(['fr']);
      await open('', spanishChanged());
      selectTab('English');
      expect(hint()).toBeNull();
      selectTab('Spanish');
      expect(hint()!.textContent).toContain('The transcription has changed since this translation was saved.');
      const bar = root.querySelector<HTMLElement>('[role="status"]');
      expect(bar?.textContent ?? '').not.toContain('Unsaved changes');
      press('Still matches', hint()!);
      expect(hint()).toBeNull();
      expect(root.querySelector('[role="status"]')!.textContent!.trim()).toBe('Unsaved changes');
      press('Save changes');
      const put = http.expectOne((r) => r.url === '/api/citations/c1' && r.method === 'PUT');
      expect(put.request.body.citation.translations).toEqual([{ language: 'es', text: 'El 3 de mayo\nbauticé' }]);
      put.flush(null, noContent);
      (await pendingRequest(http, '/api/citations/c1')).flush(texted());
      await settle();
      selectTab('Spanish');
      expect(hint()).toBeNull();
    });

    it('shows a reader the changed-transcription hint without its button', async () => {
      vi.spyOn(navigator, 'languages', 'get').mockReturnValue(['es']);
      await open('', spanishChanged(), 'viewer');
      expect(hint()!.textContent).toContain('The transcription has changed since this translation was saved.');
      expect(findButton(hint()!, 'Still matches')).toBeUndefined();
    });

    it('starts a transcription on a citation with no image and no text', async () => {
      await open('', stored({ media: [] }));
      const pane = () => root.querySelector<HTMLElement>('[data-image-pane]')!;
      expect(pane().classList).toContain('hidden');
      expect(findButton(root, 'Write a transcription')).toBeDefined();
      expect(root.querySelector('[data-drop-area]')).not.toBeNull();
      press('Write a transcription');
      expect(pane().classList).not.toContain('hidden');
      expect(pane().querySelector('[data-drop-area]')).not.toBeNull();
      expect(root.querySelectorAll('[data-drop-area]').length).toBe(1);
      expect(findButton(root, 'Write a transcription')).toBeUndefined();
      typeIn(shownBox(), 'line one\nline two');
      press('Save changes');
      const put = http.expectOne((r) => r.url === '/api/citations/c1' && r.method === 'PUT');
      expect(put.request.body.citation.transcription).toBe('line one\nline two');
    });

    it('goes back to Write a transcription when the started text is discarded', async () => {
      await open('', stored({ media: [] }));
      press('Write a transcription');
      typeIn(shownBox(), 'word');
      press('Discard changes');
      expect(root.querySelector('[data-image-pane]')!.classList).toContain('hidden');
      expect(findButton(root, 'Write a transcription')).toBeDefined();
    });

    it('keeps the pane and the box when a stored transcription is emptied', async () => {
      await open('', texted({ media: [], translations: [] }));
      typeIn(shownBox(), '');
      expect(root.querySelector('[data-image-pane]')!.classList).not.toContain('hidden');
      expect(shownBox()).not.toBeNull();
    });

    it('gives an editor the transcription box with nothing stored, and a viewer none', async () => {
      await open('', stored(), 'editor');
      expect(root.querySelector('[data-image-pane] textarea')).not.toBeNull();
    });

    it('opens the image and the text at the split the user last dragged to', async () => {
      window.localStorage.setItem('kapwa.citationRecordSplit', JSON.stringify([30, 70]));
      await open('', texted(), 'viewer');
      const panels = root.querySelectorAll<HTMLElement>('[data-image-pane] hlm-resizable-panel');
      expect(panels[0].style.flex).toMatch(/^30 1 0/);
      expect(panels[1].style.flex).toMatch(/^70 1 0/);
    });
  });

  it('uses a centered single-column layout when a stored citation has no image', async () => {
    await open('', { ...stored(), media: [] });
    expect(root.querySelector('[data-image-pane]')!.classList).toContain('hidden');
    expect(findButton(root, 'Attach image')).toBeDefined();
  });

  it('toggles the image pane on desktop, keeps Show image reachable at narrow widths, and preserves viewer and editor state', async () => {
    const base = stored();
    await open('', {
      ...base,
      media: [
        base.media[0],
        { ...base.media[0], mediaId: 'm2' },
      ],
    });
    const imagePane = () => root.querySelector<HTMLElement>('[data-image-pane]')!;
    expect(imagePane().classList).not.toContain('hidden');

    // Advance to image 2, zoom in, and open a stored fact editor before hiding the image pane.
    root.querySelector<HTMLButtonElement>('button[aria-label="Next"]')!.click();
    root.querySelector<HTMLButtonElement>('button[aria-label="Zoom in"]')!.click();
    pressEdit(root.querySelector<HTMLElement>('#link-l1')!);
    await settle();
    expect(root.textContent).toContain('2 of 2');
    expect(root.textContent).toContain('125%');
    expect(findButton(root.querySelector<HTMLElement>('#link-l1')!, 'Close')).toBeDefined();

    const toggle = () => root.querySelector<HTMLButtonElement>('[data-toggle-image-pane]')!;
    expect(toggle().textContent!.trim()).toBe('Hide images (2)');
    expect(toggle().classList).toContain('hidden');
    toggle().click();
    await settle();
    expect(imagePane().classList).toContain('hidden');
    expect(toggle().textContent!.trim()).toBe('Show images (2)');
    expect(toggle().classList).toContain('inline-flex');
    expect(toggle().classList).not.toContain('hidden');
    expect(findButton(root.querySelector<HTMLElement>('#link-l1')!, 'Close')).toBeDefined();

    toggle().click();
    await settle();
    expect(imagePane().classList).not.toContain('hidden');
    expect(root.textContent).toContain('2 of 2');
    expect(root.textContent).toContain('125%');
  });

  it('accepts an image dropped on the form even while the image pane is hidden, and leaves non-file drops alone', async () => {
    await open();
    root.querySelector<HTMLButtonElement>('[data-toggle-image-pane]')!.click();
    await settle();
    expect(root.querySelector('[data-image-pane]')!.classList).toContain('hidden');

    const form = root.querySelector<HTMLFormElement>('form')!;
    const textDragOver = new Event('dragover', { bubbles: true, cancelable: true });
    Object.defineProperty(textDragOver, 'dataTransfer', { value: { types: ['text/plain'] } });
    form.dispatchEvent(textDragOver);
    expect(textDragOver.defaultPrevented).toBe(false);

    const textDrop = new Event('drop', { bubbles: true, cancelable: true });
    Object.defineProperty(textDrop, 'dataTransfer', { value: { types: ['text/plain'], files: [] } });
    root.querySelector<HTMLInputElement>('#citation-locator')!.dispatchEvent(textDrop);
    expect(textDrop.defaultPrevented).toBe(false);

    const file = new File([new Uint8Array([1, 2, 3])], 'extra.png', { type: 'image/png' });
    const fileDragOver = new Event('dragover', { bubbles: true, cancelable: true });
    Object.defineProperty(fileDragOver, 'dataTransfer', { value: { types: ['Files'] } });
    form.dispatchEvent(fileDragOver);
    expect(fileDragOver.defaultPrevented).toBe(true);

    const fileDrop = new Event('drop', { bubbles: true, cancelable: true });
    Object.defineProperty(fileDrop, 'dataTransfer', { value: { types: ['Files'], files: [file] } });
    form.dispatchEvent(fileDrop);
    expect(fileDrop.defaultPrevented).toBe(true);
    const upload = http.expectOne('/api/citations/c1/media?fileName=extra.png');
    upload.flush({ id: 'm2', created: true });
    (await pendingRequest(http, '/api/citations/c1')).flush(stored());
    await settle();
    expect(root.querySelector('[data-image-pane]')!.classList).not.toContain('hidden');
  });

  it('opens with the split the user last dragged to', async () => {
    window.localStorage.setItem(splitKey, JSON.stringify([35, 65]));
    try {
      await open();
      const panels = root.querySelectorAll<HTMLElement>('form > hlm-resizable-group > hlm-resizable-panel');
      expect(panels[0].style.flex).toMatch(/^35 1 0/);
      expect(panels[1].style.flex).toMatch(/^65 1 0/);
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
      expect(root.querySelector('[data-copies] dt')!.textContent).toBe('Repositories');
      expect(items[0].querySelector('app-web-link a')!.textContent!.trim()).toBe('View online ↗');
      expect(items[0].querySelector('a[href="/repositories/r1"]')!.textContent).toContain('FamilySearch');
      expect(items[0].querySelector('app-web-link a')!.getAttribute('href')).toBe('https://example.org/image/5');
      expect(items[1].querySelector('app-web-link a')!.getAttribute('href')).toBe('https://example.org/catalog/2');
      expect(items[2].querySelector('a[href="/repositories/r3"]')).not.toBeNull();
      expect(items[2].querySelector('app-web-link a')).toBeNull();
    });

    it('labels a single copy as one repository', async () => {
      await open('', { ...stored(), repositories: [copy('h1', 'r1', 'FamilySearch', null, null)] });
      expect(root.querySelector('[data-copies] dt')!.textContent).toBe('Repository');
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
    document.body.querySelector<HTMLElement>('[role="option"]')!.click();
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

  it('labels the record date', async () => {
    const date = { normalized: '1917-10-14', sortDate: '1917-10-14', qualifier: 'exact', calendar: 'gregorian' } as const;
    await open('', { ...stored(), date });
    const recordDate = root.querySelector('[data-record-date]')!;
    expect(recordDate.querySelector('dt')!.textContent).toBe('Record date');
    expect(recordDate.querySelector('dd')!.textContent).toBe('14 October 1917');
  });

  it('is headed Citation, with its source still labelled, when it does not say where in the source it is', async () => {
    const base = stored();
    await open('', { ...base, untrusted: { ...base.untrusted, locator: null } });
    expect(root.querySelector('h1')!.textContent!.trim()).toBe('Citation');
    const source = root.querySelector<HTMLAnchorElement>('[data-source-link]')!;
    expect(source.textContent!.trim()).toBe('Libro de bautismos');
    expect(source.closest('div')!.querySelector('dt')!.textContent).toBe('Source');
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

  it('edits the place in the source and the repository rows', async () => {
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
    expect(rows().length).toBe(1);

    press('Save changes');
    const put = http.expectOne((r) => r.url === '/api/citations/c1' && r.method === 'PUT');
    expect(put.request.body.citation.locator).toBe('f. 85, no. 461');
    expect(put.request.body.citation.repositories).toEqual([{ id: 'h2', repositoryId: 'r2', locator: 'image 4' }]);
    expect(put.request.body.remove).toEqual({ citationHoldingIds: ['h1'] });
    put.flush(null, noContent);
    await pendingRequest(http, '/api/citations/c1');
  });

  it('removes a repository row whose copy holds images without asking', async () => {
    const base = stored();
    const copy = { id: 'h1', holdingId: 'hd1', repositoryId: 'r1', untrusted: { repositoryName: 'FamilySearch', locator: null, url: null, holdingUrl: null } };
    await open('', { ...base, repositories: [copy], media: [{ ...base.media[0], mediaId: 'm1', citationHoldingId: 'h1' }] });

    findButton(root.querySelector<HTMLElement>('[data-repository-row]')!, 'Remove')!.click();
    harness.detectChanges();
    expect(TestBed.inject(Confirmations).request()).toBeNull();
    expect(root.querySelectorAll('[data-repository-row]').length).toBe(0);

    press('Save changes');
    const put = http.expectOne((r) => r.url === '/api/citations/c1' && r.method === 'PUT');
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

  describe('the Source box', () => {
    const sourceBox = () => root.querySelector<HTMLInputElement>('[data-section="where"] input[role="combobox"]')!;
    const move = () => http.match((r) => r.url === '/api/citations/c1' && r.method === 'PUT');

    function openWhere(): void {
      root.querySelector<HTMLButtonElement>('[data-section="where"] button[brnAccordionTrigger]')!.click();
      harness.detectChanges();
    }

    function typeInSourceBox(text: string): void {
      const box = sourceBox();
      box.value = text;
      box.dispatchEvent(new Event('input'));
      harness.detectChanges();
    }

    function option(text: string): HTMLElement {
      return Array.from(document.body.querySelectorAll<HTMLElement>('[role="option"]')).find((item) => item.textContent!.includes(text))!;
    }

    it('moves a stored citation to the source picked in the Source box', async () => {
      const dated = { ...stored().source, date: { normalized: '1903', sortDate: '1903-01-01', qualifier: 'exact', calendar: 'gregorian' } };
      await open('', stored({ source: dated }));
      expect(root.textContent).toContain('The source is dated 1903');
      openWhere();
      expect(sourceBox().value).toBe('Libro de bautismos');
      expect(root.querySelector('[data-source-moves]')).toBeNull();

      typeInSourceBox('Loon');
      const search = await vi.waitFor(() =>
        http.expectOne((r) => r.url === '/api/search' && r.params.get('q') === 'Loon' && r.params.get('kind') === 'source'),
      );
      search.flush({
        kind: 'source',
        truncated: false,
        results: [{ id: 's2', sex: null, lifeStatus: null, parentPlaceId: null, untrusted: { nameAsWritten: 'Loon marriages', writtenAs: null, writtenInSourceTitle: null } }],
      });
      harness.detectChanges();
      option('Loon marriages').click();
      harness.detectChanges();

      expect(root.querySelector('[data-source-moves]')!.textContent).toBe('Moves to "Loon marriages" when you save.');
      expect(root.textContent).not.toContain('The source is dated');

      press('Save changes');
      const put = http.expectOne((r) => r.url === '/api/citations/c1' && r.method === 'PUT');
      expect(put.request.body.sourceId).toBe('s2');
      expect('source' in put.request.body).toBe(false);
      put.flush(null, noContent);
      await pendingRequest(http, '/api/citations/c1');
    });

    it('starts a new source chosen on a stored citation with empty notes', async () => {
      const base = stored();
      await open('', stored({ source: { ...base.source, untrusted: { title: 'Libro de bautismos', notes: 'Bound volume.' } } }));
      openWhere();
      typeInSourceBox('Loon burials');
      http.match((r) => r.url === '/api/search');
      option('New source').click();
      harness.detectChanges();

      expect(root.querySelector<HTMLTextAreaElement>('#citation-source-notes')!.value).toBe('');
      press('Save changes');
      const put = http.expectOne((r) => r.url === '/api/citations/c1' && r.method === 'PUT');
      expect(put.request.body.source).toEqual({ title: 'Loon burials' });
      expect('sourceId' in put.request.body).toBe(false);
      put.flush(null, noContent);
      await pendingRequest(http, '/api/citations/c1');
    });

    it('saves a stored citation without a source when the Source box is left alone', async () => {
      await open();
      openWhere();
      type('#citation-locator', 'f. 85');
      press('Save changes');
      const put = http.expectOne((r) => r.url === '/api/citations/c1' && r.method === 'PUT');
      expect('sourceId' in put.request.body).toBe(false);
      expect('source' in put.request.body).toBe(false);
      put.flush(null, noContent);
      await pendingRequest(http, '/api/citations/c1');
    });

    it('blocks the save when the Source box of a stored citation holds text that was not picked', async () => {
      await open();
      openWhere();
      typeInSourceBox('Loon');
      http.match((r) => r.url === '/api/search');
      press('Save changes');
      expect(move().length).toBe(0);
      expect(root.textContent).toContain('Choose a source or add a new one.');
    });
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
    const upload = http.expectOne('/api/citations/c1/media?fileName=page.png');
    expect(upload.request.method).toBe('POST');
    expect(upload.request.body).toBe(file);
    upload.flush({ id: 'm2', created: true });
    const media = { mediaId: 'm2', citationId: 'c1', citationHoldingId: 'h1', sourceId: null, holdingIds: [], contentType: 'image/png', byteSize: 3, sha256: 'y', untrusted: { name: null, originalFileName: null, notes: null } };
    (await pendingRequest(http, '/api/citations/c1')).flush(stored({ media: [...stored().media, media] }));
    await vi.waitFor(() => {
      harness.detectChanges();
      expect(root.textContent).not.toContain(sentence);
    });
    expect(root.querySelector<HTMLInputElement>('#name-1')!.value).toBe('Someone else');
    expect(root.textContent).toContain('1 of 2');
  });

  it('uploads an image dropped on a stored citation with no repositories at once', async () => {
    const dropped = (file: File) => {
      const drop = new Event('drop', { bubbles: true, cancelable: true });
      Object.defineProperty(drop, 'dataTransfer', { value: { files: [file] } });
      root.querySelector<HTMLElement>('[data-drop-area]')!.dispatchEvent(drop);
      harness.detectChanges();
    };
    const file = new File([new Uint8Array([1, 2, 3])], 'page.png', { type: 'image/png' });
    await open('', stored({ repositories: [], media: [] }));
    expect(root.textContent).not.toContain('Add a repository to attach an image');
    dropped(file);
    const upload = http.expectOne('/api/citations/c1/media?fileName=page.png');
    expect(upload.request.method).toBe('POST');
    expect(upload.request.body).toBe(file);
    upload.flush({ id: 'm2', created: true });
    (await pendingRequest(http, '/api/citations/c1')).flush(stored({ repositories: [], media: [] }));
  });

  it('shows a viewer the copy an image was taken from, without a way to change it', async () => {
    const copy = { id: 'h1', holdingId: 'hd-h1', repositoryId: 'r-h1', untrusted: { repositoryName: 'FamilySearch', locator: null, url: null, holdingUrl: null } };
    const image = { mediaId: 'm1', citationId: 'c1', citationHoldingId: 'h1', sourceId: null, holdingIds: [], contentType: 'image/png', byteSize: 3, sha256: 'x', untrusted: { name: null, originalFileName: null, notes: null } };
    await open('', stored({ repositories: [copy], media: [image] }), 'viewer');
    const select = root.querySelector<HTMLSelectElement>('[data-image-copy] select')!;
    expect(select.selectedOptions[0].textContent!.trim()).toBe('FamilySearch');
    expect(select.disabled).toBe(true);
  });

  it('changes the copy an image was taken from at once', async () => {
    const copy = (id: string, name: string) => ({
      id,
      holdingId: 'hd-' + id,
      repositoryId: 'r-' + id,
      untrusted: { repositoryName: name, locator: null, url: null, holdingUrl: null },
    });
    const image = (holding: string | null) => ({ mediaId: 'm1', citationId: 'c1', citationHoldingId: holding, sourceId: null, holdingIds: [], contentType: 'image/png', byteSize: 3, sha256: 'x', untrusted: { name: null, originalFileName: null, notes: null } });
    const copies = [copy('h1', 'FamilySearch'), copy('h2', 'Parish B')];
    await open('', stored({ repositories: copies, media: [image('h1')] }));
    const select = root.querySelector<HTMLSelectElement>('[data-image-copy] select')!;
    expect(Array.from(select.options).map((o) => o.textContent!.trim())).toEqual(['FamilySearch', 'Parish B', 'Not said']);
    expect(select.value).toBe('h1');
    select.value = 'h2';
    select.dispatchEvent(new Event('change'));
    const put = http.expectOne('/api/media/m1');
    expect(put.request.method).toBe('PUT');
    expect(put.request.body).toEqual({ name: null, citationHoldingId: 'h2' });
    put.flush(null, noContent);
    (await pendingRequest(http, '/api/citations/c1')).flush(stored({ repositories: copies, media: [image('h2')] }));
    await settle();
    expect(root.querySelector<HTMLSelectElement>('[data-image-copy] select')!.value).toBe('h2');
  });

  it('shows the stored copy again when a change of copy is refused', async () => {
    const copy = (id: string, name: string) => ({
      id,
      holdingId: 'hd-' + id,
      repositoryId: 'r-' + id,
      untrusted: { repositoryName: name, locator: null, url: null, holdingUrl: null },
    });
    const image = { mediaId: 'm1', citationId: 'c1', citationHoldingId: 'h1', sourceId: null, holdingIds: [], contentType: 'image/png', byteSize: 3, sha256: 'x', untrusted: { name: null, originalFileName: null, notes: null } };
    const copies = [copy('h1', 'FamilySearch'), copy('h2', 'Parish B')];
    await open('', stored({ repositories: copies, media: [image] }));
    const select = root.querySelector<HTMLSelectElement>('[data-image-copy] select')!;
    select.value = 'h2';
    select.dispatchEvent(new Event('change'));
    await settle();
    http
      .expectOne('/api/media/m1')
      .flush({ code: 'record_not_found', message: 'No such copy.' }, { status: 404, statusText: 'Not Found' });
    (await pendingRequest(http, '/api/citations/c1')).flush(stored({ repositories: copies, media: [{ ...image }] }));
    await settle();
    expect(root.querySelector<HTMLSelectElement>('[data-image-copy] select')!.value).toBe('h1');
  });

  it('takes no image on a copy removed after it took an image since the citation was read', async () => {
    const familySearch = {
      id: 'h1',
      holdingId: 'hd-h1',
      repositoryId: 'r1',
      untrusted: { repositoryName: 'FamilySearch', locator: null, url: null, holdingUrl: null },
    };
    const image = { mediaId: 'm2', citationId: 'c1', citationHoldingId: 'h1', sourceId: null, holdingIds: [], contentType: 'image/png', byteSize: 3, sha256: 'y', untrusted: { name: null, originalFileName: null, notes: null } };
    const dropped = () => {
      const drop = new Event('drop', { bubbles: true, cancelable: true });
      Object.defineProperty(drop, 'dataTransfer', { value: { files: [new File([new Uint8Array([1, 2, 3])], 'page.png', { type: 'image/png' })] } });
      root.querySelector<HTMLElement>('[data-drop-area]')!.dispatchEvent(drop);
      harness.detectChanges();
    };
    await open('', stored({ repositories: [familySearch], media: [] }));
    dropped();
    http.expectOne('/api/citations/c1/media?fileName=page.png').flush({ id: 'm2', created: true });
    (await pendingRequest(http, '/api/citations/c1')).flush(stored({ repositories: [familySearch], media: [image] }));
    await settle();

    const row = root.querySelector<HTMLElement>('[data-repository-row]')!;
    findButton(row, 'Remove')!.click();
    harness.detectChanges();
    expect(root.querySelectorAll('[data-repository-row]').length).toBe(0);

    // Until the save, the image still names its copy in the From choice, and a drop still uploads with no copy.
    expect(root.querySelector<HTMLSelectElement>('[data-image-copy] select')!.value).toBe('h1');
    expect(root.textContent).not.toContain('Add a repository to attach an image');
    dropped();
    http.expectOne('/api/citations/c1/media?fileName=page.png');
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
      factOrRelationshipType: 'parent_child',
      targetDeleted: false,
      persons: [from, to],
      relationship: { relationshipType: types[index], status: null, untrusted: { notes } },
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
      factOrRelationshipType: type,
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
        line.querySelector<HTMLButtonElement>(`#${who.getAttribute('for')}`)!.click();
        harness.detectChanges();
      }
      http.match('/api/persons/p1').forEach((request) =>
        request.flush({ id: 'p1', sex: 'male', lifeStatus: null, version: 1, names: [], facts: [], relationships: [], externalIds: [], namedIn: [] }),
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

    async function editRelationship(line: HTMLElement, type: string, flushed: CitationView, id: string, says: string): Promise<void> {
      line.querySelector<HTMLButtonElement>('button[data-edit-relationship]')!.click();
      harness.detectChanges();
      await dialogDrawn('app-relationship-dialog');
      expect(document.body.querySelector('app-relationship-dialog')!.textContent).toContain(says);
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
      expect(compact(lines[0])).toContain('By birth · cited by this citation only');
      expect(compact(lines[1])).toContain('Adopted · cited by 2 citations');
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
      const status = document.body.querySelector<HTMLSelectElement>('#relationship-status')!;
      status.value = 'challenged';
      status.dispatchEvent(new Event('change'));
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
      const cited = '2 citations support it, and changes show under each of them.';
      await editRelationship(familyLines()[1], 'step', related(['birth', 'birth', 'step']), 'r3', cited);
      expect(compact(familyLines()[1])).toContain('Step · cited by 2 citations');
      expect(root.querySelector<HTMLInputElement>('#name-1')!.value).toBe('Someone else');
      expect(saveChanges().disabled).toBe(false);

      const alone = 'This relationship belongs to the tree. Changes show everywhere it appears.';
      await editRelationship(root.querySelector<HTMLElement>('#link-l4')!, 'adopted', related(['adopted', 'birth', 'step']), 'r1', alone);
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
    const listOpened = async () => {
      await vi.waitFor(() => http.expectOne('/api/auth/me').flush({ userId: 'u1', userName: 'owner', role: 'editor' }));
      await vi.waitFor(() => expect(TestBed.inject(Router).url).toBe('/citations'));
    };
    const deleteRequest = (factsAndRelationships: string) =>
      http.expectOne((r) => r.url === '/api/citations/c1' && r.method === 'DELETE' && r.params.get('factsAndRelationships') === factsAndRelationships);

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
      await listOpened();
    });

    it('counts an association only this citation supports among what deleting it can remove', async () => {
      const body = related();
      const association = {
        citationLinkId: 'l7',
        position: 0,
        targetType: 'association',
        targetId: 'a1',
        factOrRelationshipType: 'employer',
        targetDeleted: false,
        persons: [person('p2', 'Antonio Alagon'), person('p4', 'Agustin Alagon')],
        association: { role: 'employer', untrusted: { notes: null } },
        citedByCount: 1,
      };
      await open('', { ...body, cites: [...body.cites, association] });
      citationMenuItem('Delete citation').click();
      await dialogDrawn('app-delete-citation-dialog');
      const text = (dialog().textContent ?? '').replace(/\s+/g, ' ');
      expect(text).toContain('Its 2 names and 5 citation links go with it.');
      expect(text).toContain('4 facts, relationships and associations are cited by this citation only.');
      findButton(dialog(), 'Cancel')!.click();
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
      await listOpened();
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
      expect(body.remove).toEqual({ citationLinkIds: ['l1'], citationLinkIdsWithFactOrRelationship: ['l4', 'l5'] });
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
      const who = line.querySelectorAll<HTMLButtonElement>('[role="checkbox"]');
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
      source: { id: 's1', holdings: [], untrusted: { title: 'Libro de bautismos', notes: null } },
      untrusted: { locator: 'f. 84, no. 461', notes: null, transcription: null },
      translations: [],
      repositories: [],
      media: [],
      names: [{ id: `n-${id}`, position: 0, untrusted: { nameAsWritten: `Name of ${id}`, notes: null }, person: null }],
      cites: [],
    };
  }

  async function go(url: string, body?: CitationView): Promise<void> {
    const navigation = harness.navigateByUrl(url);
    await vi.waitFor(() => http.expectOne('/api/auth/me').flush({ userId: 'u1', userName: 'owner', role: 'editor' }));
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
    await vi.waitFor(() => http.expectOne('/api/auth/me').flush({ userId: 'u1', userName: 'owner', role: 'editor' }));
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

  it('saving or discarding clears the draft', async () => {
    await typeNewName('Eleuterio Alagon');
    await afterDebounce();
    await go('/');
    await go('/citations/new');
    press('Restore');
    type('input[role="combobox"]', 'Libro');
    document.body.querySelector<HTMLElement>('[role="option"]')!.click();
    harness.detectChanges();
    type('#citation-locator', 'f. 1');
    press('Save citation');
    http.expectOne('/api/citations').flush({ citationId: 'c9', sourceId: 's1' });
    await vi.waitFor(() => http.expectOne('/api/auth/me').flush({ userId: 'u1', userName: 'owner', role: 'editor' }));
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
