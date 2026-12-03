import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Router, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { CitationPage } from './citation.page';
import { CitationView, CitedConclusionView, EntryNameView, PersonView } from '../core/models';
import { dialogDrawn, findButton, menuItem, noContent, openRowMenu, showRecordIds, typeInto } from '../testing/dialog';
import { pendingRequest } from '../testing/http';

const url = '/api/citations/cit1';

const named = (personId: string, name: string) => ({ personId, sex: 'male', untrusted: { nameAsWritten: name } });

function entryName(id: string, nameAsWritten: string | null, description: string | null, person: EntryNameView['person']): EntryNameView {
  return { id, position: 0, untrusted: { nameAsWritten, description }, person };
}

function cite(id: string, targetType: string, targetId: string, overrides: Partial<CitedConclusionView> = {}): CitedConclusionView {
  return {
    citationLinkId: id,
    position: 0,
    targetType,
    targetId,
    conclusionType: targetType === 'fact' ? 'baptism' : 'parent_child',
    targetDeleted: false,
    persons: [],
    untrusted: { quote: null, note: null, sourceTitle: null },
    ...overrides,
  };
}

function citation(overrides: Partial<CitationView> = {}): CitationView {
  return {
    id: 'cit1',
    version: 1,
    source: {
      id: 'src1',
      derivedFromSourceId: null,
      untrusted: { title: 'Libro de bautismos', repositoryName: 'Archivo Diocesano', notes: null },
    },
    folioSide: 'verso',
    accessDate: null,
    untrusted: { book: null, folio: '12', entryNumber: '112', film: null, imageNumber: null, url: 'https://example.org/x', notes: null },
    media: [],
    externalIds: [],
    names: [],
    cites: [],
    ...overrides,
  };
}

function residenceFact(date: string): PersonView['facts'][number] {
  return {
    id: 'f1',
    type: 'residence',
    kind: 'event',
    untrusted: { value: 'Calle Real', dateAsWritten: date, placeAsWritten: null },
    date: { normalized: date, sortDate: '1914-11-17', qualifier: 'exact', calendar: 'gregorian' },
    participants: [],
    order: 0,
    unsourced: false,
    citations: [],
  };
}

function personWith(facts: PersonView['facts']): PersonView {
  return { id: 'p1', sex: 'male', livingStatus: 'deceased', version: 1, names: [], facts, relationships: [], externalIds: [], entries: [] };
}

