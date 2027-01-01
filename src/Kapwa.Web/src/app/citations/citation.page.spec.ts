import '../testing/layout';
import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, TestRequest, provideHttpClientTesting } from '@angular/common/http/testing';
import { Router, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { routes } from '../app.routes';
import { splitKey } from './citation.page';
import { emptyFact, emptyForm, emptyName, emptyRepositoryRow, formFromCitation } from './citation-form';
import { CitationView, IssueView, LifeStatusView, SearchHit } from '../core/models';
import { Toasts } from '../core/toasts';
import { Confirmations } from '../edit/confirm-dialog';
import { commandItems, confirmDialog, dialogDrawn, dialogGone, hostConfirmations, findButton, menuItem, noContent, openMenuFrom, openPopoverFrom, openRowMenu, typeInto } from '../testing/dialog';
import { loadOnTryAgain } from '../testing/failed-load';
import { answerRepositorySearch, pendingRequest } from '../testing/http';
import { expectKeptRecordPage, passOverKeptRecords } from '../testing/kept-records';
import { answerLinkedMemos } from '../testing/memo';
import { answerRecordIssues, expectRecordIssues, issueView, namingPeople } from '../testing/issue';
import { missingRecordNotice } from '../testing/missing-record';
import { personHit } from '../testing/person-picker';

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

/** Starts a new fact of the type from the row, through its panel of things to link. */
function createFact(row: HTMLElement, type: string): void {
  findButton(row, 'Link a fact or relationship')!.click();
  harness.detectChanges();
  openPopoverFrom(findButton(root.querySelector<HTMLElement>('[data-link-panel]')!, 'Create a new one')!)
    .find((item) => item.textContent?.trim() === type)!
    .click();
  harness.detectChanges();
}

/** Starts a new parent or child of the row's person, through its panel of things to link. */
function createFamily(row: HTMLElement, role: 'Parent' | 'Child'): void {
  findButton(row, 'Link a fact or relationship')!.click();
  harness.detectChanges();
  openPopoverFrom(findButton(root.querySelector<HTMLElement>('[data-link-panel]')!, 'Create a new one')!)
    .find((item) => item.hasAttribute('data-family') && item.textContent?.trim() === role)!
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
    hostConfirmations();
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
    expect(findButton(root, 'Add image')).toBeDefined();

    drop(new File([new Uint8Array([1, 2, 3])], 'page.png', { type: 'image/png' }));
    const group = root.querySelector('hlm-resizable-group')!;
    const panels = group.querySelectorAll(':scope > hlm-resizable-panel');
    expect(panels.length).toBe(2);
    expect(imagePane.classList).not.toContain('hidden');
    expect(panels[0].querySelector('app-image-panel')).not.toBeNull();
    expect(panels[1].querySelector('[data-detail-boxes]')).not.toBeNull();
    expect(group.querySelector('hlm-resizable-handle')!.getAttribute('role')).toBe('separator');
  });

  it('opens New citation ready to type, with repositories and notes folded', async () => {
    const boxes = [
      root.querySelector('input[role="combobox"]'),
      root.querySelector('#citation-locator'),
      root.querySelector('#citation-date'),
      root.querySelector('[data-name-box]'),
    ];
    for (const [i, box] of boxes.entries()) {
      expect(box).not.toBeNull();
      if (i > 0) {
        expect(boxes[i - 1]!.compareDocumentPosition(box!) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
      }
    }
    expect(root.querySelectorAll('[data-name-box]').length).toBe(1);
    expect(disclosed()).toBe('false');
    expect(root.querySelector('[data-counts]')).toBeNull();

    await chooseNewSource('Libro de bautismos');
    addRepositoryRow();
    typeRepository(0, 'Parish archive');
    await answerRepositorySearch(http, 'Parish archive', []);
    toggleDisclosure();
    expect(disclosed()).toBe('false');
    press('Save citation');
    http.match((r) => r.url === '/api/search');
    http.expectNone('/api/citations');
    expect(disclosed()).toBe('true');
    expect(root.textContent).toContain('Choose a repository or add a new one.');

    await pickRepository(0, 'Family', 'FamilySearch');
    toggleDisclosure();
    expect(disclosed()).toBe('false');
    press('Save and start the next citation');
    http.expectOne('/api/citations').flush({ citationId: 'c9', sourceId: 's2' });
    await harness.fixture.whenStable();
    harness.detectChanges();
    expect(disclosed()).toBe('true');
    expect(repositoryBox(0).value).toBe('FamilySearch');
  });

  it('shows no link to a source on a new citation', () => {
    expect(root.querySelector('[data-source-link]')).toBeNull();
  });

  function typeLocators(): void {
    type('#citation-locator', 'f. 84, no. 461');
  }

  /** The button that folds a new citation's repositories and notes away, and opens them. */
  const disclosure = () => findButton(root, 'Repositories and notes')!;
  const disclosed = () => disclosure().getAttribute('aria-expanded');

  function toggleDisclosure(): void {
    disclosure().click();
    harness.detectChanges();
  }

  /** Adds a row to the Repositories list and gives the number of rows there are. */
  function addRepositoryRow(): number {
    if (disclosed() === 'false') {
      toggleDisclosure();
    }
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

  function drop(file: File, target = '[data-drop-area]'): void {
    const area = root.querySelector<HTMLElement>(target)!;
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
    expect(findButton(root, 'Add image')!.disabled).toBe(false);
    press('Save citation');
    http.expectOne('/api/citations').flush({ citationId: 'c9', sourceId: 's1' });
    const upload = http.expectOne('/api/citations/c9/media?fileName=page.png');
    expect(upload.request.body).toBe(file);
    upload.flush({ id: 'm1', created: true });
    await opened('c9');
  });

  it('stages multiple pending images, lets them be renamed and removed, and sends custom names on save', async () => {
    await chooseFoundSource();
    typeLocators();
    const first = new File([new Uint8Array([1, 2])], 'front.png', { type: 'image/png' });
    const second = new File([new Uint8Array([3, 4])], 'back.png', { type: 'image/png' });
    const extra = new File([new Uint8Array([5, 6])], 'wrong.png', { type: 'image/png' });
    drop(first);
    drop(second);
    drop(extra);
    await harness.fixture.whenStable();
    harness.detectChanges();
    expect(root.textContent).toContain('3 of 3');

    // Remove the third staged image.
    menuItem(root.querySelector('[data-image-bar]')!, 'Remove image')!.click();
    await dialogDrawn(confirmDialog);
    findButton(document.body.querySelector(confirmDialog)!, 'Remove')!.click();
    await harness.fixture.whenStable();
    harness.detectChanges();
    expect(root.textContent).toContain('2 of 2');

    // Rename the second staged image via the details dialog.
    root.querySelector<HTMLButtonElement>('[data-image-caption]')!.click();
    await dialogDrawn('app-citation-image-dialog');
    typeInto('#citation-image-name', 'Back cover');
    findButton(document.body.querySelector('app-citation-image-dialog')!, 'Save')!.click();
    await dialogGone('app-citation-image-dialog');
    await harness.fixture.whenStable();
    harness.detectChanges();
    expect(root.querySelector('[data-image-caption]')!.textContent!.trim()).toBe('Back cover');

    press('Save citation');
    http.expectOne('/api/citations').flush({ citationId: 'c9', sourceId: 's1' });
    const upload1 = http.expectOne('/api/citations/c9/media?fileName=front.png');
    expect(upload1.request.body).toBe(first);
    upload1.flush({ id: 'm1', created: true });
    const upload2 = http.expectOne('/api/citations/c9/media?name=Back%20cover&fileName=back.png');
    expect(upload2.request.body).toBe(second);
    upload2.flush({ id: 'm2', created: true });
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
    expect(findButton(root, 'More details')).toBeUndefined();
    expect(root.querySelectorAll('[data-repository-row]').length).toBe(0);
    expect(addRepositoryRow()).toBe(1);
    const row = root.querySelector<HTMLElement>('[data-repository-row]')!;
    expect(row.querySelector('input[role="combobox"]')).not.toBeNull();
    expect(row.querySelector('label[for="repository-0-locator"]')!.textContent).toContain('Where in this copy');
    expect(row.querySelector('label[for="repository-0-url"]')!.textContent).toContain('Link');
  });

  it('offers an image and a transcription as two buttons and still takes a dropped image', () => {
    const line = disclosure().parentElement!;
    expect(findButton(line, 'Add image')).toBeDefined();
    expect(findButton(line, 'Add transcription')).toBeDefined();
    expect(root.textContent).not.toContain('No image attached');

    drop(new File([new Uint8Array([1, 2, 3])], 'page.png', { type: 'image/png' }), '#citation-locator');
    expect(root.querySelector('[data-image-pane]')!.classList).not.toContain('hidden');
    expect(root.querySelector('[data-image-pane] img')!.getAttribute('src')).toContain('blob:');
    expect(findButton(line, 'Add image')).toBeUndefined();
    expect(findButton(root.querySelector('[data-image-pane]')!, 'Add image')).toBeDefined();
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
      .flush({ code: 'invalid_value', message: 'This citation is already in the tree.' }, { status: 400, statusText: 'Bad Request' });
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

  function nameRow(index: number): HTMLElement {
    return root.querySelectorAll<HTMLElement>('[data-name-row]')[index];
  }

  async function typeName(index: number, text: string, hits: SearchHit[], notes?: string): Promise<void> {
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

  /** Opens the menu of a new person's sex and gives its choices, in order. */
  function openSexMenu(row: HTMLElement): HTMLButtonElement[] {
    document.body.querySelectorAll('.cdk-overlay-container [data-slot="dropdown-menu"]').forEach((menu) => menu.remove());
    row.querySelector<HTMLButtonElement>('[data-sex-menu]')!.click();
    return Array.from(document.body.querySelectorAll<HTMLButtonElement>('button[hlmDropdownMenuRadio]'));
  }

  function changeLink(index: number): void {
    menuItem(nameRow(index), 'Unlink person')!.click();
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
    expect(nameRow(1).textContent).toContain('Same person?');
    pressIn(nameRow(1), 'Yes, link');
    expect(nameRow(1)?.textContent ?? '').not.toContain('Same person?');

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
    expect(nameRow(0).textContent).toContain('Answer whether this is the same person.');

    pressIn(nameRow(0), 'No');
    expect(nameRow(0)?.textContent ?? '').not.toContain('Same person?');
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
    expect(nameRow(0).textContent).toContain('2 people in the tree have this name');
    expect(nameRow(0)?.textContent ?? '').not.toContain('Same person?');

    const notesBox = nameRow(1).querySelector<HTMLInputElement>('[data-notes-box]')!;
    notesBox.value = 'padrino';
    notesBox.dispatchEvent(new Event('input'));
    harness.detectChanges();
    press('Save citation');
    http.expectNone('/api/citations');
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
    request.flush({ kind: 'person', truncated: false, results: [personHit('p7', 'Silvestre Martinez', { untrusted: { nameAsWritten: 'Silvestre Martinez', writtenAs: 'Pbro. D. Silvestre', writtenInSourceTitle: null } })] });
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

  it('ignores Enter on stale hits while a new person search is pending', async () => {
    const draw = async () => {
      await harness.fixture.whenStable();
      harness.detectChanges();
    };
    await typeName(0, 'Eleuterio Alagon', []);
    openPopoverFrom(findButton(nameRow(0), 'Link person')!);
    http
      .expectOne((r) => r.url === '/api/search' && r.params.get('q') === 'Eleuterio Alagon')
      .flush({ kind: 'person', truncated: false, results: [personHit('p1', 'Eleuterio Alagon'), personHit('p2', 'Antonio Alagon')] });
    await draw();

    const box = document.body.querySelector<HTMLInputElement>('.cdk-overlay-container input[data-slot="command-input"]')!;
    const pressKey = async (key: string, keyCode: number) => {
      box.dispatchEvent(new KeyboardEvent('keydown', { key, keyCode, bubbles: true }));
      await draw();
    };

    box.value = 'Antonio';
    box.dispatchEvent(new Event('input'));
    await draw();
    const stale = commandItems().filter((item) => item.hasAttribute('data-person-option'));
    expect(stale.every((item) => item.disabled && item.getAttribute('aria-selected') !== 'true')).toBe(true);
    await pressKey('Enter', 13);
    expect(findButton(nameRow(0), 'Link person')).toBeDefined();

    const next = await vi.waitFor(() =>
      http.expectOne((r) => r.url === '/api/search' && r.params.get('q') === 'Antonio' && r.params.get('kind') === 'person'),
    );
    next.flush({ kind: 'person', truncated: false, results: [personHit('p2', 'Antonio Alagon')] });
    await draw();
    await pressKey('Enter', 13);
    expect(findButton(nameRow(0), 'Antonio Alagon')).toBeDefined();
  });

  it('tells namesakes apart by their dates and parents when linking a name', async () => {
    await typeName(0, 'Eleuterio Alagon', []);
    openPopoverFrom(findButton(nameRow(0), 'Link person')!);
    const lifeStatus: LifeStatusView = { status: 'unknown', reason: 'no_dates', year: null };
    const birth = { normalized: '1961', sortDate: '1961-01-01', qualifier: 'exact', calendar: 'gregorian' };
    const parents = ['Daniel Whitfield', 'Amina Diallo'].map((name) => ({ personId: name, sex: null, untrusted: { nameAsWritten: name } }));
    http
      .expectOne((r) => r.url === '/api/search' && r.params.get('q') === 'Eleuterio Alagon')
      .flush({
        kind: 'person',
        truncated: false,
        results: [
          personHit('p1', 'Eleuterio Alagon', { lifeStatus, life: { birth, death: null }, parents }),
          personHit('p2', 'Eleuterio Alagon', { lifeStatus, parents: [] }),
        ],
      });
    TestBed.tick();
    const people = commandItems().filter((item) => item.hasAttribute('data-person-option'));
    expect(people[0].textContent).toContain('born 1961 · child of Daniel Whitfield and Amina Diallo');
    expect(people[1].textContent).toContain('No dates or parents recorded');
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

  const editor = () => root.querySelector<HTMLElement>('[data-fact-editor]')!;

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

  /** The selects of the open fact that ask who its pair is. */
  const partners = () => Array.from(editor().querySelectorAll<HTMLSelectElement>('[data-with] select'));

  it('adds a fact from one list of types that narrows as a type is typed', async () => {
    await newPerson(0, 'Eleuterio Alagon');
    pressIn(nameRow(0), 'Link a fact or relationship');
    const panel = root.querySelector<HTMLElement>('[data-link-panel]')!;
    // Someone not in the tree yet has nothing there to link.
    expect(panel.textContent).not.toContain('Already in the tree');
    expect(panel.textContent).not.toContain('Loading');
    const items = openPopoverFrom(findButton(panel, 'Create a new one')!);
    expect(items.filter((item) => item.hasAttribute('data-family')).map((item) => item.textContent?.trim())).toEqual(['Parent', 'Child']);
    expect(items.filter((item) => item.hasAttribute('data-fact-type')).map((item) => item.textContent?.trim())).toEqual([
      'Baptism',
      'Birth',
      'Confirmation',
      'Marriage',
      'Engagement',
      'Intention to marry',
      'Separation',
      'Divorce',
      'Annulment',
      'Residence',
      'Partnership',
      'Occupation',
      'Classification',
      'Military service',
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
    expect(root.querySelectorAll('[data-fact-editor]').length).toBe(1);
    expect(editor().textContent).toContain('Burial');
    expect(root.querySelector('[data-link-panel]')).toBeNull();
    expect(nameRow(0).contains(editor())).toBe(true);
    expect(nameRow(0).querySelector('[data-support]')!.textContent!.replace(/\s+/g, ' ').trim()).toContain('Burial · new');
  });

  it('a new fact shows only the boxes its type uses', async () => {
    await newPerson(0, 'Eleuterio Alagon');
    createFact(nameRow(0), 'Baptism');
    let labels = boxLabels(editor());
    expect(labels).toContain('Date');
    expect(labels).not.toContain('Quote');
    expect(labels).not.toContain('Value');
    expect(editor().querySelector('app-place-picker')).not.toBeNull();

    createFact(nameRow(0), 'Occupation');
    labels = boxLabels(editor());
    expect(labels).toContain('Occupation');
    expect(labels).toContain('Date');
    expect(editor().querySelector('app-place-picker')).toBeNull();

    createFact(nameRow(0), 'Death');
    expect(boxLabels(editor())).toContain('Cause');
    expect(boxLabels(editor())).toContain('Date');
  });

  it('labels the value box with what the type\'s value is', async () => {
    await newPerson(0, 'Eleuterio Alagon');
    for (const [button, label] of [['Occupation', 'Occupation'], ['Death', 'Cause']]) {
      createFact(nameRow(0), button);
      const labels = boxLabels(editor());
      expect(labels).toContain(label);
      expect(labels).not.toContain('Value');
    }
  });

  it('opens a new fact\'s boxes again from its line, and Remove takes the fact away', async () => {
    await newPerson(0, 'Eleuterio Alagon');
    await newPerson(1, 'Maria Lopez');
    createFact(nameRow(0), 'Residence');
    tick(editor(), 'Maria Lopez');
    pressIn(editor(), 'Done');

    menuItem(nameRow(1).querySelector<HTMLElement>('[data-support]')!, 'Edit')!.click();
    await harness.fixture.whenStable();
    harness.detectChanges();
    expect(nameRow(1).contains(editor())).toBe(true);
    expect(root.querySelectorAll('[data-fact-editor]').length).toBe(1);
    expect(boxLabels(editor())).toContain('Eleuterio Alagon');
    expect(boxLabels(editor())).not.toContain('Maria Lopez');

    pressIn(editor(), 'Remove');
    expect(editor()).toBeNull();
    expect(root.querySelector('[data-support]')).toBeNull();
  });

  it('shows a new fact no row is left to show after the rows, where everyone is chosen', async () => {
    await chooseFoundSource();
    typeLocators();
    await newPerson(0, 'Eleuterio Alagon');
    createFact(nameRow(0), 'Birth');
    changeLink(0);
    const others = () => root.querySelector<HTMLElement>('[data-others]')!;
    expect(others().textContent).toContain('Birth');
    expect(editor()).not.toBeNull();
    expect(nameRow(0).contains(editor())).toBe(false);
    expect(editor().textContent).toContain('Link a name or add it to the tree to choose it here.');
    pressIn(editor(), 'Done');

    press('Save citation');
    await harness.fixture.whenStable();
    harness.detectChanges();
    http.expectNone('/api/citations');
    expect(editor().querySelector('legend')!.textContent!.trim()).toBe('For');
    expect(editor().textContent).toContain('Choose who this fact is about.');

    addToTree(nameRow(0));
    expect(nameRow(0).contains(editor())).toBe(false);
    press('Save citation');
    const post = http.expectOne('/api/citations');
    expect(post.request.body.facts).toEqual([{ type: 'birth', participants: [{ name: 'n0', role: 'child' }] }]);
    post.flush({ citationId: 'c9', sourceId: 's1' });
    await opened('c9');
  });

  it('states a military service with its force, unit and rank', async () => {
    await chooseFoundSource();
    typeLocators();
    await newPerson(0, 'Eleuterio Alagon');
    createFact(nameRow(0), 'Military service');
    expect(boxLabels(editor()).slice(0, 4)).toEqual(['Military force', 'Unit', 'Rank', 'Date']);
    expect(boxLabels(editor())).not.toContain('Value');
    expect(editor().querySelector('app-place-picker')).not.toBeNull();
    expect(editor().textContent).toContain('Such as Royal Navy or Union Army.');

    typeLabelled(editor(), 'Military force', ' Luzon Guerrilla Army Forces ');
    typeLabelled(editor(), 'Rank', 'Private');
    typeLabelled(editor(), 'Unit', '  ');
    pressIn(editor(), 'Done');
    expect(nameRow(0).querySelector('[data-support]')!.textContent!.replace(/\s+/g, ' ')).toContain('Military service, Private, Luzon Guerrilla Army Forces');

    press('Save citation');
    const post = http.expectOne('/api/citations');
    expect(post.request.body.facts).toEqual([
      { type: 'military_service', participants: [{ name: 'n0', role: 'subject' }], militaryForce: 'Luzon Guerrilla Army Forces', rank: 'Private' },
    ]);
    post.flush({ citationId: 'c9', sourceId: 's1' });
    await opened('c9');
  });

  it('a fact for two people is saved as one fact each, and a marriage as one fact for both', async () => {
    await chooseFoundSource();
    typeLocators();
    await newPerson(0, 'Eleuterio Alagon');
    await newPerson(1, 'Maria Lopez');

    createFact(nameRow(0), 'Residence');
    tick(editor(), 'Maria Lopez');
    typeLabelled(editor(), 'Date', '1917');

    createFact(nameRow(0), 'Marriage');
    expect(partners().length).toBe(1);
    choose(partners()[0], '1');
    typeLabelled(editor(), 'Date', '1914-02-03');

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

    createFact(nameRow(0), 'Divorce');
    choose(partners()[0], '1');
    typeLabelled(editor(), 'Date', '1930');

    createFact(nameRow(0), 'Marriage');
    choose(partners()[0], '1');
    const kind = editor().querySelector<HTMLSelectElement>('select#fact-1-value')!;
    expect(Array.from(kind.options).map((o) => o.textContent?.trim())).toEqual(['', 'Civil', 'Religious', 'Customary', 'Civil union']);
    expect(editor().querySelector('input#fact-1-value')).toBeNull();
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
    createFact(nameRow(0), 'Partnership');
    choose(partners()[0], '1');
    expect(boxLabels(editor())).toContain('Kind');
    expect(editor().querySelector('select#fact-0-value')).toBeNull();
    typeLabelled(editor(), 'Kind', 'common law');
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

  it('a pair fact needs two different people', async () => {
    await chooseFoundSource();
    typeLocators();
    await newPerson(0, 'Eleuterio Alagon');
    await newPerson(1, 'Maria Lopez');
    createFact(nameRow(0), 'Divorce');
    press('Save citation');
    http.expectNone('/api/citations');
    expect(editor().textContent).toContain('A divorce needs two different people.');

    // With the row it was started from no longer a person, no row shows it, and both of the pair are chosen.
    pressIn(editor(), 'Done');
    changeLink(0);
    press('Save citation');
    await harness.fixture.whenStable();
    harness.detectChanges();
    expect(boxLabels(editor())).toEqual(expect.arrayContaining(['First person', 'Second person']));
    choose(partners()[0], '1');
    choose(partners()[1], '1');
    press('Save citation');
    http.expectNone('/api/citations');
    expect(editor().textContent).toContain('A divorce needs two different people.');
  });

  it('an unreadable date blocks saving and a readable one is shown in words', async () => {
    await chooseFoundSource();
    typeLocators();
    await newPerson(0, 'Eleuterio Alagon');
    createFact(nameRow(0), 'Birth');
    typeLabelled(editor(), 'Date', '1917-10-14');
    expect(editor().textContent).toContain('Shown as 14 October 1917');

    typeLabelled(editor(), 'Date', '31 Feb 1900');
    expect(editor().textContent).toContain('Use a date like 1917-10-14, 1917-10, 1917, 14 Oct 1917 or abt 1917.');
    press('Save citation');
    http.expectNone('/api/citations');

    createFact(nameRow(0), 'Occupation');
    typeLabelled(editor(), 'Date', '1917-10-14');
    expect(editor().textContent).toContain('Shown as 14 October 1917');
    typeLabelled(editor(), 'Date', '31 Feb 1900');
    expect(editor().textContent).toContain('Use a date like');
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

  const antonioWithBirth = () => ({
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

  /** Links the person's birth to the first row, which is linked to Antonio Alagon, from its panel. */
  async function linkBirth(): Promise<void> {
    await typeName(0, 'Antonio Alagon', [personHit('p1', 'Antonio Alagon')]);
    pressIn(nameRow(0), 'Yes, link');
    pressIn(nameRow(0), 'Link a fact or relationship');
    (await pendingRequest(http, '/api/persons/p1')).flush(antonioWithBirth());
    await harness.fixture.whenStable();
    harness.detectChanges();
    pressIn(root.querySelector<HTMLElement>('[data-link-panel]')!, 'Link');
  }

  it('a cited fact is let go when its name stops being that person', async () => {
    await chooseFoundSource();
    typeLocators();
    await linkBirth();
    expect(nameRow(0).querySelector('[data-support]')!.textContent).toContain('newly linked');

    changeLink(0);
    addToTree(nameRow(0));
    expect(root.querySelector('[data-support]')).toBeNull();
    press('Save citation');
    const post = http.expectOne('/api/citations');
    expect(post.request.body.facts).toEqual([]);
    post.flush({ citationId: 'c9', sourceId: 's1' });
    await opened('c9');
  });

  it('saves a cited fact by its ID, and does not offer it twice', async () => {
    await chooseFoundSource();
    typeLocators();
    await linkBirth();
    pressIn(nameRow(0), 'Link a fact or relationship');
    await harness.fixture.whenStable();
    harness.detectChanges();
    expect(root.querySelector('[data-link-panel]')!.textContent).toContain('Everything in the tree for Antonio Alagon is linked here');
    http.expectNone('/api/persons/p1');
    press('Save citation');
    const post = http.expectOne('/api/citations');
    expect(post.request.body.facts).toEqual([{ factId: 'f1' }]);
    post.flush({ citationId: 'c9', sourceId: 's1' });
    await opened('c9');
  });

  it('adds a new fact from a person\'s row, also for others', async () => {
    await chooseFoundSource();
    typeLocators();
    await newPerson(0, 'Eleuterio Alagon');
    await newPerson(1, 'Maria Lopez');
    await newPerson(2, 'Antonio Alagon');

    createFact(nameRow(1), 'Residence');
    expect(boxLabels(editor())).not.toContain('Maria Lopez');
    tick(editor(), 'Antonio Alagon');
    pressIn(editor(), 'Done');
    expect(editor()).toBeNull();

    createFact(nameRow(0), 'Marriage');
    const selects = editor().querySelectorAll<HTMLSelectElement>('[data-with] select');
    expect(selects.length).toBe(1);
    choose(selects[0], '1');

    press('Save citation');
    const post = http.expectOne('/api/citations');
    expect(post.request.body.facts).toEqual([
      { type: 'residence', participants: [{ name: 'n1', role: 'subject' }] },
      { type: 'residence', participants: [{ name: 'n2', role: 'subject' }] },
      {
        type: 'marriage',
        participants: [
          { name: 'n0', role: 'spouse' },
          { name: 'n1', role: 'spouse' },
        ],
      },
    ]);
    post.flush({ citationId: 'c9', sourceId: 's1' });
    await opened('c9');
  });

  it('opens the fact that blocks a save', async () => {
    await chooseFoundSource();
    typeLocators();
    await newPerson(0, 'Eleuterio Alagon');
    createFact(nameRow(0), 'Birth');
    typeLabelled(editor(), 'Date', '31 Feb 1900');
    pressIn(editor(), 'Done');
    expect(editor()).toBeNull();

    press('Save citation');
    await harness.fixture.whenStable();
    harness.detectChanges();
    expect(editor().querySelector<HTMLInputElement>('app-date-input input')!.value).toBe('31 Feb 1900');
    expect(editor().textContent).toContain('Use a date like');
    http.expectNone('/api/citations');
  });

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

  const relationshipEditor = () => root.querySelector<HTMLElement>('[data-relationship-editor]')!;
  const childSelect = () => relationshipEditor().querySelector<HTMLSelectElement>('[data-child] select')!;
  const parentSelects = () => Array.from(relationshipEditor().querySelectorAll<HTMLSelectElement>('[data-parent] select'));
  const typeSelect = () => relationshipEditor().querySelector<HTMLSelectElement>('[data-type] select')!;
  const supportLines = (index: number) => Array.from(nameRow(index).querySelectorAll<HTMLElement>('[data-support]'));
  const supported = (index: number) => supportLines(index).map((line) => line.textContent!.replace(/\s+/g, ' ').trim());

  it('opens the dialog of a newly linked fact on a new citation and takes what it saved', async () => {
    await chooseFoundSource();
    await typeName(0, 'Antonio Alagon', [personHit('p1', 'Antonio Alagon')]);
    pressIn(nameRow(0), 'Yes, link');
    const birth = (date: string) => ({
      id: 'f1',
      type: 'birth',
      kind: 'event',
      untrusted: { value: null, notes: null },
      participants: [{ personId: 'p1', sex: 'male', role: 'child', untrusted: { roleAsWritten: null, nameAsWritten: 'Antonio Alagon' } }],
      date: { normalized: date, sortDate: date, qualifier: 'exact', calendar: 'gregorian' },
      order: 0,
      unsourced: true,
      citations: [],
    });
    const antonio = (date: string) => ({ ...relatedRead('p1', []), names: [{ untrusted: { nameAsWritten: 'Antonio Alagon' } }], facts: [birth(date)] });

    pressIn(nameRow(0), 'Link a fact or relationship');
    (await pendingRequest(http, '/api/persons/p1')).flush(antonio('1891'));
    await harness.fixture.whenStable();
    harness.detectChanges();
    pressIn(root.querySelector<HTMLElement>('[data-link-panel]')!, 'Link');

    findButton(nameRow(0), 'Birth, 1891')!.click();
    harness.detectChanges();
    (await pendingRequest(http, '/api/persons/p1')).flush(antonio('1891'));
    await dialogDrawn('app-fact-dialog');
    document.body.querySelector<HTMLButtonElement>('app-fact-dialog button[type="submit"]')!.click();
    TestBed.tick();
    http.expectOne('/api/facts/f1').flush(null, noContent);
    (await pendingRequest(http, '/api/persons/p1')).flush(antonio('1892'));
    await harness.fixture.whenStable();
    harness.detectChanges();
    expect(findButton(nameRow(0), 'Birth, 1892')).toBeDefined();
    document.body.querySelectorAll('.cdk-overlay-container').forEach((c) => (c.innerHTML = ''));
    window.localStorage.clear();
  });

  it('a family line saves one relationship per parent', async () => {
    await chooseFoundSource();
    typeLocators();
    await newPerson(0, 'Eleuterio Alagon');
    await typeName(1, 'Antonio Alagon', [personHit('p1', 'Antonio Alagon')]);
    pressIn(nameRow(1), 'Yes, link');
    await typeName(2, 'Tomasa Pantillana', [personHit('p2', 'Tomasa Pantillana')]);
    pressIn(nameRow(2), 'Yes, link');

    createFamily(nameRow(0), 'Parent');
    const line = relationshipEditor();
    expect(boxLabels(line).filter((text) => text === 'Parent').length).toBe(2);
    expect(childSelect().value).toBe('0');
    const parents = parentSelects();
    choose(parents[0], '1');
    choose(parents[1], '2');
    const type = line.querySelector<HTMLSelectElement>('[data-type] select')!;
    expect(type.value).toBe('birth');
    expect(type.options[0].textContent?.trim()).toBe('By birth');
    choose(type, 'step');
    expect(boxLabels(line)).not.toContain('Quote');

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
    createFamily(nameRow(0), 'Parent');
    choose(parentSelects()[0], '1');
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
    pressIn(nameRow(0), 'Yes, link');
    await typeName(1, 'Agustin Alagon', [personHit('p2', 'Agustin Alagon')]);
    pressIn(nameRow(1), 'Yes, link');
    await newPerson(2, 'Eleuterio Alagon');

    createFamily(nameRow(0), 'Parent');
    choose(parentSelects()[0], '1');
    expect(relationshipEditor().textContent).not.toContain('Already in the tree');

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
    expect(relationshipEditor().textContent).toContain('Already in the tree');
    expect(typeSelect().disabled).toBe(true);
    expect(typeSelect().value).toBe('adopted');
    expect(typeSelect().selectedOptions[0].textContent?.trim()).toBe('Adopted');

    createFamily(nameRow(2), 'Parent');
    choose(parentSelects()[0], '0');
    expect(relationshipEditor().textContent).toContain('New');
    expect(relationshipEditor().textContent).not.toContain('Already in the tree');
  });

  it('a family line that is incomplete blocks saving', async () => {
    await chooseFoundSource();
    typeLocators();
    await newPerson(0, 'Eleuterio Alagon');
    await newPerson(1, 'Maria Lopez');

    createFamily(nameRow(0), 'Parent');
    press('Save citation');
    http.expectNone('/api/citations');
    expect(relationshipEditor().textContent).toContain('Choose the child and at least one parent.');

    choose(parentSelects()[0], '0');
    press('Save citation');
    http.expectNone('/api/citations');
    expect(relationshipEditor().textContent).toContain('A person cannot be on one line twice.');

    choose(parentSelects()[0], '1');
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
      createFamily(nameRow(0), 'Parent');
      choose(parentSelects()[0], '1');
    }
    press('Save citation');
    http.expectNone('/api/citations');
    expect(supportLines(0).length).toBe(2);
    expect(root.textContent).toContain("This citation already states that a parent here is this child's parent.");
  });

  it('adds a parent and a child from a person\'s row', async () => {
    await chooseFoundSource();
    typeLocators();
    await newPerson(0, 'Antonio Alagon');
    await newPerson(1, 'Eleuterio Alagon');
    await newPerson(2, 'Agustin Alagon');

    createFamily(nameRow(0), 'Child');
    expect(parentSelects()[0].value).toBe('0');
    expect(childSelect().value).toBe('-1');
    choose(childSelect(), '1');
    // The boxes stay under the row they were started from, though the line is now on the child's.
    expect(nameRow(0).contains(relationshipEditor())).toBe(true);
    pressIn(relationshipEditor(), 'Done');
    expect(relationshipEditor()).toBeNull();
    expect(supported(1)).toEqual(['Child of Antonio Alagon · new']);
    expect(supported(0)).toEqual([]);

    createFamily(nameRow(0), 'Parent');
    expect(childSelect().value).toBe('0');
    choose(parentSelects()[0], '2');
    choose(typeSelect(), 'adopted');
    pressIn(relationshipEditor(), 'Done');
    expect(supported(0)).toEqual(['Child of Agustin Alagon (adopted) · new']);
    expect(openRowMenu(supportLines(0)[0]).map((item) => item.textContent!.trim())).toEqual(['Edit', 'Remove']);

    press('Save citation');
    const post = http.expectOne('/api/citations');
    expect(post.request.body.relationships).toEqual([
      { from: 'n0', to: 'n1', relationshipType: 'birth' },
      { from: 'n2', to: 'n0', relationshipType: 'adopted' },
    ]);
    post.flush({ citationId: 'c9', sourceId: 's1' });
    await opened('c9');
  });

  it('opens the relationship that blocks a save', async () => {
    await chooseFoundSource();
    typeLocators();
    await newPerson(0, 'Eleuterio Alagon');
    await newPerson(1, 'Maria Lopez');
    createFamily(nameRow(0), 'Parent');
    pressIn(relationshipEditor(), 'Done');
    expect(relationshipEditor()).toBeNull();

    press('Save citation');
    await harness.fixture.whenStable();
    harness.detectChanges();
    expect(nameRow(0).contains(relationshipEditor())).toBe(true);
    expect(parentSelects().length).toBe(2);
    expect(relationshipEditor().textContent).toContain('Choose the child and at least one parent.');
    http.expectNone('/api/citations');
  });

  /** A tie to a parent, as the child's read gives it. */
  const parentTie = (id: string, parentId: string, name: string, relationshipType: string) => ({
    id,
    kind: 'parent_child',
    relationshipType,
    status: null,
    role: 'child',
    otherPerson: { personId: parentId, sex: 'male', untrusted: { nameAsWritten: name } },
    order: 0,
    unsourced: false,
    citations: [],
  });

  /** The child, then two parents, each linked to a person. */
  async function linkedFamily(): Promise<void> {
    await chooseFoundSource();
    typeLocators();
    for (const [index, id, name] of [[0, 'p1', 'Eleuterio Alagon'], [1, 'p2', 'Antonio Alagon'], [2, 'p3', 'Tomasa Pantillana']] as const) {
      await typeName(index, name, [personHit(id, name)]);
      pressIn(nameRow(index), 'Yes, link');
    }
  }

  async function answerRead(id: string, relationships: unknown[]): Promise<void> {
    (await pendingRequest(http, `/api/persons/${id}`)).flush(relatedRead(id, relationships));
    await harness.fixture.whenStable();
    harness.detectChanges();
  }

  const removeSupport = (index: number) => {
    openRowMenu(supportLines(index)[0])
      .find((item) => item.textContent!.trim() === 'Remove')!
      .click();
    harness.detectChanges();
  };

  it('reads a tie the tree already holds as linked', async () => {
    await linkedFamily();

    createFamily(nameRow(0), 'Parent');
    await answerRead('p1', [parentTie('r1', 'p2', 'Antonio Alagon', 'adopted')]);
    choose(parentSelects()[0], '1');
    expect(relationshipEditor().textContent).toContain('Already in the tree');
    expect(typeSelect().disabled).toBe(true);
    expect(typeSelect().value).toBe('adopted');
    choose(parentSelects()[1], '2');
    expect(relationshipEditor().textContent).not.toContain('Already in the tree');
    expect(typeSelect().disabled).toBe(false);
    pressIn(relationshipEditor(), 'Done');
    expect(supported(0)).toEqual(['Child of Antonio Alagon (adopted) · newly linked', 'Child of Tomasa Pantillana · new']);
    removeSupport(0);
    removeSupport(0);
    expect(supported(0)).toEqual([]);

    createFamily(nameRow(0), 'Parent');
    choose(parentSelects()[0], '1');
    pressIn(relationshipEditor(), 'Done');
    expect(supported(0)).toEqual(['Child of Antonio Alagon (adopted) · newly linked']);

    createFamily(nameRow(2), 'Parent');
    choose(parentSelects()[0], '1');
    pressIn(relationshipEditor(), 'Done');
    expect(supported(2)).toEqual(['Child of Antonio Alagon · new']);
    await answerRead('p3', [parentTie('r2', 'p2', 'Antonio Alagon', 'step')]);
    expect(supported(2)).toEqual(['Child of Antonio Alagon (step) · newly linked']);

    press('Save citation');
    const post = http.expectOne('/api/citations');
    expect(post.request.body.relationships).toEqual([
      { relationshipId: 'r1' },
      { relationshipId: 'r2' },
    ]);
    post.flush({ citationId: 'c9', sourceId: 's1' });
    await opened('c9');
  });

  it('leaves a line reopened or removed before its read arrives', async () => {
    await linkedFamily();
    createFamily(nameRow(0), 'Parent');
    choose(parentSelects()[0], '1');
    pressIn(relationshipEditor(), 'Done');
    openRowMenu(supportLines(0)[0])
      .find((item) => item.textContent!.trim() === 'Edit')!
      .click();
    harness.detectChanges();
    createFamily(nameRow(2), 'Parent');
    choose(parentSelects()[0], '1');
    pressIn(relationshipEditor(), 'Done');
    removeSupport(2);

    await answerRead('p1', [parentTie('r1', 'p2', 'Antonio Alagon', 'adopted')]);
    await answerRead('p3', [parentTie('r2', 'p2', 'Antonio Alagon', 'step')]);
    expect(supported(0)).toEqual(['Child of Antonio Alagon · new']);
    expect(supported(2)).toEqual([]);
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
      pressIn(nameRow(0), 'Yes, link');
      pressIn(nameRow(0), 'Link a fact or relationship');
      http.expectOne('/api/persons/p1').flush(person);
      press('Save and start the next citation');
      http.expectOne('/api/citations').flush({ citationId: 'c9', sourceId: 's1' });
      await settle();

      await typeName(0, 'Antonio Alagon', [personHit('p1', 'Antonio Alagon')]);
      pressIn(nameRow(0), 'Yes, link');
      pressIn(nameRow(0), 'Link a fact or relationship');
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
      source: { id: 's1', holdings: [], isPrivate: false, untrusted: { title: 'Libro de bautismos', notes: null } },
      isPrivate: false,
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

  /** The page's read of the issues that show on the citation, from the last `open`. */
  let issuesRead: TestRequest;

  async function open(search = '', body: CitationView = stored(), role = 'editor', beforePage?: () => void, issues: IssueView[] = []): Promise<void> {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter(routes)] });
    // What draws beside the page goes up first, since creating it later takes the page out of the document.
    beforePage?.();
    http = TestBed.inject(HttpTestingController);
    harness = await RouterTestingHarness.create();
    const navigation = harness.navigateByUrl(`/citations/c1${search}`);
    await vi.waitFor(() => http.expectOne('/api/auth/me').flush({ userId: 'u1', userName: 'owner', role }));
    (await pendingRequest(http, '/api/citations/c1')).flush(body);
    await navigation;
    await settle();
    await answerLinkedMemos(http);
    if (role === 'editor' || role === 'admin') {
      issuesRead = await answerRecordIssues(http, issues);
    }
    await settle();
    root = harness.routeNativeElement as HTMLElement;
  }

  async function settle(): Promise<void> {
    await harness.fixture.whenStable();
    harness.detectChanges();
  }

  const saveChanges = () => findButton(root, 'Save changes');

  const nameRows = () => Array.from(root.querySelectorAll<HTMLElement>('[data-name-row]'));
  const nameRow = (index: number) => nameRows()[index];

  /** Opens a name row's boxes with its Edit button. */
  function pressEdit(row: HTMLElement): void {
    press('Edit', row);
  }

  /** Opens the name row's boxes and types another name in it. */
  function rename(index: number, text: string): void {
    pressEdit(nameRow(index));
    type(`#name-${index}`, text);
  }

  const factEditor = () => root.querySelector<HTMLElement>('[data-fact-editor]')!;
  const emptyPerson = (id: string) => ({ id, sex: 'male', lifeStatus: null, version: 1, names: [], facts: [], relationships: [], externalIds: [], namedIn: [] });

  /** Starts a new fact from the row of a linked person, answering the read its panel asks for. */
  function createForLinked(row: HTMLElement, type: string): void {
    createFact(row, type);
    http.match('/api/persons/p1').forEach((request) => request.flush(emptyPerson('p1')));
    harness.detectChanges();
  }

  /** Opens the boxes of the citation's own details. */
  function editDetails(): void {
    press('Edit details');
  }

  it('loads the citation when Try again is pressed after a failure', async () => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter(routes)] });
    http = TestBed.inject(HttpTestingController);
    harness = await RouterTestingHarness.create();
    const navigation = harness.navigateByUrl('/citations/c1');
    await vi.waitFor(() => http.expectOne('/api/auth/me').flush({ userId: 'u1', userName: 'owner', role: 'editor' }));
    await navigation;
    const el = await loadOnTryAgain(harness, http, '/api/citations/c1', stored());
    expect(el.querySelector('h1')?.textContent?.trim()).toBe(stored().untrusted.locator);
  });

  it('says when the citation does not exist', async () => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter(routes)] });
    http = TestBed.inject(HttpTestingController);
    harness = await RouterTestingHarness.create();
    const navigation = harness.navigateByUrl('/citations/c1');
    await vi.waitFor(() => http.expectOne('/api/auth/me').flush({ userId: 'u1', userName: 'owner', role: 'editor' }));
    (await pendingRequest(http, '/api/citations/c1')).flush({ code: 'citation_not_found', message: 'no' }, { status: 404, statusText: 'Not Found' });
    await navigation;
    await settle();
    expect(missingRecordNotice(harness.routeNativeElement!)).toEqual({
      heading: 'No such citation',
      words: 'It may have been deleted.',
      link: ['See all citations', '/citations'],
    });
  });

  it('shows the issues of the record', async () => {
    const issue = issueView('a', { ...namingPeople(['Ana Cruz'], { type: 'citation', id: 'c1' }), kind: 'citation_about_living' });
    await open('', stored(), 'editor', undefined, [issue]);

    expectRecordIssues(issuesRead, { type: 'citation', id: 'c1' }, root.querySelector('app-issue-notice'), 'Names a living person: Ana Cruz');
  });

  it('says it was opened, and offers a pin before its other buttons', async () => {
    await open();
    expectKeptRecordPage(http, root, { type: 'citation', id: 'c1' }, stored().untrusted.locator!);
  });

  it('opens the row that blocks a save', async () => {
    await open();
    press('Add person');
    await settle();
    type('[data-name-row]:nth-child(3) [data-notes-box]', 'padrino');
    press('Done', nameRow(2));
    expect(nameRow(2).querySelector('input')).toBeNull();

    press('Save changes');
    await settle();
    expect(nameRow(2).querySelector('[data-name-box]')).not.toBeNull();
    expect(nameRow(2).textContent).toContain('Type the name, or clear this row.');
    http.expectNone((r) => r.url === '/api/citations/c1' && r.method === 'PUT');
  });

  describe('the People list', () => {
    const person = (id: string, name: string) => ({ personId: id, sex: null, untrusted: { nameAsWritten: name } });

    /** A bride written under another name, a child written in capitals, and someone linked whose name is not written. */
    function three(): CitationView {
      const base = stored();
      return {
        ...base,
        names: [
          { id: 'n1', position: 0, untrusted: { nameAsWritten: 'Mabel Venthorpe', notes: 'the bride' }, person: person('p5', 'Mabel Aldren') },
          { id: 'n2', position: 1, untrusted: { nameAsWritten: 'ELEUTERIO ALAGON', notes: 'born at dawn' }, person: person('p1', 'Eleuterio Alagon') },
          { id: 'n3', position: 2, untrusted: { nameAsWritten: null, notes: null }, person: person('p6', 'Rosa Cruz') },
        ],
      };
    }

    const list = () => root.querySelector<HTMLElement>('app-citation-people')!;

    it('lists each person with what the citation says and supports, and edits a row on request', async () => {
      await open('', three());
      expect(list().querySelector('h2')!.textContent!.replace(/\s+/g, ' ').trim()).toBe('People 3');
      expect(nameRows().length).toBe(3);
      expect(nameRow(0).querySelector('a[href="/persons/p5"]')!.textContent!.trim()).toBe('Mabel Aldren');
      expect(nameRow(0).textContent).toContain('written "Mabel Venthorpe"');
      expect(nameRow(1).querySelector('a[href="/persons/p1"]')!.textContent!.trim()).toBe('Eleuterio Alagon');
      expect(nameRow(1).textContent).not.toContain('written');
      expect(nameRow(2).querySelector('a[href="/persons/p6"]')!.textContent!.trim()).toBe('Rosa Cruz');
      expect(nameRow(2).textContent).not.toContain('written');
      expect(nameRow(0).textContent).toContain('the bride');
      expect(nameRow(1).textContent).toContain('born at dawn');
      expect(nameRow(1).querySelector('[data-support]')!.textContent).toContain('Baptism, 14 October 1917, Jandig');
      expect(list().querySelector('input')).toBeNull();
      expect(root.querySelectorAll('#link-l1').length).toBe(1);

      pressEdit(nameRow(0));
      expect(nameRow(0).querySelector<HTMLInputElement>('[data-name-box]')!.value).toBe('Mabel Venthorpe');
      expect(nameRow(0).querySelector<HTMLInputElement>('[data-notes-box]')!.value).toBe('the bride');
      expect(nameRow(0).querySelector('app-citation-person-picker')).not.toBeNull();
      expect(nameRow(0).querySelector('select')).toBeNull();
      expect(nameRow(1).querySelector('input')).toBeNull();
      press('Add role', nameRow(0));
      expect(nameRow(0).querySelector('[data-role] select')).not.toBeNull();
      type('#name-0', 'Mabel V. Aldren');
      press('Done', nameRow(0));
      expect(list().querySelector('input')).toBeNull();
      expect(list().querySelector('select')).toBeNull();

      press('Add person');
      await settle();
      expect(nameRows().length).toBe(4);
      expect(document.activeElement).toBe(nameRow(3).querySelector('[data-name-box]'));
      expect((document.activeElement as HTMLInputElement).value).toBe('');

      press('Save changes');
      const put = http.expectOne((r) => r.url === '/api/citations/c1' && r.method === 'PUT');
      expect(put.request.body.names.map((n: { nameAsWritten: string | null }) => n.nameAsWritten)).toEqual(['Mabel V. Aldren', 'ELEUTERIO ALAGON', null]);
    });

    it('opens and focuses the next row on Enter in a name box, the empty one after the last', async () => {
      await open('', three());
      const enter = async (index: number): Promise<void> => {
        nameRow(index).querySelector('[data-name-box]')!.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', cancelable: true }));
        await settle();
      };
      pressEdit(nameRow(1));
      await enter(1);
      expect(document.activeElement).toBe(nameRow(2).querySelector('[data-name-box]'));
      await enter(2);
      expect(nameRows().length).toBe(4);
      expect(document.activeElement).toBe(nameRow(3).querySelector('[data-name-box]'));
    });

    it('calls a linked person with no name an unnamed person, never by their ID', async () => {
      const base = stored();
      await open('', { ...base, names: [{ id: 'n1', position: 0, untrusted: { nameAsWritten: null, notes: null }, person: { personId: 'p9', sex: null, untrusted: { nameAsWritten: null } } }] });
      expect(nameRow(0).querySelector('a[href="/persons/p9"]')!.textContent!.trim()).toBe('Unnamed person');
      expect(nameRow(0).textContent).not.toContain('p9');
      pressEdit(nameRow(0));
      expect(findButton(nameRow(0), 'Unnamed person')).toBeDefined();
      expect(nameRow(0).textContent).not.toContain('p9');
      expect(nameRow(0).querySelector('button[aria-label="Actions for Unnamed person"]')).not.toBeNull();
    });

    it('says what other citations support and keeps what is about no one named', async () => {
      const base = stored();
      await open('', { ...base, cites: [{ ...base.cites[0], citedByCount: 2 }, ...base.cites.slice(1)] });
      expect(root.querySelector('#link-l1')!.textContent).toContain('also in 1 other citation');
      expect(root.querySelector('#link-l2')!.textContent).not.toContain('also in');
      const others = list().querySelector<HTMLElement>('[data-others]')!;
      expect(others.querySelector('h3')!.textContent!.trim()).toBe('Not about anyone named here');
      expect(others.querySelector('#link-l3')!.textContent).toContain('A deleted fact');
      expect(others.querySelector('#link-l1')).toBeNull();
      expect(nameRow(1).textContent).toContain('Link this name to a person to add what this citation supports.');
      expect(nameRow(0).textContent).not.toContain('Link this name');
    });

    it('shows a viewer the people without controls', async () => {
      await open('', three(), 'viewer');
      expect(nameRows().length).toBe(3);
      expect(nameRow(0).textContent).toContain('Mabel Aldren');
      expect(nameRow(1).querySelector('[data-support]')!.textContent).toContain('Baptism');
      expect(list().querySelector('button, input, select, textarea')).toBeNull();
    });
  });

  /** A citation with everything its details can hold: notes, a record date and one copy with a place in it and a link. */
  function detailed(): CitationView {
    const base = stored();
    return {
      ...base,
      date: { normalized: '1917-10-14', sortDate: '1917-10-14', qualifier: 'exact', calendar: 'gregorian' },
      untrusted: { ...base.untrusted, notes: 'Margin note.\nSecond line.' },
      repositories: [
        {
          id: 'h1',
          holdingId: 'hd1',
          repositoryId: 'r1',
          untrusted: { repositoryName: 'FamilySearch', locator: 'film 7, image 12', url: 'https://example.org/ark/1', holdingUrl: null },
        },
      ],
    };
  }

  /** What the details of `detailed` read as while their boxes are closed. */
  function expectDetailsAsText(): void {
    const header = root.querySelector<HTMLElement>('[data-citation-header]')!;
    expect(header.querySelector('h1')!.textContent!.trim()).toBe('f. 84, no. 461');
    expect(header.querySelector('[data-source-link]')!.getAttribute('href')).toBe('/sources/s1');
    expect(header.querySelector('[data-record-date]')!.textContent).toContain('14 October 1917');
    const copy = header.querySelector<HTMLElement>('[data-copies] li')!;
    expect(copy.querySelector('a[href="/repositories/r1"]')!.textContent).toContain('FamilySearch');
    expect(copy.textContent).toContain('film 7, image 12');
    expect(copy.querySelector('app-web-link a')!.getAttribute('href')).toBe('https://example.org/ark/1');
    expect(root.querySelector('[data-citation-notes]')!.textContent).toContain('Margin note.\nSecond line.');
    expect(root.querySelector('#citation-locator')).toBeNull();
    expect(root.querySelector('#citation-notes')).toBeNull();
  }

  it('reads as text until its details are edited', async () => {
    await open('', detailed());
    expectDetailsAsText();

    editDetails();
    expect(root.querySelector<HTMLInputElement>('#citation-locator')!.value).toBe('f. 84, no. 461');
    expect(root.querySelector<HTMLTextAreaElement>('#citation-notes')!.value).toBe('Margin note.\nSecond line.');
    expect(root.querySelector('[data-citation-notes]')).toBeNull();

    press('Done', root.querySelector('[data-detail-boxes]')!);
    expectDetailsAsText();

    editDetails();
    type('#citation-date', 'sometime');
    press('Done', root.querySelector('[data-detail-boxes]')!);
    press('Save changes');
    await settle();
    expect(root.querySelector('[data-detail-boxes]')!.textContent).toContain('Use a date like');
    http.expectNone((r) => r.url === '/api/citations/c1' && r.method === 'PUT');
  });

  /** Runs what is given and answers the elements it scrolled into view. */
  async function scrolledTo(act: () => void): Promise<unknown[]> {
    const scrolled = vi.spyOn(Element.prototype, 'scrollIntoView').mockImplementation(() => undefined);
    try {
      act();
      await settle();
      return [...scrolled.mock.contexts];
    } finally {
      scrolled.mockRestore();
    }
  }

  it('scrolls to the boxes that Edit details opens', async () => {
    await open('', detailed());
    const scrolled = await scrolledTo(() => editDetails());
    expect(scrolled).toEqual([root.querySelector('[data-detail-boxes] [data-source-box]')]);
  });

  it('scrolls to the problem that blocks a save, in the details or in a row', async () => {
    await open('', detailed());
    editDetails();
    type('#citation-date', 'sometime');
    press('Done', root.querySelector('[data-detail-boxes]')!);
    const inDetails = await scrolledTo(() => press('Save changes'));
    expect(inDetails).toEqual([root.querySelector('[data-detail-boxes] [data-date-error]')]);

    press('Discard changes');
    press('Add person');
    await settle();
    const added = nameRows().length - 1;
    type(`[data-name-row]:nth-child(${added + 1}) [data-notes-box]`, 'padrino');
    press('Done', nameRow(added));
    const inRow = await scrolledTo(() => press('Save changes'));
    expect(nameRow(added).querySelector('hlm-field-error')).not.toBeNull();
    expect(inRow).toEqual([nameRow(added).querySelector('hlm-field-error')]);
    http.expectNone((r) => r.url === '/api/citations/c1' && r.method === 'PUT');
  });

  it('shows a viewer the details as text', async () => {
    await open('', detailed(), 'viewer');
    expectDetailsAsText();
    expect(findButton(root, 'Edit details')).toBeUndefined();
  });

  it('closes the details when the changes to them are discarded', async () => {
    await open();
    editDetails();
    type('#citation-locator', 'f. 85, no. 461');
    press('Discard changes');
    expect(root.querySelector('#citation-locator')).toBeNull();
    editDetails();
    expect(root.querySelector<HTMLInputElement>('#citation-locator')!.value).toBe('f. 84, no. 461');
  });

  it('shows a viewer the citation without a way to change it', async () => {
    await open('', stored(), 'viewer');
    expect(root.querySelector('[data-detail-boxes]')).toBeNull();
    expect(findButton(root, 'Edit details')).toBeUndefined();
    expect(findButton(root, 'Save changes')).toBeUndefined();
    expect(findButton(root, 'Discard changes')).toBeUndefined();
    expect(root.querySelector('[data-citation-header] button.row-menu')).toBeNull();
    expect(findButton(root, 'Link a fact or relationship')).toBeUndefined();
    const names = root.querySelector('app-citation-people')!;
    expect(names.textContent).toContain('Eleuterio Alagon');
    expect(names.querySelector('a[href="/persons/p1"]')).not.toBeNull();
    expect(names.querySelector('app-row-menu')).toBeNull();
    expect(names.querySelector('app-citation-person-picker')).toBeNull();
    expect(findButton(names, 'Yes, link')).toBeUndefined();
    expect(names.querySelectorAll('[data-name-row]').length).toBe(2);
  });

  it('shows a Private badge when only its source is private, and none when neither is', async () => {
    const source = { id: 's1', holdings: [], isPrivate: true, untrusted: { title: 'Libro de bautismos', notes: null } };
    const badge = () => root.querySelector('[data-citation-header] [data-slot="badge"]')?.textContent?.trim() ?? null;
    await open('', stored({ source }));
    expect(badge()).toBe('Private');
    editDetails();
    expect(root.querySelector('#citation-private')!.getAttribute('aria-checked')).toBe('false');
    TestBed.resetTestingModule();
    await open();
    expect(badge()).toBeNull();
  });

  it('says whether the citation is private only when the switch was turned', async () => {
    await open('', stored({ isPrivate: true }));
    const privacy = () => root.querySelector<HTMLButtonElement>('#citation-private button[role="switch"], button#citation-private')!;
    const put = () => http.expectOne((r) => r.url === '/api/citations/c1' && r.method === 'PUT');
    editDetails();
    expect(privacy().getAttribute('aria-checked')).toBe('true');
    expect(root.querySelector('[data-detail-boxes]')!.textContent).toContain('Only viewers, editors and admins see it.');

    type('#citation-notes', 'Water damaged');
    press('Save changes');
    const kept = put();
    expect(kept.request.body.citation).not.toHaveProperty('isPrivate');
    kept.flush(null, noContent);
    (await pendingRequest(http, '/api/citations/c1')).flush(stored({ isPrivate: true }));
    await settle();

    editDetails();
    privacy().click();
    await settle();
    press('Save changes');
    const off = put();
    expect(off.request.body.citation.isPrivate).toBe(false);
    off.flush(null, noContent);
    await pendingRequest(http, '/api/citations/c1');
  });

  it('closes the details when the citation is read again after a save', async () => {
    await open();
    editDetails();
    type('#citation-locator', 'f. 85, no. 461');
    press('Save changes');
    http.expectOne((r) => r.url === '/api/citations/c1' && r.method === 'PUT').flush(null, noContent);
    (await pendingRequest(http, '/api/citations/c1')).flush(stored());
    await settle();
    expect(root.querySelector('[data-detail-boxes]')).toBeNull();
  });

  it('pins a save bar only while something is unsaved, and lets the header scroll away', async () => {
    await open();
    editDetails();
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
    editDetails();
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

  it('keeps the header free of save buttons on a stored citation, and uses the bottom save bar in both split and single-column layouts', async () => {
    await open();
    const header = root.querySelector<HTMLElement>('[data-citation-header]')!;
    expect(header.querySelector('[data-header-saves]')).toBeNull();
    expect(header.querySelector('[hlmButtonGroup]')).not.toBeNull();
    expect(root.querySelector('[data-save-bar]')).toBeNull();

    editDetails();
    type('#citation-locator', 'f. 85, no. 461');
    const bar = () => root.querySelector<HTMLElement>('[data-save-bar]')!;
    expect(header.querySelector('[data-header-saves]')).toBeNull();
    expect(bar().classList).not.toContain('lg:hidden');
    expect(findButton(bar(), 'Save changes')!.disabled).toBe(false);

    root.querySelector<HTMLButtonElement>('[data-toggle-image-pane]')!.click();
    await settle();
    expect(bar().classList).not.toContain('lg:hidden');
    expect(findButton(bar(), 'Save changes')!.disabled).toBe(false);
    // Toggling the record pane keeps the header and save bar full-width so the controls stay put under the pointer.
    expect(header.firstElementChild!.classList).not.toContain('max-w-4xl');
    expect(bar().firstElementChild!.classList).not.toContain('max-w-4xl');
  });

  it("sets a name's role and sends it with the citation", async () => {
    const witnessed = (role: string | null): CitationView => {
      const base = stored();
      return { ...base, names: base.names.map((name, index) => (index === 0 ? { ...name, role } : name)) };
    };
    const roleSelect = (index: number) => nameRow(index).querySelector<HTMLSelectElement>('[data-role] select')!;
    const choose = (select: HTMLSelectElement, value: string) => {
      select.value = value;
      select.dispatchEvent(new Event('change'));
      harness.detectChanges();
    };
    await open('', witnessed('witness'));
    expect(nameRow(0).querySelector('[data-role-text]')!.textContent).toBe('Witness');
    pressEdit(nameRow(0));
    pressEdit(nameRow(1));
    expect(Array.from(roleSelect(0).options).map((o) => [o.value, o.textContent?.trim()])).toEqual([
      ['', ''],
      ['godparent', 'Godparent'],
      ['witness', 'Witness'],
      ['officiant', 'Officiant'],
      ['other', 'Other'],
    ]);
    expect(roleSelect(0).value).toBe('witness');
    expect(roleSelect(1)).toBeNull();
    press('Add role', nameRow(1));
    expect(roleSelect(1).value).toBe('');

    choose(roleSelect(0), 'godparent');
    press('Save changes');
    const first = http.expectOne((r) => r.url === '/api/citations/c1' && r.method === 'PUT');
    expect(first.request.body.names[0].role).toBe('godparent');
    expect('role' in first.request.body.names[1]).toBe(false);
    first.flush(null, noContent);
    (await pendingRequest(http, '/api/citations/c1')).flush(witnessed('godparent'));
    await settle();
    // The citation read again shows its rows closed.
    pressEdit(nameRow(0));
    expect(roleSelect(0).value).toBe('godparent');

    choose(roleSelect(0), '');
    press('Save changes');
    const second = http.expectOne((r) => r.url === '/api/citations/c1' && r.method === 'PUT');
    expect('role' in second.request.body.names[0]).toBe(false);
    second.flush(null, noContent);
    await pendingRequest(http, '/api/citations/c1');
  });

  it('shows each name as a row with its link and moves unlinking and removing into menus', async () => {
    const linked = { personId: 'p2', sex: 'male', untrusted: { nameAsWritten: 'Antonio Alagon' } };
    await open('', {
      ...stored(),
      names: [
        { id: 'n1', position: 0, untrusted: { nameAsWritten: 'Antonio Alagon', notes: null }, person: linked },
        { id: 'n2', position: 1, untrusted: { nameAsWritten: 'Vicente Pantillana', notes: 'padrino' }, person: null },
      ],
    });
    expect(root.querySelector('app-citation-people h2')!.textContent!.replace(/\s+/g, ' ').trim()).toBe('People 2');
    expect(nameRows().length).toBe(2);
    expect(nameRow(0).querySelector('a[href="/persons/p2"]')!.textContent!.trim()).toBe('Antonio Alagon');
    expect(nameRow(1).querySelector('a')).toBeNull();

    pressEdit(nameRow(0));
    pressEdit(nameRow(1));
    expect(findButton(nameRow(0), 'Antonio Alagon')).toBeDefined();
    expect(findButton(nameRow(1), 'Link person')).toBeDefined();
    expect(findButton(nameRow(0), 'Link person')).toBeUndefined();
    expect(nameRow(1).querySelector('[data-name-box]')!.getAttribute('aria-label')).toBe('Name as written, row 2');
    expect(nameRow(1).querySelector('[data-notes-box]')!.getAttribute('aria-label')).toBe('In this citation, row 2');

    const items = openPopoverFrom(findButton(nameRow(1), 'Link person')!);
    expect(items.map((i) => i.textContent?.trim())).toEqual(['Add “Vicente Pantillana” to the tree']);
    items[0].click();
    harness.detectChanges();
    expect(findButton(nameRow(1), 'New person · Sex unknown')).toBeDefined();

    expect(nameRow(0).querySelector('button[aria-label="Actions for Antonio Alagon"]')).not.toBeNull();
    expect(openRowMenu(nameRow(0)).map((i) => i.textContent?.trim())).toEqual(['Unlink person', 'Remove from this citation']);
    for (const row of nameRows()) {
      const texts = Array.from(row.querySelectorAll('button')).map((b) => b.textContent?.trim());
      expect(texts).not.toContain('Remove');
      expect(texts).not.toContain('Change');
    }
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
    expect(findButton(toolbar, 'Add image')).toBeDefined();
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
      expect(root.querySelector('[data-section]')).toBeNull();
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
      expect(findButton(root, 'Add transcription')).toBeDefined();
      expect(root.querySelector('[data-drop-area]')).not.toBeNull();
      press('Add transcription');
      expect(pane().classList).not.toContain('hidden');
      expect(pane().querySelector('[data-drop-area]')).not.toBeNull();
      expect(root.querySelectorAll('[data-drop-area]').length).toBe(1);
      expect(findButton(root, 'Add transcription')).toBeUndefined();
      typeIn(shownBox(), 'line one\nline two');
      press('Save changes');
      const put = http.expectOne((r) => r.url === '/api/citations/c1' && r.method === 'PUT');
      expect(put.request.body.citation.transcription).toBe('line one\nline two');
    });

    it('goes back to Add transcription when the started text is discarded', async () => {
      await open('', stored({ media: [] }));
      press('Add transcription');
      typeIn(shownBox(), 'word');
      press('Discard changes');
      expect(root.querySelector('[data-image-pane]')!.classList).toContain('hidden');
      expect(findButton(root, 'Add transcription')).toBeDefined();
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
    expect(findButton(root, 'Add image')).toBeDefined();
  });

  it('puts the image and transcription buttons under the notes and the open details', async () => {
    const base = stored({ media: [] });
    await open('', { ...base, untrusted: { ...base.untrusted, notes: 'Margin note.' } });
    const follows = (selector: string) =>
      root.querySelector(selector)!.compareDocumentPosition(findButton(root, 'Add image')!) & Node.DOCUMENT_POSITION_FOLLOWING;
    expect(follows('[data-citation-notes]')).toBeTruthy();
    editDetails();
    expect(follows('[data-detail-boxes]')).toBeTruthy();
  });

  it('offers a viewer no image or transcription button', async () => {
    await open('', stored({ media: [] }), 'viewer');
    expect(findButton(root, 'Add image')).toBeUndefined();
    expect(findButton(root, 'Add transcription')).toBeUndefined();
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

    // Advance to image 2, zoom in, and open a name row before hiding the image pane.
    root.querySelector<HTMLButtonElement>('button[aria-label="Next"]')!.click();
    root.querySelector<HTMLButtonElement>('button[aria-label="Zoom in"]')!.click();
    pressEdit(nameRow(0));
    await settle();
    expect(root.textContent).toContain('2 of 2');
    expect(root.textContent).toContain('125%');
    expect(findButton(nameRow(0), 'Done')).toBeDefined();

    const toggle = () => root.querySelector<HTMLButtonElement>('[data-toggle-image-pane]')!;
    expect(toggle().textContent!.trim()).toBe('Hide images (2)');
    expect(toggle().classList).toContain('hidden');
    toggle().click();
    await settle();
    expect(imagePane().classList).toContain('hidden');
    expect(toggle().textContent!.trim()).toBe('Show images (2)');
    expect(toggle().classList).toContain('inline-flex');
    expect(toggle().classList).not.toContain('hidden');
    expect(findButton(nameRow(0), 'Done')).toBeDefined();

    toggle().click();
    await settle();
    expect(imagePane().classList).not.toContain('hidden');
    expect(root.textContent).toContain('2 of 2');
    expect(root.textContent).toContain('125%');
  });

  it('accepts an image dropped on the form even while the image pane is hidden, and leaves non-file drops alone', async () => {
    await open();
    editDetails();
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
      editDetails();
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

  it('creates the places a new fact line typed before it saves the citation, and only once', async () => {
    await open();
    editDetails();
    createForLinked(nameRow(0), 'Residence');
    type('[data-fact-editor] app-place-picker input', 'Tinago, Jandig');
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
    expect(put.request.body.facts).toEqual([{ type: 'residence', participants: [{ name: 'n0', role: 'subject' }], placeId: 'pl9' }]);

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
    expect(nameRow(0).textContent).toContain('Eleuterio Alagon');
    expect(nameRow(1).textContent).toContain('Vicente Pantillana');
    const baptism = root.querySelector<HTMLElement>('#link-l1')!;
    expect(baptism.textContent).toContain('14 October 1917');
    expect(saveChanges()).toBeUndefined();

    editDetails();
    type('#citation-locator', 'f. 85, no. 461');
    expect(saveChanges()!.disabled).toBe(false);

    press('Save changes');
    const put = http.expectOne((r) => r.url === '/api/citations/c1' && r.method === 'PUT');
    expect(put.request.method).toBe('PUT');
    const body = put.request.body;
    expect('source' in body || 'sourceId' in body).toBe(false);
    expect(body.citation.locator).toBe('f. 85, no. 461');
    expect('repositories' in body.citation).toBe(false);
    expect(body.facts).toEqual([]);
    expect(body.names.map((n: { id: string }) => n.id)).toEqual(['n1', 'n2']);
    expect(body.names[0].personId).toBe('p1');
    put.flush(null, noContent);
    const reload = await pendingRequest(http, '/api/citations/c1');
    // Until the citation is read again the form still differs from what was loaded, and a second press must not save it twice.
    harness.detectChanges();
    expect(saveChanges()!.disabled).toBe(true);
    root.querySelector('form')!.dispatchEvent(new Event('submit'));
    http.expectNone((r) => r.url === '/api/citations/c1' && r.method === 'PUT');
    reload.flush(stored({ untrusted: { ...stored().untrusted, locator: 'f. 85, no. 461' } }));
    await settle();
    expect(saveChanges()).toBeUndefined();

    editDetails();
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
    editDetails();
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
    editDetails();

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
    editDetails();
    expect(root.textContent).toContain('The source is dated 1903');

    passOverKeptRecords(http);
    http.verify();
    TestBed.resetTestingModule();
    const own = { normalized: '1917-10-14', sortDate: '1917-10-14', qualifier: 'exact', calendar: 'gregorian' };
    await open('', stored({ source: dated, date: own }));
    editDetails();
    expect(root.textContent).not.toContain('The source is dated');
    expect(root.querySelector<HTMLInputElement>('#citation-date')!.value).toBe('1917-10-14');
  });

  describe('the Source box', () => {
    const sourceBox = () => root.querySelector<HTMLInputElement>('[data-detail-boxes] input[role="combobox"]')!;
    const move = () => http.match((r) => r.url === '/api/citations/c1' && r.method === 'PUT');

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
      editDetails();
      expect(root.textContent).toContain('The source is dated 1903');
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
      editDetails();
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
      editDetails();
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
      editDetails();
      typeInSourceBox('Loon');
      http.match((r) => r.url === '/api/search');
      press('Save changes');
      expect(move().length).toBe(0);
      expect(root.textContent).toContain('Choose a source or add a new one.');
    });
  });

  it('says why beside a new line whose date cannot be read', async () => {
    await open();
    createForLinked(nameRow(0), 'Birth');
    type('[data-fact-editor] app-date-input input', '14 Octo 1917');
    press('Save changes');
    http.expectNone((r) => r.url === '/api/citations/c1' && r.method === 'PUT');
    expect(factEditor().textContent).toContain('Use a date like');
  });

  it('returns what was loaded when changes are discarded', async () => {
    await open();
    rename(1, 'Someone else');
    expect(saveChanges()!.disabled).toBe(false);
    press('Discard changes');
    expect(nameRow(1).textContent).toContain('Vicente Pantillana');
    expect(saveChanges()).toBeUndefined();
    passOverKeptRecords(http);
    http.expectNone(() => true);
  });

  it('uploads an image added to a saved citation at once and keeps unsaved edits', async () => {
    await open('?imageFailed=1', stored({ repositories: [{ id: 'h1', holdingId: 'hd1', repositoryId: 'r1', untrusted: { repositoryName: 'FamilySearch', locator: null, url: null, holdingUrl: null } }] }));
    const sentence = 'The citation was saved, but its image was not. Add it again with Add image.';
    expect(root.textContent).toContain(sentence);
    rename(1, 'Someone else');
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
    expect(root.textContent).toContain('2 of 2');
  });

  it('keeps the unsupported-file warning when a mixed drop on the form uploads the valid image', async () => {
    await open('', stored({ media: [] }));
    const valid = new File([new Uint8Array([1, 2, 3])], 'page.png', { type: 'image/png' });
    const invalid = new File(['hello'], 'notes.txt', { type: 'text/plain' });
    const form = root.querySelector('form')!;
    const drop = new Event('drop', { bubbles: true, cancelable: true });
    Object.defineProperty(drop, 'dataTransfer', { value: { files: [valid, invalid] } });
    form.dispatchEvent(drop);
    harness.detectChanges();
    expect(root.textContent).toContain('Use a JPEG, PNG or WebP image.');
    const upload = http.expectOne('/api/citations/c1/media?fileName=page.png');
    upload.flush({ id: 'm2', created: true });
    (await pendingRequest(http, '/api/citations/c1')).flush(stored());
    await settle();
    expect(root.textContent).toContain('Use a JPEG, PNG or WebP image.');
  });

  it('ignores an in-flight image upload that finishes after navigating to another citation', async () => {
    await open('', stored());
    const file = new File([new Uint8Array([1, 2, 3])], 'page.png', { type: 'image/png' });
    const area = root.querySelector<HTMLElement>('[data-drop-area]')!;
    const drop = new Event('drop', { bubbles: true, cancelable: true });
    Object.defineProperty(drop, 'dataTransfer', { value: { files: [file] } });
    area.dispatchEvent(drop);
    const upload = http.expectOne('/api/citations/c1/media?fileName=page.png');

    // Navigate to another citation before the upload completes.
    const nav = harness.navigateByUrl('/citations/c2');
    (await pendingRequest(http, '/api/citations/c2')).flush(stored({ id: 'c2', media: [] }));
    await nav;
    await settle();
    await answerLinkedMemos(http);
    await answerRecordIssues(http);
    await settle();

    // The earlier upload failing must not overwrite c2's UI or re-read c1.
    upload.flush({ message: 'Failed on c1.' }, { status: 500, statusText: 'Server Error' });
    await settle();
    expect(root.textContent).not.toContain('Failed on c1.');
    http.expectNone('/api/citations/c1');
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
    const image = { mediaId: 'm1', citationId: 'c1', citationHoldingId: 'h1', sourceId: null, holdingIds: [], contentType: 'image/png', byteSize: 3, sha256: 'x', untrusted: { name: 'Register page', originalFileName: 'page.png', notes: null } };
    await open('', stored({ repositories: [copy], media: [image] }), 'viewer');
    expect(root.querySelector('[data-image-copy-label]')!.textContent!.trim()).toBe('From FamilySearch');
    expect(root.querySelector('[data-image-bar] button.row-menu')).toBeNull();
    expect(root.querySelector('[data-image-download]')!.getAttribute('href')).toBe('/api/media/m1');
  });

  it('edits an image name and repository copy in the Image details dialog', async () => {
    const copy = (id: string, name: string) => ({
      id,
      holdingId: 'hd-' + id,
      repositoryId: 'r-' + id,
      untrusted: { repositoryName: name, locator: null, url: null, holdingUrl: null },
    });
    const image = (name: string | null, holding: string | null) => ({
      mediaId: 'm1',
      citationId: 'c1',
      citationHoldingId: holding,
      sourceId: null,
      holdingIds: [],
      contentType: 'image/png',
      byteSize: 3,
      sha256: 'x',
      untrusted: { name, originalFileName: 'page.png', notes: null },
    });
    const copies = [copy('h1', 'FamilySearch'), copy('h2', 'Parish B')];
    await open('', stored({ repositories: copies, media: [image('page.png', 'h1')] }));
    expect(root.querySelector('[data-image-copy-label]')!.textContent!.trim()).toBe('From FamilySearch');

    menuItem(root.querySelector('[data-image-bar]')!, 'Edit details')!.click();
    await dialogDrawn('app-citation-image-dialog');
    const dialog = document.body.querySelector('app-citation-image-dialog')!;
    const select = dialog.querySelector<HTMLSelectElement>('[data-image-copy] select')!;
    expect(Array.from(select.options).map((o) => o.textContent!.trim())).toEqual(['Not said', 'FamilySearch', 'Parish B']);
    expect(select.value).toBe('h1');

    typeInto('#citation-image-name', 'Register page');
    select.value = 'h2';
    select.dispatchEvent(new Event('change'));
    findButton(dialog, 'Save')!.click();

    const put = http.expectOne('/api/media/m1');
    expect(put.request.method).toBe('PUT');
    expect(put.request.body).toEqual({ name: 'Register page', citationHoldingId: 'h2' });
    put.flush(null, noContent);
    (await pendingRequest(http, '/api/citations/c1')).flush(stored({ repositories: copies, media: [image('Register page', 'h2')] }));
    await dialogGone('app-citation-image-dialog');
    await settle();
    expect(root.querySelector('[data-image-caption]')!.textContent!.trim()).toBe('Register page');
    expect(root.querySelector('[data-image-copy-label]')!.textContent!.trim()).toBe('From Parish B');
  });

  it('shows the refusal in the Image details dialog when saving fails', async () => {
    const copy = (id: string, name: string) => ({
      id,
      holdingId: 'hd-' + id,
      repositoryId: 'r-' + id,
      untrusted: { repositoryName: name, locator: null, url: null, holdingUrl: null },
    });
    const image = { mediaId: 'm1', citationId: 'c1', citationHoldingId: 'h1', sourceId: null, holdingIds: [], contentType: 'image/png', byteSize: 3, sha256: 'x', untrusted: { name: 'page.png', originalFileName: 'page.png', notes: null } };
    const copies = [copy('h1', 'FamilySearch'), copy('h2', 'Parish B')];
    await open('', stored({ repositories: copies, media: [image] }));

    root.querySelector<HTMLButtonElement>('[data-image-caption]')!.click();
    await dialogDrawn('app-citation-image-dialog');
    const dialog = document.body.querySelector('app-citation-image-dialog')!;
    const select = dialog.querySelector<HTMLSelectElement>('[data-image-copy] select')!;
    select.value = 'h2';
    select.dispatchEvent(new Event('change'));
    findButton(dialog, 'Save')!.click();
    await settle();

    http
      .expectOne('/api/media/m1')
      .flush({ code: 'record_not_found', message: 'No such copy.' }, { status: 404, statusText: 'Not Found' });
    await settle();
    expect(dialog.querySelector('[role="alert"]')!.textContent).toContain('No such copy.');
  });

  it('removes a stored citation image after confirmation, and shows a refusal when it is in use', async () => {
    const image = { mediaId: 'm1', citationId: 'c1', citationHoldingId: null, sourceId: null, holdingIds: [], contentType: 'image/png', byteSize: 3, sha256: 'x', untrusted: { name: 'Register page', originalFileName: 'page.png', notes: null } };
    await open('', stored({ media: [image] }), 'editor', hostConfirmations);

    // First attempt refused (e.g. used as a person's photo).
    menuItem(root.querySelector('[data-image-bar]')!, 'Remove image')!.click();
    await dialogDrawn(confirmDialog);
    expect(document.body.querySelector(confirmDialog)!.textContent).toContain('Remove Register page from this citation?');
    findButton(document.body.querySelector(confirmDialog)!, 'Remove')!.click();
    const failedDel = await pendingRequest(http, '/api/media/m1');
    expect(failedDel.request.method).toBe('DELETE');
    failedDel.flush({ code: 'media_in_use', message: 'A person uses it as a photo.' }, { status: 400, statusText: 'Bad Request' });
    await settle();
    expect(root.textContent).toContain('A person uses it as a photo.');

    // Second attempt succeeds and reloads the citation's media.
    menuItem(root.querySelector('[data-image-bar]')!, 'Remove image')!.click();
    await dialogDrawn(confirmDialog);
    findButton(document.body.querySelector(confirmDialog)!, 'Remove')!.click();
    (await pendingRequest(http, '/api/media/m1')).flush(null, noContent);
    (await pendingRequest(http, '/api/citations/c1')).flush(stored({ media: [] }));
    await settle();
    expect(root.querySelector('[data-image-pane]')!.classList).toContain('hidden');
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

    editDetails();
    const row = root.querySelector<HTMLElement>('[data-repository-row]')!;
    findButton(row, 'Remove')!.click();
    harness.detectChanges();
    expect(root.querySelectorAll('[data-repository-row]').length).toBe(0);

    // Until the save, the image still names its copy in the bar, and a drop still uploads with no copy.
    expect(root.querySelector('[data-image-copy-label]')!.textContent!.trim()).toBe('From FamilySearch');
    expect(root.textContent).not.toContain('Add a repository to attach an image');
    dropped();
    http.expectOne('/api/citations/c1/media?fileName=page.png');
  });

  it('shows what a stored fact holds, and a cite of a deleted fact among what is about no one named', async () => {
    await open();
    expect(root.querySelector('#link-l2')!.textContent!.trim()).toBe('Occupation, carpenter');
    const deleted = root.querySelector<HTMLElement>('[data-others] #link-l3')!;
    expect(deleted.textContent!.trim()).toBe('A deleted fact');
    // A stored fact has no boxes here; its line opens its dialog, which a deleted one has none to open.
    expect(factEditor()).toBeNull();
    expect(root.querySelector('[data-support] input')).toBeNull();
    expect(root.querySelector('#link-l2 button')).not.toBeNull();
    expect(Array.from(deleted.querySelectorAll('button'))).toEqual([deleted.querySelector('button.row-menu')]);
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

  it('lists each stored fact on the rows of the people it is about', async () => {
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
    const lines = (index: number) => Array.from(nameRow(index).querySelectorAll('[data-support]')).map((line) => line.textContent!.trim());
    expect(lines(0)).toEqual(['Marriage with Aleja Ramasola', 'Birth']);
    expect(lines(1)).toEqual(['Marriage with Antonio Alagon', 'Residence']);
    expect(root.querySelectorAll('#link-l1').length).toBe(1);
  });

  it('opens a new fact and a new relationship under their row, with the cursor in their first field', async () => {
    const body = related();
    const vicente = person('p5', 'Vicente Pantillana');
    const names = body.names.map((name) => (name.id === 'n2' ? { ...name, person: vicente } : name));
    await open('', { ...body, names, cites: [...stored().cites.slice(0, 2), ...body.cites.slice(1, 3)] });
    const scrolled = vi.fn();
    const before = Element.prototype.scrollIntoView;
    Element.prototype.scrollIntoView = scrolled;
    try {
      expect(factEditor()).toBeNull();

      createForLinked(nameRow(0), 'Baptism');
      await settle();
      expect(nameRow(0).contains(factEditor())).toBe(true);
      expect(factEditor().contains(document.activeElement)).toBe(true);
      expect(scrolled.mock.contexts).toContain(factEditor());

      createForLinked(nameRow(0), 'Birth');
      await settle();
      expect(root.querySelectorAll('[data-fact-editor]').length).toBe(1);
      expect(factEditor().querySelector('.font-medium')!.textContent!.trim()).toBe('Birth');
      expect(factEditor().contains(document.activeElement)).toBe(true);

      createFamily(nameRow(0), 'Parent');
      await settle();
      const added = root.querySelector<HTMLElement>('[data-relationship-editor]')!;
      expect(factEditor()).toBeNull();
      expect(nameRow(0).contains(added)).toBe(true);
      expect(document.activeElement).toBe(added.querySelector('[data-child] select'));
      expect(scrolled.mock.contexts).toContain(added);

      // The line is filled in under its row, and the page still sends the facts in the order they were added.
      const parent = added.querySelector<HTMLSelectElement>('[data-parent] select')!;
      parent.value = '1';
      parent.dispatchEvent(new Event('change'));
      harness.detectChanges();
      press('Save changes');
      const sent = http.expectOne((r) => r.url === '/api/citations/c1' && r.method === 'PUT').request.body;
      expect(sent.facts.map((fact: { type: string }) => fact.type)).toEqual(['baptism', 'birth']);
      expect(sent.relationships.length).toBe(1);
    } finally {
      Element.prototype.scrollIntoView = before;
    }
  });

  it('says on a row whose child or parent each stored relationship makes them', async () => {
    await open('', related());
    const lines = (within: Element) => Array.from(within.querySelectorAll('[data-support]')).map((line) => line.textContent!.trim());
    expect(lines(nameRow(0))).toEqual(['Baptism, 14 October 1917, Jandig', 'Child of Antonio Alagon', 'Child of Tomasa Pantillana']);
    expect(lines(root.querySelector('[data-others]')!).map((text) => text.replace(/\s+/g, ' '))).toEqual(['Antonio Alagon, child of Agustin Alagon (adopted) · also in 1 other citation']);
    for (const link of ['l4', 'l5', 'l6']) {
      expect(root.querySelectorAll(`#link-${link}`).length).toBe(1);
    }
    expect(root.querySelector('[data-relationship-editor]')).toBeNull();
  });

  const link = (citationLinkId: string, citationId = 'c1') => ({ citationLinkId, citationId, sourceId: 's1', personIds: ['p1', 'p2'], untrusted: { sourceTitle: 'Libro de bautismos' } });

  /** A person as their read gives them, with the facts and relationships given. */
  const read = (id: string, name: string, facts: unknown[] = [], relationships: unknown[] = []) => ({
    id,
    sex: 'male',
    lifeStatus: null,
    version: 1,
    names: [{ untrusted: { nameAsWritten: name } }],
    facts,
    relationships,
    externalIds: [],
    namedIn: [],
  });

  /** The citation's baptism as its person's read gives it, with the notes the citation's read lacks. */
  const baptismRead = (notes: string) => ({
    id: 'f1',
    type: 'baptism',
    kind: 'event',
    untrusted: { value: null, notes },
    participants: [{ personId: 'p1', sex: 'male', role: 'child', untrusted: { roleAsWritten: null, nameAsWritten: 'Eleuterio Alagon' } }],
    date: { normalized: '1917-10-14', sortDate: '1917-10-14', qualifier: 'exact', calendar: 'gregorian' },
    place: { id: 'pl1', untrusted: { name: 'Jandig' } },
    order: 0,
    unsourced: false,
    citations: [link('l1')],
  });

  /** The stored citation with its baptism on the date given. */
  function baptised(date: string): CitationView {
    const body = stored();
    const baptism = body.cites[0];
    return { ...body, cites: [{ ...baptism, fact: { ...baptism.fact!, date: { ...baptism.fact!.date!, normalized: date, sortDate: date } } }, ...body.cites.slice(1)] };
  }

  /** Clicks the supported line with this citation link and answers the read of its person. */
  async function openLine(linkId: string, personRead: ReturnType<typeof read>): Promise<void> {
    root.querySelector<HTMLButtonElement>(`#link-${linkId} button`)!.click();
    harness.detectChanges();
    (await pendingRequest(http, `/api/persons/${personRead.id}`)).flush(personRead);
  }

  const inDialog = <T extends Element>(selector: string) => document.body.querySelector<T>(selector)!;

  async function saveDialog(dialog: string): Promise<void> {
    inDialog<HTMLButtonElement>(`${dialog} button[type="submit"]`).click();
    TestBed.tick();
  }

  describe('a supported line', () => {
    afterEach(() => {
      document.body.querySelectorAll('.cdk-overlay-container').forEach((c) => (c.innerHTML = ''));
      window.localStorage.clear();
    });

    it('edits a supported fact in its own dialog and keeps what is unsaved on the page', async () => {
      await open();
      rename(1, 'Vicente P. Pantillana');
      await openLine('l1', read('p1', 'Eleuterio Alagon', [baptismRead('at the parish')]));
      await dialogDrawn('app-fact-dialog');
      expect(inDialog<HTMLTextAreaElement>('#fact-notes').value).toBe('at the parish');
      await saveDialog('app-fact-dialog');
      const write = http.expectOne('/api/facts/f1');
      expect(write.request.method).toBe('PUT');
      write.flush(null, noContent);
      (await pendingRequest(http, '/api/citations/c1')).flush(baptised('1917-10-20'));
      await settle();
      expect(root.querySelector('#link-l1')!.textContent).toContain('Baptism, 20 October 1917, Jandig');
      expect(root.querySelector<HTMLInputElement>('#name-1')!.value).toBe('Vicente P. Pantillana');

      press('Save changes');
      const body = http.expectOne((r) => r.url === '/api/citations/c1' && r.method === 'PUT').request.body;
      expect(body.names[1].nameAsWritten).toBe('Vicente P. Pantillana');
      expect(body.facts).toEqual([]);
      expect(body.remove).toBeUndefined();
    });

    it('sends no stored fact from a restored draft', async () => {
      const kept = formFromCitation(baptised('1917-10-01'));
      kept.names[1] = { ...kept.names[1], nameAsWritten: 'Vicente P. Pantillana' };
      window.localStorage.setItem('kapwa.citationDraft.c1', JSON.stringify({ savedAt: 1, form: kept }));
      await open('', baptised('1917-10-14'));
      press('Restore');
      expect(root.querySelector('#link-l1')!.textContent).toContain('Baptism, 14 October 1917, Jandig');
      press('Save changes');
      const body = http.expectOne((r) => r.url === '/api/citations/c1' && r.method === 'PUT').request.body;
      expect(body.names[1].nameAsWritten).toBe('Vicente P. Pantillana');
      expect(body.facts).toEqual([]);
    });

    /** The tie from Antonio to Eleuterio as Eleuterio's read gives it. */
    const tieRead = (notes: string, status: string | null = null) => ({
      id: 'r1',
      relationshipType: 'birth',
      status,
      role: 'child',
      otherPerson: { personId: 'p2', sex: 'male', untrusted: { nameAsWritten: 'Antonio Alagon' } },
      coParents: [],
      untrusted: { notes },
      order: 0,
      unsourced: false,
      citations: [link('l4'), link('l7', 'c2')],
    });

    /** The stored citation with that tie, and the status given. */
    function tied(status: string | null = null, notes: string | null = null): CitationView {
      const body = related(['birth', 'birth', 'adopted'], [2, 1, 1], notes);
      return { ...body, cites: body.cites.map((c) => (c.citationLinkId === 'l4' ? { ...c, relationship: { ...c.relationship!, status } } : c)) };
    }

    const openTie = (notes: string) => openLine('l4', read('p1', 'Eleuterio Alagon', [], [tieRead(notes)]));

    it('edits a supported relationship in its own dialog, with the notes the tree holds now', async () => {
      const kept = formFromCitation(tied(null, 'older'));
      kept.names[1] = { ...kept.names[1], nameAsWritten: 'Vicente P. Pantillana' };
      window.localStorage.setItem('kapwa.citationDraft.c1', JSON.stringify({ savedAt: 1, form: kept }));
      await open('', tied(null, 'current'));
      press('Restore');
      await openTie('current');
      await dialogDrawn('app-relationship-dialog');
      expect(inDialog('app-relationship-dialog').textContent).toContain('2 citations support it, and changes show under each of them.');
      expect(inDialog<HTMLTextAreaElement>('#relationship-notes').value).toBe('current');
      const status = inDialog<HTMLSelectElement>('#relationship-status');
      status.value = 'challenged';
      status.dispatchEvent(new Event('change'));
      TestBed.tick();
      await saveDialog('app-relationship-dialog');
      const write = http.expectOne('/api/relationships/r1');
      expect(write.request.body).toMatchObject({ relationshipType: 'birth', status: 'challenged', notes: 'current' });
      write.flush(null, noContent);
      (await pendingRequest(http, '/api/citations/c1')).flush(tied('challenged', 'current'));
      await settle();
      expect(root.querySelector('#link-l4')!.textContent).toContain('Child of Antonio Alagon, challenged');
      expect(nameRow(1).textContent).toContain('Vicente P. Pantillana');
      expect(saveChanges()!.disabled).toBe(false);
    });

    it('takes the citation as it is now stored when nothing on the page is unsaved', async () => {
      await open();
      await openLine('l1', read('p1', 'Eleuterio Alagon', [baptismRead('')]));
      await dialogDrawn('app-fact-dialog');
      await saveDialog('app-fact-dialog');
      http.expectOne('/api/facts/f1').flush(null, noContent);
      const body = baptised('1917-10-20');
      const added = { id: 'n3', position: 2, untrusted: { nameAsWritten: 'Rosa Cruz', notes: null }, person: null };
      (await pendingRequest(http, '/api/citations/c1')).flush({ ...body, names: [...body.names, added] });
      await settle();
      expect(nameRows().length).toBe(3);
      expect(nameRow(2).textContent).toContain('Rosa Cruz');
      expect(saveChanges()).toBeUndefined();
    });

    it('keeps what a save stored when a read started before it answers last', async () => {
      await open();
      await openLine('l1', read('p1', 'Eleuterio Alagon', [baptismRead('')]));
      await dialogDrawn('app-fact-dialog');
      await saveDialog('app-fact-dialog');
      http.expectOne('/api/facts/f1').flush(null, noContent);
      const early = await pendingRequest(http, '/api/citations/c1');

      rename(1, 'Vicente P. Pantillana');
      press('Save changes');
      http.expectOne((r) => r.url === '/api/citations/c1' && r.method === 'PUT').flush(null, noContent);
      const saved = baptised('1917-10-20');
      saved.names = saved.names.map((name) => (name.id === 'n2' ? { ...name, untrusted: { ...name.untrusted, nameAsWritten: 'Vicente P. Pantillana' } } : name));
      (await pendingRequest(http, '/api/citations/c1')).flush(saved);
      await settle();
      early.flush(stored());
      await settle();
      expect(root.querySelector('#link-l1')!.textContent).toContain('Baptism, 20 October 1917, Jandig');
      expect(nameRow(1).textContent).toContain('Vicente P. Pantillana');
      expect(saveChanges()).toBeUndefined();
    });

    it('says when what was clicked is no longer in the tree, and reads the citation again', async () => {
      await open();
      const shown = vi.spyOn(TestBed.inject(Toasts), 'error').mockImplementation(() => undefined);
      await openLine('l1', read('p1', 'Eleuterio Alagon'));
      expect(shown).toHaveBeenCalledWith('That fact is no longer in the tree');
      (await pendingRequest(http, '/api/citations/c1')).flush({ ...stored(), cites: stored().cites.slice(1) });
      await settle();
      expect(root.querySelector('#link-l1')).toBeNull();
      expect(document.body.querySelector('app-fact-dialog')).toBeNull();
    });

    it('says when the person of a clicked line could not be read, and opens no dialog', async () => {
      await open();
      const shown = vi.spyOn(TestBed.inject(Toasts), 'error').mockImplementation(() => undefined);
      root.querySelector<HTMLButtonElement>('#link-l1 button')!.click();
      (await pendingRequest(http, '/api/persons/p1')).flush({ code: 'error', message: 'No.' }, { status: 500, statusText: 'Server Error' });
      expect(shown).toHaveBeenCalledWith('Could not open the fact', 'No.');
      http.expectNone('/api/citations/c1');
      expect(document.body.querySelector('app-fact-dialog')).toBeNull();
    });
  });

  describe('linking what the tree holds', () => {
    afterEach(() => {
      document.body.querySelectorAll('.cdk-overlay-container').forEach((c) => (c.innerHTML = ''));
      window.localStorage.clear();
    });

    const linkName = 'Link a fact or relationship';

    /** A husband and a child, both linked. */
    function household(): CitationView {
      const base = stored();
      const rosa = { personId: 'p6', sex: 'female', untrusted: { nameAsWritten: 'Rosa Cruz' } };
      return {
        ...base,
        names: [base.names[0], { id: 'n2', position: 1, untrusted: { nameAsWritten: 'Rosa Cruz', notes: null }, person: rosa }],
        cites: [base.cites[0]],
      };
    }

    const marriage = (date: string) => ({
      id: 'f9',
      type: 'marriage',
      kind: 'event',
      untrusted: { value: null, notes: null },
      participants: [
        { personId: 'p1', sex: 'male', role: 'spouse', untrusted: { roleAsWritten: null, nameAsWritten: 'Eleuterio Alagon' } },
        { personId: 'p7', sex: 'female', role: 'spouse', untrusted: { roleAsWritten: null, nameAsWritten: 'Mabel Aldren' } },
      ],
      date: { normalized: date, sortDate: date, qualifier: 'exact', calendar: 'gregorian' },
      place: null,
      order: 1,
      unsourced: true,
      citations: [],
    });

    const tie = (id: string, role: string, otherId: string, otherName: string, status: string | null = null) => ({
      id,
      relationshipType: 'birth',
      status,
      role,
      otherPerson: { personId: otherId, sex: 'male', untrusted: { nameAsWritten: otherName } },
      coParents: [],
      untrusted: { notes: null },
      order: 0,
      unsourced: true,
      citations: [],
    });

    /** The husband as his read gives him: the cited baptism, a marriage, a tie to the child and one to a father. */
    const husband = (facts: unknown[] = [baptismRead(''), marriage('1940')]) =>
      read('p1', 'Eleuterio Alagon', facts, [tie('r8', 'parent', 'p6', 'Rosa Cruz', 'challenged'), tie('r9', 'child', 'p2', 'Antonio Alagon')]);

    const panel = () => root.querySelector<HTMLElement>('[data-link-panel]')!;
    const offered = () => Array.from(panel().querySelectorAll<HTMLElement>('[data-linkable]'));
    const offer = (text: string) => offered().find((item) => item.textContent!.includes(text))!;
    const supportTexts = (index: number) => Array.from(nameRow(index).querySelectorAll('[data-support]')).map((line) => line.textContent!.replace(/\s+/g, ' ').trim());
    const lineButton = (index: number, start: string) =>
      Array.from(nameRow(index).querySelectorAll<HTMLButtonElement>('[data-support] button')).find((button) => button.textContent!.trim().startsWith(start));

    async function openPanel(index: number, personRead?: ReturnType<typeof read>): Promise<void> {
      press(linkName, nameRow(index));
      if (personRead) {
        (await pendingRequest(http, `/api/persons/${personRead.id}`)).flush(personRead);
        await settle();
      }
    }

    function unlinkPerson(index: number): void {
      menuItem(nameRow(index), 'Unlink person')!.click();
      harness.detectChanges();
    }

    function linkOffer(text: string): void {
      press('Link', offer(text));
    }

    const putBody = () => {
      press('Save changes');
      return http.expectOne((r) => r.url === '/api/citations/c1' && r.method === 'PUT').request.body;
    };

    it('links what the tree already holds for a person', async () => {
      await open('', household());
      await openPanel(0, husband());
      expect(panel().textContent).toContain('Already in the tree for Eleuterio Alagon');
      expect(panel().textContent).not.toContain('Baptism');
      expect(offered().length).toBe(3);
      expect(findButton(offer('Marriage'), 'Link')).toBeDefined();
      expect(findButton(offer('Rosa Cruz'), 'Link')).toBeDefined();
      expect(offer('Antonio Alagon').textContent).toContain('Add Antonio Alagon to this citation to link it.');
      expect(findButton(offer('Antonio Alagon'), 'Link')).toBeUndefined();

      linkOffer('Marriage');
      expect(root.querySelector('[data-link-panel]')).toBeNull();
      await openPanel(0);
      expect(offered().length).toBe(2);
      linkOffer('Rosa Cruz');
      expect(supportTexts(0)).toContain('Marriage with Mabel Aldren, 1940 · newly linked');
      expect(supportTexts(1)).toEqual(['Child of Eleuterio Alagon, challenged · newly linked']);
      passOverKeptRecords(http);
      http.expectNone(() => true);

      const body = putBody();
      expect(body.facts).toEqual([{ factId: 'f9' }]);
      expect(body.relationships).toEqual([{ relationshipId: 'r8' }]);
    });

    /** Eleuterio, whose tie to Rosa Cruz the tree holds twice. */
    const tiedTwice = () =>
      read('p1', 'Eleuterio Alagon', [baptismRead('')], [tie('r8', 'parent', 'p6', 'Rosa Cruz', 'challenged'), { ...tie('r10', 'parent', 'p6', 'Rosa Cruz'), relationshipType: 'adopted' }]);

    it('links the one chosen of two relationships between the same parent and child, by its ID', async () => {
      await open('', household());
      await openPanel(0, tiedTwice());
      linkOffer('(adopted)');
      expect(putBody().relationships).toEqual([{ relationshipId: 'r10' }]);
    });

    it('saves both of two relationships between the same parent and child', async () => {
      await open('', household());
      await openPanel(0, tiedTwice());
      linkOffer('(adopted)');
      await openPanel(0);
      linkOffer('challenged');
      expect(putBody().relationships).toEqual([{ relationshipId: 'r10' }, { relationshipId: 'r8' }]);
    });

    it('keeps a newly linked fact and relationship true to the tree', async () => {
      await open('', household(), 'editor', hostConfirmations);
      await openPanel(0, husband());
      linkOffer('Marriage');
      await openPanel(0);
      linkOffer('Rosa Cruz');

      lineButton(0, 'Marriage')!.click();
      harness.detectChanges();
      (await pendingRequest(http, '/api/persons/p1')).flush(husband());
      await dialogDrawn('app-fact-dialog');
      await saveDialog('app-fact-dialog');
      http.expectOne('/api/facts/f9').flush(null, noContent);
      (await pendingRequest(http, '/api/citations/c1')).flush(household());
      (await pendingRequest(http, '/api/persons/p1')).flush(husband([baptismRead(''), marriage('1941')]));
      await settle();
      expect(supportTexts(0)).toContain('Marriage with Mabel Aldren, 1941 · newly linked');

      lineButton(0, 'Marriage')!.click();
      harness.detectChanges();
      (await pendingRequest(http, '/api/persons/p1')).flush(husband([baptismRead(''), marriage('1941')]));
      await dialogDrawn('app-fact-dialog');
      findButton(document.body.querySelector('app-fact-dialog')!, 'Delete fact')!.click();
      await dialogDrawn(confirmDialog);
      findButton(document.body.querySelector(confirmDialog)!, 'Delete')!.click();
      TestBed.tick();
      (await pendingRequest(http, '/api/facts/f9')).flush(null, noContent);
      (await pendingRequest(http, '/api/citations/c1')).flush(household());
      (await pendingRequest(http, '/api/persons/p1')).flush(husband([baptismRead('')]));
      await settle();
      expect(lineButton(0, 'Marriage')).toBeUndefined();

      unlinkPerson(1);
      expect(supportTexts(1)).toEqual([]);
      const body = putBody();
      expect(body.facts).toEqual([]);
      expect(body.relationships).toEqual([]);
    });

    it('says when what the tree holds could not be loaded', async () => {
      await open('', household());
      await openPanel(0);
      expect(panel().textContent).toContain('Loading…');
      (await pendingRequest(http, '/api/persons/p1')).flush({ code: 'error', message: 'No.' }, { status: 500, statusText: 'Server Error' });
      await settle();
      expect(panel().textContent).toContain('Could not load what the tree holds.');
      expect(panel().textContent).not.toContain('Everything in the tree');
      expect(findButton(panel(), 'Create a new one')).toBeDefined();

      press('Try again', panel());
      (await pendingRequest(http, '/api/persons/p1')).flush(read('p1', 'Eleuterio Alagon', [baptismRead('')]));
      await settle();
      expect(panel().textContent).toContain('Everything in the tree for Eleuterio Alagon is linked here');
    });

    it('removes an unsaved line from its menu, and offers no panel on a row linked to no one', async () => {
      await open('', household());
      await openPanel(0, husband());
      linkOffer('Marriage');
      const line = () => Array.from(nameRow(0).querySelectorAll<HTMLElement>('[data-support]')).find((l) => l.textContent!.includes('Marriage'));
      const items = openRowMenu(line()!);
      expect(items.map((item) => item.textContent!.trim())).toEqual(['Remove']);
      items[0].click();
      harness.detectChanges();
      expect(line()).toBeUndefined();
      expect(saveChanges()).toBeUndefined();
      await openPanel(0);
      expect(offered().length).toBe(3);

      unlinkPerson(0);
      expect(root.querySelector('[data-link-panel]')).toBeNull();
      expect(findButton(nameRow(0), linkName)).toBeUndefined();
    });
  });

  describe('deleting the citation', () => {
    afterEach(() => {
      document.body.querySelectorAll('.cdk-overlay-container').forEach((c) => (c.innerHTML = ''));
    });

    const dialog = () => document.body.querySelector<HTMLElement>('app-delete-citation-dialog')!;
    const listOpened = async () => {
      await vi.waitFor(() => expect(TestBed.inject(Router).url).toBe('/citations'));
    };
    const deleteRequest = (factsAndRelationships: string) =>
      http.expectOne((r) => r.url === '/api/citations/c1' && r.method === 'DELETE' && r.params.get('factsAndRelationships') === factsAndRelationships);

    it('deleting a citation asks what to do with what only it supports', async () => {
      await open('', related());
      editDetails();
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
    const removeName = (index: number) => {
      menuItem(nameRow(index), 'Remove from this citation')!.click();
      harness.detectChanges();
    };

    it('waits for the save and can be brought back', async () => {
      await open('', related());
      removeName(1);
      expect(marked(nameRow(1))).toBe(true);
      expect(root.querySelector('app-citation-people h2')!.textContent!.replace(/\s+/g, ' ').trim()).toBe('People 1');
      passOverKeptRecords(http);
      http.expectNone(() => true);

      press('Undo', nameRow(1));
      expect(marked(nameRow(1))).toBe(false);
      expect(saveChanges()).toBeUndefined();
    });

    it('sends a removed name by its ID and leaves it out of the names', async () => {
      await open('', related());
      removeName(1);
      press('Save changes');
      const body = http.expectOne((r) => r.url === '/api/citations/c1' && r.method === 'PUT').request.body;
      expect(body.remove).toEqual({ nameIds: ['n2'] });
      expect(body.names.map((n: { id: string }) => n.id)).toEqual(['n1']);
    });

    const unlink = (linkId: string) => {
      menuItem(root.querySelector(`#link-${linkId}`)!, 'Unlink from this citation')!.click();
      harness.detectChanges();
    };
    const lineText = (linkId: string) => compact(root.querySelector(`#link-${linkId}`)!);

    it('unlinks a fact on save and leaves it in the tree', async () => {
      const body = related();
      await open('', { ...body, cites: [body.cites[0], body.cites[3], stored().cites[2]] });

      unlink('l1');
      unlink('l6');
      unlink('l3');
      expect(lineText('l1')).toContain('Baptism, 14 October 1917, Jandig: unlinked, still in the tree with no citation');
      expect(lineText('l6')).toContain('child of Agustin Alagon (adopted): unlinked, still in the tree');
      expect(lineText('l6')).not.toContain('with no citation');
      expect(lineText('l3')).toContain('A deleted fact: unlinked');
      expect(lineText('l3')).not.toContain('still in the tree');
      expect(root.querySelector('#link-l1 button.row-menu')).toBeNull();
      expect(findButton(root.querySelector('#link-l1')!, 'Baptism, 14 October 1917, Jandig')).toBeUndefined();
      expect(document.body.querySelector('[role="alertdialog"], [role="dialog"]')).toBeNull();
      passOverKeptRecords(http);
      http.expectNone(() => true);

      press('Undo', root.querySelector('#link-l3')!);
      press('Undo', root.querySelector('#link-l6')!);
      expect(lineText('l6')).not.toContain('unlinked');
      expect(root.querySelector('#link-l6 button.row-menu')).not.toBeNull();

      press('Save changes');
      const put = http.expectOne((r) => r.url === '/api/citations/c1' && r.method === 'PUT').request.body;
      expect(put.remove).toEqual({ citationLinkIds: ['l1'] });
      expect(put.facts).toEqual([]);
    });

    it('does not say a fact has no citation while another line here cites it', async () => {
      const body = stored();
      const twice = { ...body.cites[0], citationLinkId: 'l9', position: 5 };
      await open('', { ...body, cites: [...body.cites, twice] });
      unlink('l1');
      expect(lineText('l1')).toContain('unlinked, still in the tree');
      expect(lineText('l1')).not.toContain('with no citation');
      press('Save changes');
      expect(http.expectOne((r) => r.url === '/api/citations/c1' && r.method === 'PUT').request.body.remove).toEqual({ citationLinkIds: ['l1'] });
    });

    it('keeps the Unlink of a removed name\'s lines, and Discard changes puts an unlink back', async () => {
      await open();
      removeName(0);
      unlink('l1');
      expect(lineText('l1')).toContain('unlinked, still in the tree with no citation');
      press('Discard changes');
      expect(lineText('l1')).not.toContain('unlinked');
      expect(saveChanges()).toBeUndefined();
    });

    it('does not save while a new line still uses a removed name', async () => {
      await open('', related());
      pressEdit(nameRow(1));
      addToTree(nameRow(1));
      createFact(nameRow(1), 'Residence');
      removeName(1);
      press('Save changes');
      http.expectNone((r) => r.url === '/api/citations/c1' && r.method === 'PUT');
      expect(root.textContent).toContain('A fact or relationship not saved yet still uses this name.');
    });
  });
});

describe('CitationPage draft', () => {
  function stored(id: string): CitationView {
    return {
      id,
      version: 1,
      source: { id: 's1', holdings: [], isPrivate: false, untrusted: { title: 'Libro de bautismos', notes: null } },
      isPrivate: false,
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

  /** Opens the first name row of a stored citation and types another name in it. */
  function rename(text: string): void {
    press('Edit', root.querySelector<HTMLElement>('[data-name-row]')!);
    type('#name-0', text);
  }

  const shownName = () => root.querySelector<HTMLElement>('[data-name-row]')!.textContent;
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
    rename('Typed on a');
    await afterDebounce();

    await go('/citations/b', stored('b'));
    expect(noticeShown()).toBe(false);
    expect(root.textContent).not.toContain('Typed on a');
    expect(shownName()).toContain('Name of b');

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
    rename('Typed on a');
    await go('/citations/b', stored('b'));
    expect(noticeShown()).toBe(false);

    await go('/citations/a', stored('a'));
    expect(noticeShown()).toBe(true);
    press('Restore');
    expect(shownName()).toContain('Typed on a');
  });

  it('restores a draft without making public a citation made private since, and keeps a switch the draft turned', async () => {
    const isOn = () => {
      if (!root.querySelector('[data-detail-boxes]')) {
        press('Edit details');
      }
      return root.querySelector('#citation-private')!.getAttribute('aria-checked') === 'true';
    };
    await go('/citations/a', stored('a'));
    rename('Typed on a');
    await go('/citations/b', stored('b'));
    await go('/citations/a', { ...stored('a'), isPrivate: true });
    press('Restore');
    expect(shownName()).toContain('Typed on a');
    expect(isOn()).toBe(true);

    root.querySelector<HTMLElement>('#citation-private')!.click();
    harness.detectChanges();
    await go('/citations/b', stored('b'));
    await go('/citations/a', { ...stored('a'), isPrivate: true });
    expect(isOn()).toBe(true);
    press('Restore');
    expect(isOn()).toBe(false);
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

  it('opens repositories and notes for a restored draft that holds notes', async () => {
    const disclosed = () => findButton(root, 'Repositories and notes')!.getAttribute('aria-expanded');
    await go('/');
    http.match(() => true);
    const kept = { ...emptyForm(), locator: { ...emptyForm().locator, notes: 'Margin note.' } };
    window.localStorage.setItem('kapwa.citationDraft.new', JSON.stringify({ savedAt: 1, form: kept }));
    await go('/citations/new');
    expect(disclosed()).toBe('false');
    press('Restore');
    expect(disclosed()).toBe('true');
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
    await vi.waitFor(() => expect(TestBed.inject(Router).url).toBe('/citations/c9'));
    http.match(() => true);
    await afterDebounce();
    await go('/citations/new');
    expect(noticeShown()).toBe(false);

    await go('/citations/a', stored('a'));
    rename('Typed on a');
    press('Discard changes');
    await afterDebounce();
    await go('/');
    await go('/citations/a', stored('a'));
    expect(noticeShown()).toBe(false);
  });
});