describe('CitationPage', () => {
  let http: HttpTestingController;

  function configure(): void {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([{ path: 'citations/:citationId', component: CitationPage }]),
      ],
    });
    http = TestBed.inject(HttpTestingController);
  }

  beforeEach(configure);

  afterEach(() => window.localStorage.clear());

  async function open(body: CitationView | null, query = ''): Promise<HTMLElement> {
    const harness = await RouterTestingHarness.create(`/citations/cit1${query}`);
    const request = await pendingRequest(http, url);
    if (body) {
      request.flush(body);
    } else {
      request.flush({ code: 'citation_not_found', message: 'no' }, { status: 404, statusText: 'Not Found' });
    }
    await harness.fixture.whenStable();
    harness.detectChanges();
    return harness.routeNativeElement as HTMLElement;
  }

  const hrefs = (el: Element) =>
    Array.from(el.querySelectorAll('a')).map((a) => a.getAttribute('href'));
  const text = (el: Element, selector: string) => el.querySelector(selector)!.textContent ?? '';

  it('says the image was not saved when the new entry page sends it so', async () => {
    const sentence = 'The entry was saved, but its image was not. Add it again with Add image.';
    expect((await open(citation(), '?imageFailed=1')).textContent).toContain(sentence);
    TestBed.resetTestingModule();
    configure();
    expect((await open(citation())).textContent).not.toContain(sentence);
  });

  it('shows each name with its description and its person or not linked', async () => {
    showRecordIds();
    const el = await open(
      citation({
        names: [
          entryName('n1', 'Juan Krus', 'niño', { personId: 'p1', sex: 'male', untrusted: { nameAsWritten: 'Juan Cruz' } }),
          entryName('n2', 'Pedro Echavez', 'padrino', null),
          entryName('n3', null, null, null),
        ],
      }),
    );
    const names = el.querySelectorAll('.entry-name');
    expect(names[0].textContent).toContain('Juan Krus');
    expect(names[0].textContent).toContain('niño');
    expect(names[0].textContent).toContain('entry_name n1');
    expect(names[0].textContent).toMatch(/niño\s*is\s*Juan Cruz\s*entry_name n1/);
    expect(hrefs(names[0])).toEqual(['/persons/p1']);
    expect(names[1].textContent).toContain('padrino');
    expect(names[1].textContent).toContain('not linked');
    expect(names[1].querySelector('a')).toBeNull();
    expect(names[2].textContent).toContain('name not transcribed');
  });

  it('shows the register\'s notes and the entry\'s notes', async () => {
    const base = citation();
    const el = await open(
      citation({
        source: { ...base.source, untrusted: { ...base.source.untrusted, notes: 'Parish: A\nProvince: B' } },
        untrusted: { ...base.untrusted, notes: 'Fee: 1' },
      }),
    );
    expect(text(el, '.source-notes')).toContain('Parish: A');
    expect(text(el, '.source-notes')).toContain('Province: B');
    expect(text(el, '.citation-notes')).toContain('Fee: 1');
  });

  it('shows the facts and relationships that cite the entry with their people and quoted words', async () => {
    const el = await open(
      citation({
        cites: [
          cite('l1', 'fact', 'f1', { persons: [named('p1', 'Juan Cruz')], untrusted: { quote: 'bautizó', note: null, sourceTitle: null } }),
          cite('l2', 'relationship', 'r1', { persons: [named('p2', 'Luis Cruz'), named('p1', 'Juan Cruz')], untrusted: { quote: 'hijo de', note: 'clear', sourceTitle: null } }),
          cite('l3', 'fact', 'f2', { targetDeleted: true, conclusionType: null }),
          cite('l4', 'relationship', 'r2', { targetDeleted: true, conclusionType: null }),
        ],
      }),
    );
    expect(hrefs(el.querySelector('#link-l1')!)).toEqual(['/persons/p1#fact-f1']);
    expect(text(el, '#link-l1')).toContain('Baptism');
    expect(text(el, '#link-l1')).toContain('"bautizó"');
    expect(hrefs(el.querySelector('#link-l2')!)).toEqual([
      '/persons/p2#relationship-r1',
      '/persons/p1#relationship-r1',
    ]);
    expect(text(el, '#link-l2')).toContain('"hijo de"');
    expect(text(el, '#link-l2')).toContain('clear');
    expect(text(el, '#link-l2').replace(/\s+/g, ' ')).toContain('Juan Cruz "hijo de" clear');
    expect(text(el, '#link-l3')).toContain('cites a deleted fact');
    expect(el.querySelector('#link-l3 a')).toBeNull();
    expect(text(el, '#link-l4')).toContain('cites a deleted relationship');
  });

  it('says who is whose parent and names facts in plain words', async () => {
    const person = (id: string, name: string, sex: string | null) => ({ personId: id, sex, untrusted: { nameAsWritten: name } });
    const el = await open(
      citation({
        cites: [
          cite('l1', 'relationship', 'r1', { conclusionType: 'parent_child', persons: [person('p2', 'Agustin Alagon', 'male'), person('p1', 'Antonio Alagon', 'male')] }),
          cite('l2', 'relationship', 'r2', { conclusionType: 'parent_child', persons: [person('p3', 'Eleuterio Alagon', 'unknown'), person('p1', 'Antonio Alagon', 'male')] }),
          cite('l3', 'relationship', 'r3', { conclusionType: 'couple', persons: [person('p1', 'Antonio Alagon', 'male'), person('p4', 'Aleja Ramasola', 'female')] }),
          cite('l4', 'fact', 'f1', { conclusionType: 'marital_status', persons: [person('p1', 'Antonio Alagon', 'male')] }),
          cite('l5', 'relationship', 'r4', { conclusionType: 'parent_child', persons: [person('p5', 'Tomasa Molina', 'female'), person('p1', 'Antonio Alagon', 'male')] }),
        ],
      }),
    );
    const squash = (selector: string) => text(el, selector).replace(/\s+/g, ' ').trim();
    expect(squash('#link-l1')).toContain('Agustin Alagon, father of Antonio Alagon');
    expect(squash('#link-l2')).toContain('Eleuterio Alagon, parent of Antonio Alagon');
    expect(squash('#link-l5')).toContain('Tomasa Molina, mother of Antonio Alagon');
    expect(squash('#link-l3')).toContain('Antonio Alagon and Aleja Ramasola, spouses');
    expect(squash('#link-l4')).toContain('Marital status:');
    expect(hrefs(el.querySelector('#link-l1')!)).toEqual([
      '/persons/p2#relationship-r1',
      '/persons/p1#relationship-r1',
    ]);
    const clone = el.cloneNode(true) as HTMLElement;
    clone.querySelectorAll('app-record-ref').forEach((r) => r.remove());
    const rest = clone.textContent ?? '';
    expect(rest).not.toContain('parent_child');
    expect(rest).not.toMatch(/[a-z]_[a-z]/);
  });

  it('puts the image beside the entry\'s details', async () => {
    const el = await open(
      citation({
        names: [
          entryName('n1', 'Juan Krus', null, { personId: 'p1', sex: 'male', untrusted: { nameAsWritten: 'Juan Cruz' } }),
          entryName('n2', 'Pedro Echavez', null, null),
        ],
        cites: [cite('l1', 'fact', 'f1')],
      }),
    );
    const layout = el.querySelector('.citation-layout')!;
    expect(layout.children.length).toBe(2);
    const [image, details] = Array.from(layout.children);
    expect(image.querySelector('app-image-viewer')).not.toBeNull();
    expect(details.querySelector('.locator')).not.toBeNull();
    expect(details.querySelectorAll('.entry-name').length).toBe(2);
    expect(details.querySelectorAll('[id^="link-"]').length).toBe(1);
    expect(el.querySelectorAll('.entry-name').length).toBe(2);
  });

  it('shows the locator fields that have a value', async () => {
    const el = await open(citation());
    const entry = Array.from(el.querySelectorAll('.locator dt')).find((dt) => dt.textContent === 'Entry')!;
    expect(entry.nextElementSibling!.textContent).toContain('112');
    expect(el.querySelector('.locator')!.textContent).not.toContain('Book');
    expect(el.querySelector('.locator')!.textContent).toContain('https://example.org/x');
    expect(el.querySelector('.locator a')).toBeNull();
  });

  it('shows the source and repository', async () => {
    const el = await open(citation());
    expect(text(el, 'h1')).toContain('Libro de bautismos');
    expect(el.textContent).toContain('Archivo Diocesano');
  });

  it('shows a message for an unknown citation', async () => {
    const el = await open(null);
    expect(el.textContent).toContain('No such citation.');
  });
  describe('editing what the entry cites', () => {
    const buttonIn = findButton;

    const dialogs = 'app-fact-dialog, app-confirm-dialog, app-citation-link-dialog, app-relationship-dialog';
    const dialog = () => document.body.querySelector(dialogs);
    const settle = (): Promise<void> => dialogDrawn(dialogs);

    const type = typeInto;

    const citedFact = () =>
      citation({ cites: [cite('l1', 'fact', 'f1', { conclusionType: 'residence', persons: [named('p1', 'Juan Cruz')] })] });

    afterEach(() => {
      document.body.querySelectorAll('.cdk-overlay-container').forEach((c) => (c.innerHTML = ''));
    });

    it('edits a fact the entry cites with the values the person\'s page holds', async () => {
      const el = await open(citedFact());
      menuItem(el.querySelector('#link-l1')!, 'Edit fact')!.click();
      (await pendingRequest(http, '/api/persons/p1')).flush(personWith([residenceFact('17 Nov 1914')]));
      await settle();
      expect(document.body.querySelector<HTMLInputElement>('#fact-date')!.value).toBe('17 Nov 1914');
      type('#fact-date', '18 Nov 1914');
      document.body.querySelector<HTMLButtonElement>('app-fact-dialog button[type="submit"]')!.click();
      const put = http.expectOne('/api/facts/f1');
      expect(put.request.method).toBe('PUT');
      expect(put.request.body.date).toBe('18 Nov 1914');
      put.flush(null, noContent);
      (await pendingRequest(http, url)).flush(citedFact());
    });

    it('says the record could not be loaded and opens no dialog when the person fails to load', async () => {
      const el = await open(citedFact());
      menuItem(el.querySelector('#link-l1')!, 'Edit fact')!.click();
      (await pendingRequest(http, '/api/persons/p1')).flush('down', { status: 500, statusText: 'Server Error' });
      await new Promise((resolve) => setTimeout(resolve));
      TestBed.tick();
      expect(dialog()).toBeNull();
      expect(el.querySelector('[role="alert"]')?.textContent).toContain('could not be loaded');
    });

    it('removes the fact, not only its citation, when asked', async () => {
      const el = await open(citedFact());
      menuItem(el.querySelector('#link-l1')!, 'Remove fact')!.click();
      await settle();
      http.expectNone('/api/facts/f1');
      buttonIn(document.body.querySelector('app-confirm-dialog')!, 'Remove')!.click();
      const del = await pendingRequest(http, '/api/facts/f1');
      expect(del.request.method).toBe('DELETE');
      del.flush(null, noContent);
      (await pendingRequest(http, url)).flush(citation());
    });

    it('removes only the citation link', async () => {
      const el = await open(citedFact());
      menuItem(el.querySelector('#link-l1')!, 'Remove citation')!.click();
      await settle();
      http.expectNone('/api/citation-links/l1');
      buttonIn(document.body.querySelector('app-confirm-dialog')!, 'Remove')!.click();
      const del = await pendingRequest(http, '/api/citation-links/l1');
      expect(del.request.method).toBe('DELETE');
      del.flush(null, noContent);
      (await pendingRequest(http, url)).flush(citation());
    });

    it('edits the quoted words of the link', async () => {
      const el = await open(citedFact());
      menuItem(el.querySelector('#link-l1')!, 'Edit quote')!.click();
      await settle();
      type('#citation-link-quote', 'vive en');
      document.body.querySelector<HTMLButtonElement>('app-citation-link-dialog button[type="submit"]')!.click();
      const put = http.expectOne('/api/citation-links/l1');
      expect(put.request.body.quote).toBe('vive en');
    });

    it('offers only to remove the citation of a deleted fact', async () => {
      const el = await open(
        citation({ cites: [cite('l3', 'fact', 'f2', { targetDeleted: true, conclusionType: null })] }),
      );
      const names = Array.from(el.querySelectorAll('#link-l3 button')).map((b) => b.textContent?.trim());
      expect(names).toEqual(['Remove citation']);
    });
  });

  describe('editing the entry, its source, its image and its names', () => {
    const dialogs = 'app-citation-dialog, app-source-dialog, app-entry-name-dialog, app-link-name-dialog, app-confirm-dialog';
    const settle = (): Promise<void> => dialogDrawn(dialogs);
    const submit = (dialog: string) => document.body.querySelector<HTMLButtonElement>(`${dialog} button[type="submit"]`)!.click();

    afterEach(() => {
      document.body.querySelectorAll('.cdk-overlay-container').forEach((c) => (c.innerHTML = ''));
    });

    const withFilm = () =>
      citation({ untrusted: { book: null, folio: '12', entryNumber: '112', film: '1234', imageNumber: null, url: null, notes: null } });

    it('saves the entry\'s locators and notes', async () => {
      const el = await open(withFilm());
      findButton(el, 'Edit entry')!.click();
      await settle();
      expect(document.body.querySelector('#citation-record-id')).toBeNull();
      expect(document.body.querySelector<HTMLInputElement>('#citation-film')!.value).toBe('1234');
      typeInto('#citation-folio', '13');
      typeInto('#citation-entry-number', '');
      typeInto('#citation-notes', 'faded');
      submit('app-citation-dialog');
      const put = http.expectOne('/api/citations/cit1');
      expect(put.request.method).toBe('PUT');
      expect(put.request.body).toEqual({ folio: '13', folioSide: 'verso', film: '1234', notes: 'faded' });
      put.flush(null, noContent);
      (await pendingRequest(http, url)).flush(withFilm());
    });

    it('saves the source\'s title and notes', async () => {
      const el = await open(citation());
      findButton(el, 'Edit source')!.click();
      await settle();
      typeInto('#source-title', 'Libro de matrimonios');
      typeInto('#source-notes', 'second volume');
      submit('app-source-dialog');
      const put = http.expectOne('/api/sources/src1');
      expect(put.request.method).toBe('PUT');
      expect(put.request.body).toEqual({ title: 'Libro de matrimonios', notes: 'second volume' });
      put.flush(null, noContent);
      (await pendingRequest(http, url)).flush(citation());
    });

    it('adds a name with its description and no person', async () => {
      const el = await open(citation());
      findButton(el, 'Add name')!.click();
      await settle();
      typeInto('#entry-name-spelling', 'Vicente Pantillana');
      typeInto('#entry-name-description', 'padrino');
      submit('app-entry-name-dialog');
      const post = http.expectOne('/api/citations/cit1/names');
      expect(post.request.method).toBe('POST');
      expect(post.request.body).toEqual({ nameAsWritten: 'Vicente Pantillana', description: 'padrino' });
      post.flush({ id: 'n9', personId: null });
      (await pendingRequest(http, url)).flush(citation());
    });

    it('edits a name\'s spelling and description', async () => {
      const el = await open(citation({ names: [entryName('n8', 'Juan Krus', null, null)] }));
      menuItem(el.querySelector('.entry-name')!, 'Edit')!.click();
      await settle();
      expect(document.body.querySelector<HTMLInputElement>('#entry-name-spelling')!.value).toBe('Juan Krus');
      typeInto('#entry-name-spelling', 'Juan Cruz');
      submit('app-entry-name-dialog');
      const put = http.expectOne('/api/entry-names/n8');
      expect(put.request.method).toBe('PUT');
      expect(put.request.body).toEqual({ nameAsWritten: 'Juan Cruz', description: null });
      put.flush(null, noContent);
      (await pendingRequest(http, url)).flush(citation());
    });

    const unlinked = () => citation({ names: [entryName('n8', 'Juan Krus', null, null)] });

    async function openLinkDialog(): Promise<void> {
      const el = await open(unlinked());
      findButton(el.querySelector('.entry-name')!, 'Link')!.click();
      await settle();
    }

    it('links an unlinked name to a person the search finds', async () => {
      await openLinkDialog();
      typeInto('#person-picker-search', 'cruz');
      findButton(document.body.querySelector('app-link-name-dialog')!, 'Search')!.click();
      (await pendingRequest(http, '/api/search?q=cruz&kind=person')).flush({
        kind: 'person',
        truncated: false,
        results: [{ id: 'p2', sex: 'male', livingStatus: null, parentPlaceId: null, untrusted: { nameAsWritten: 'Juan Cruz', writtenAs: null, writtenInSourceTitle: null } }],
      });
      TestBed.tick();
      document.body.querySelector<HTMLButtonElement>('app-link-name-dialog button.hit')!.click();
      submit('app-link-name-dialog');
      const put = http.expectOne('/api/entry-names/n8/person');
      expect(put.request.method).toBe('PUT');
      expect(put.request.body).toEqual({ personId: 'p2' });
      put.flush({ personId: 'p2' });
      (await pendingRequest(http, url)).flush(unlinked());
    });

    it('links a name to a person made on the spot', async () => {
      await openLinkDialog();
      findButton(document.body.querySelector('app-link-name-dialog')!, 'New person')!.click();
      TestBed.tick();
      typeInto('#person-name-as-written', 'Juan Cruz');
      submit('app-link-name-dialog');
      const put = http.expectOne('/api/entry-names/n8/person');
      expect('personId' in put.request.body).toBe(false);
      expect(put.request.body.person.nameAsWritten).toBe('Juan Cruz');
      put.flush({ personId: 'p9' });
      (await pendingRequest(http, url)).flush(unlinked());
    });

    it('offers Unlink on a linked name and Link on an unlinked one', async () => {
      const el = await open(
        citation({ names: [entryName('n1', 'Juan Krus', null, named('p1', 'Juan Cruz')), entryName('n2', 'Pedro', null, null)] }),
      );
      const [linked, loose] = Array.from(el.querySelectorAll('.entry-name'));
      expect(findButton(linked, 'Link')).toBeUndefined();
      expect(openRowMenu(linked).map((item) => item.textContent?.trim())).toEqual(['Edit', 'Unlink', 'Remove']);
      expect(findButton(loose, 'Link')).toBeDefined();
      expect(openRowMenu(loose).map((item) => item.textContent?.trim())).toEqual(['Edit', 'Remove']);
    });

    it('unlinks a name from its person', async () => {
      const el = await open(citation({ names: [entryName('n1', 'Juan Krus', null, named('p1', 'Juan Cruz'))] }));
      menuItem(el.querySelector('.entry-name')!, 'Unlink')!.click();
      const del = http.expectOne('/api/entry-names/n1/person');
      expect(del.request.method).toBe('DELETE');
      del.flush(null, noContent);
      (await pendingRequest(http, url)).flush(citation());
    });

    it('removes a name after a confirmation', async () => {
      const el = await open(citation({ names: [entryName('n1', 'Juan Krus', null, null)] }));
      menuItem(el.querySelector('.entry-name')!, 'Remove')!.click();
      await settle();
      http.expectNone('/api/entry-names/n1');
      findButton(document.body.querySelector('app-confirm-dialog')!, 'Remove')!.click();
      const del = await pendingRequest(http, '/api/entry-names/n1');
      expect(del.request.method).toBe('DELETE');
      del.flush(null, noContent);
      (await pendingRequest(http, url)).flush(citation());
    });

    it('keeps the dialog open and shows the message when a name is refused', async () => {
      const el = await open(citation());
      findButton(el, 'Add name')!.click();
      await settle();
      typeInto('#entry-name-spelling', 'X');
      submit('app-entry-name-dialog');
      http.expectOne('/api/citations/cit1/names').flush({ code: 'bad', message: 'Refused.' }, { status: 400, statusText: 'Bad Request' });
      await new Promise((resolve) => setTimeout(resolve));
      TestBed.tick();
      expect(document.body.querySelector('app-entry-name-dialog')!.textContent).toContain('Refused.');
    });

    it('uploads an image and shows it', async () => {
      const el = await open(citation());
      const file = new File([new Uint8Array([1, 2, 3])], 'page.png', { type: 'image/png' });
      const input = el.querySelector<HTMLInputElement>('#add-image')!;
      Object.defineProperty(input, 'files', { value: { item: () => file } });
      input.dispatchEvent(new Event('change'));
      const post = http.expectOne('/api/citations/cit1/media');
      expect(post.request.method).toBe('POST');
      expect(post.request.body).toBe(file);
      post.flush({ id: 'm1', created: true });
      (await pendingRequest(http, url)).flush(citation());
    });

    it('stops saying the image was not saved once one is uploaded', async () => {
      const el = await open(citation(), '?imageFailed=1');
      expect(el.querySelector('.image-failed')).not.toBeNull();
      const file = new File([new Uint8Array([1, 2, 3])], 'page.png', { type: 'image/png' });
      const input = el.querySelector<HTMLInputElement>('#add-image')!;
      Object.defineProperty(input, 'files', { value: { item: () => file } });
      input.dispatchEvent(new Event('change'));
      http.expectOne('/api/citations/cit1/media').flush({ id: 'm1', created: true });
      (await pendingRequest(http, url)).flush(citation());
      await new Promise((resolve) => setTimeout(resolve));
      TestBed.tick();
      expect(el.querySelector('.image-failed')).toBeNull();
      expect(TestBed.inject(Router).url).toBe('/citations/cit1');
    });

    it('shows the message of a refused image', async () => {
      const el = await open(citation());
      const file = new File([new Uint8Array([1])], 'page.gif', { type: 'image/gif' });
      const input = el.querySelector<HTMLInputElement>('#add-image')!;
      Object.defineProperty(input, 'files', { value: { item: () => file } });
      input.dispatchEvent(new Event('change'));
      http
        .expectOne('/api/citations/cit1/media')
        .flush({ code: 'unsupported_media_type', message: 'Only JPEG, PNG and WebP.' }, { status: 400, statusText: 'Bad Request' });
      await new Promise((resolve) => setTimeout(resolve));
      TestBed.tick();
      expect(el.querySelector('.upload-failed')?.textContent).toContain('Only JPEG, PNG and WebP.');
    });
  });
  describe('adding what the entry states', () => {
    const dialogs = 'app-add-fact-dialog, app-add-relationship-dialog';
    const settle = (): Promise<void> => dialogDrawn(dialogs);
    const linked = () =>
      citation({
        names: [
          entryName('n1', 'Juan Krus', null, named('p1', 'Juan Cruz')),
          entryName('n2', 'Pedro Echavez', null, named('p2', 'Pedro Echavez')),
          entryName('n3', 'Maria', null, null),
        ],
      });

    afterEach(() => {
      document.body.querySelectorAll('.cdk-overlay-container').forEach((c) => (c.innerHTML = ''));
    });

    function choose(selector: string, value: string): void {
      const select = document.body.querySelector<HTMLSelectElement>(selector)!;
      select.value = value;
      select.dispatchEvent(new Event('change'));
      TestBed.tick();
    }

    const save = (dialog: string) => document.body.querySelector<HTMLButtonElement>(`${dialog} button[type="submit"]`)!;

    async function openFactDialog(): Promise<void> {
      const el = await open(linked());
      findButton(el, 'Add fact')!.click();
      await settle();
    }

    it('writes a new fact about a linked name with the quoted words', async () => {
      await openFactDialog();
      choose('#add-fact-type', 'baptism');
      choose('#add-fact-person', 'p1');
      (await pendingRequest(http, '/api/persons/p1')).flush(personWith([residenceFact('17 Nov 1914')]));
      await new Promise((resolve) => setTimeout(resolve));
      TestBed.tick();
      expect(document.body.querySelector('app-add-fact-dialog')!.textContent).not.toContain('Cite a fact already in the tree');
      typeInto('#fact-date', '14 Oct 1917');
      typeInto('#add-fact-quote', 'bautizó solemnemente');
      save('app-add-fact-dialog').click();
      const post = http.expectOne('/api/citations/cit1/facts');
      expect(post.request.method).toBe('POST');
      expect(post.request.body.fact.type).toBe('baptism');
      expect(post.request.body.fact.participants).toEqual([{ personId: 'p1', role: 'child' }]);
      expect(post.request.body.fact.date).toBe('14 Oct 1917');
      expect(post.request.body.quote).toBe('bautizó solemnemente');
      expect('factId' in post.request.body).toBe(false);
      post.flush({ factId: 'f9', citationLinkId: 'l9', created: true });
      (await pendingRequest(http, url)).flush(linked());
    });

    it('cites a fact the person already has', async () => {
      await openFactDialog();
      choose('#add-fact-type', 'birth');
      choose('#add-fact-person', 'p1');
      const birth = { ...residenceFact('abt 1891'), id: 'f5', type: 'birth' };
      (await pendingRequest(http, '/api/persons/p1')).flush(personWith([birth, residenceFact('17 Nov 1914')]));
      await new Promise((resolve) => setTimeout(resolve));
      TestBed.tick();
      const dialog = document.body.querySelector('app-add-fact-dialog')!;
      expect(dialog.textContent).toContain('Cite a fact already in the tree');
      expect(dialog.querySelectorAll('.existing-fact').length).toBe(1);
      dialog.querySelector<HTMLButtonElement>('.existing-fact')!.click();
      TestBed.tick();
      typeInto('#add-fact-quote', 'veintitres años de edad');
      save('app-add-fact-dialog').click();
      const post = http.expectOne('/api/citations/cit1/facts');
      expect(post.request.body).toEqual({ factId: 'f5', quote: 'veintitres años de edad' });
      post.flush({ factId: 'f5', citationLinkId: 'l9', created: false });
      (await pendingRequest(http, url)).flush(linked());
    });

    it('does not cite the last person\'s fact once another person is chosen', async () => {
      await openFactDialog();
      choose('#add-fact-type', 'birth');
      choose('#add-fact-person', 'p1');
      const birth = { ...residenceFact('abt 1891'), id: 'f5', type: 'birth' };
      (await pendingRequest(http, '/api/persons/p1')).flush(personWith([birth]));
      await new Promise((resolve) => setTimeout(resolve));
      TestBed.tick();
      const dialog = document.body.querySelector('app-add-fact-dialog')!;
      const stale = dialog.querySelector<HTMLButtonElement>('.existing-fact')!;
      choose('#add-fact-person', 'p2');
      // The other person's facts are still on their way: the first person's fact is no longer offered.
      expect(dialog.querySelectorAll('.existing-fact').length).toBe(0);
      stale.click();
      (await pendingRequest(http, '/api/persons/p2')).flush(personWith([]));
      await new Promise((resolve) => setTimeout(resolve));
      TestBed.tick();
      save('app-add-fact-dialog').click();
      const post = http.expectOne('/api/citations/cit1/facts');
      expect('factId' in post.request.body).toBe(false);
      expect(post.request.body.fact.participants).toEqual([{ personId: 'p2', role: 'child' }]);
      post.flush({ factId: 'f9', citationLinkId: 'l9', created: true });
      (await pendingRequest(http, url)).flush(linked());
    });

    it('cites a marriage already in the tree without asking for a second person', async () => {
      await openFactDialog();
      choose('#add-fact-type', 'marriage');
      choose('#add-fact-person', 'p1');
      const marriage = { ...residenceFact('17 Nov 1914'), id: 'f7', type: 'marriage' };
      (await pendingRequest(http, '/api/persons/p1')).flush(personWith([marriage]));
      await new Promise((resolve) => setTimeout(resolve));
      TestBed.tick();
      expect(save('app-add-fact-dialog').disabled).toBe(true);
      document.body.querySelector<HTMLButtonElement>('app-add-fact-dialog .existing-fact')!.click();
      TestBed.tick();
      expect(save('app-add-fact-dialog').disabled).toBe(false);
      save('app-add-fact-dialog').click();
      const post = http.expectOne('/api/citations/cit1/facts');
      expect(post.request.body).toEqual({ factId: 'f7' });
      post.flush({ factId: 'f7', citationLinkId: 'l9', created: false });
      (await pendingRequest(http, url)).flush(linked());
    });

    it('asks for two different people for a marriage', async () => {
      await openFactDialog();
      choose('#add-fact-type', 'marriage');
      choose('#add-fact-person', 'p1');
      (await pendingRequest(http, '/api/persons/p1')).flush(personWith([]));
      choose('#add-fact-person-2', 'p1');
      expect(save('app-add-fact-dialog').disabled).toBe(true);
      choose('#add-fact-person-2', 'p2');
      expect(save('app-add-fact-dialog').disabled).toBe(false);
      save('app-add-fact-dialog').click();
      const post = http.expectOne('/api/citations/cit1/facts');
      expect(post.request.body.fact.participants).toEqual([
        { personId: 'p1', role: 'spouse' },
        { personId: 'p2', role: 'spouse' },
      ]);
      post.flush({ factId: 'f9', citationLinkId: 'l9', created: true });
      (await pendingRequest(http, url)).flush(linked());
    });

    it('offers only the entry\'s linked names as a fact\'s people', async () => {
      await openFactDialog();
      const options = Array.from(document.body.querySelectorAll<HTMLOptionElement>('#add-fact-person option'))
        .map((o) => o.value)
        .filter((v) => v !== '');
      expect(options).toEqual(['p1', 'p2']);
    });

    it('writes a parent to child relationship in the direction chosen', async () => {
      const el = await open(linked());
      findButton(el, 'Add relationship')!.click();
      await settle();
      choose('#add-relationship-kind', 'parent_child');
      choose('#add-relationship-from', 'p2');
      choose('#add-relationship-to', 'p1');
      typeInto('#add-relationship-quote', 'hijo de Pedro');
      save('app-add-relationship-dialog').click();
      const post = http.expectOne('/api/citations/cit1/relationships');
      expect(post.request.method).toBe('POST');
      expect(post.request.body.kind).toBe('parent_child');
      expect(post.request.body.fromPersonId).toBe('p2');
      expect(post.request.body.toPersonId).toBe('p1');
      expect(post.request.body.quote).toBe('hijo de Pedro');
      post.flush({ relationshipId: 'r9', citationLinkId: 'l9', created: true });
      (await pendingRequest(http, url)).flush(linked());
    });

    it('cannot add a fact while no name is linked', async () => {
      const el = await open(citation({ names: [entryName('n3', 'Maria', null, null)] }));
      expect(findButton(el, 'Add fact')!.disabled).toBe(true);
      expect(findButton(el, 'Add relationship')!.disabled).toBe(true);
      expect(el.textContent).toContain('Link a name to a person first.');
    });
  });
});
