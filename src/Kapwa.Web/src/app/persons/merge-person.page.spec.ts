import '../testing/layout';
import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Router, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { routes } from '../app.routes';
import { FactView, PersonMergePreview, PersonView, RelationshipView, SearchHit } from '../core/models';
import { findButton, noContent } from '../testing/dialog';
import { openRequest, pendingRequest } from '../testing/http';
import { associationView, personView, relationshipView } from '../testing/person';
import { missingRecordNotice } from '../testing/missing-record';
import { Role, SessionService } from '../core/session.service';

const previewUrl = '/api/persons/p1/merge-preview';

function born(personId: string, normalized: string): FactView {
  return {
    id: `birth-${personId}`,
    type: 'birth',
    kind: 'event',
    untrusted: { value: null, notes: null },
    participants: [{ personId, role: 'child', sex: 'female', untrusted: { roleAsWritten: null, nameAsWritten: null } }],
    date: { normalized, sortDate: normalized, qualifier: 'exact', calendar: 'gregorian' },
    order: 0,
    unsourced: true,
    citations: [],
  };
}

function childOf(id: string, sex: string, name: string): RelationshipView {
  return relationshipView(`rel-${id}`, { personId: id, sex, untrusted: { nameAsWritten: name }, life: null });
}

function wifeOf(id: string, name: string): PersonView['couples'][number] {
  return { person: { personId: id, sex: 'male', untrusted: { nameAsWritten: name }, life: null }, relation: 'spouse', marks: [], factIds: [] };
}

const photo = (key: string): PersonView['photo'] => ({
  key,
  fromMediaId: null,
  fromCitationImageId: null,
  originalRemoved: false,
  frame: { left: 0, top: 0, width: 1, height: 1 },
});

const anna = personView('p1', 'Anna Keller', {
  photo: photo('k1'),
  facts: [born('p1', '1890-03-12')],
  relationships: [childOf('f1', 'male', 'Otto Keller'), childOf('m1', 'female', 'Frieda Keller')],
  couples: [wifeOf('s1', 'Josef Weber')],
});

const annaWeber = personView('p2', 'Anna Weber', {
  photo: photo('k2'),
  facts: [born('p2', '1891-05-01')],
  relationships: [childOf('f2', 'male', 'Karl Braun'), childOf('m2', 'female', 'Marta Braun')],
  couples: [wifeOf('s2', 'Hans Vogel')],
});

function preview(): PersonMergePreview {
  return {
    person: anna,
    into: annaWeber,
    fingerprint: 'abc',
    differences: { sex: false, photo: true, name: true, notes: false, facts: [] },
    removed: { relationshipIds: [], factIds: [], associationIds: [] },
    citationIdsNamingBoth: [],
    moved: { facts: 1, relationships: 2, associations: 0, names: 1, externalIds: 0, citations: 0, memos: 0 },
    combined: { facts: 0, relationships: 0, associations: 0 },
  };
}

const annaMarried = personView('p1', 'Anna Keller', {
  untrusted: { notes: 'Came from Ulm.\nMoved twice.' },
  names: [{ id: 'n-p1', order: 0, untrusted: { nameAsWritten: 'Anna Keller' }, type: 'married', sortKey: 'keller anna', parts: [{ type: 'surname', untrusted: { value: 'Keller' } }] }],
  facts: [born('p1', '1890-03-12')],
});

const annaKept = personView('p2', 'Anna Keller', {
  untrusted: { notes: 'A baker.' },
  facts: [born('p2', '1891-05-01')],
});

/** A preview of two people who differ in name, birth and notes. */
function differing(fingerprint = 'abc'): PersonMergePreview {
  return {
    ...preview(),
    person: annaMarried,
    into: annaKept,
    fingerprint,
    differences: { sex: false, photo: false, name: true, notes: true, facts: [{ type: 'birth', personFactId: 'birth-p1', intoFactId: 'birth-p2' }] },
  };
}

function hit(id: string, name: string): SearchHit {
  return { id, sex: 'female', lifeStatus: null, parentPlaceId: null, untrusted: { nameAsWritten: name, writtenAs: null, writtenInSourceTitle: null } };
}

describe('MergePersonPage', () => {
  let http: HttpTestingController;
  let harness: RouterTestingHarness;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter(routes)],
    });
    http = TestBed.inject(HttpTestingController);
  });

  const url = () => TestBed.inject(Router).url;
  const root = () => harness.routeNativeElement as HTMLElement;
  const textOf = (element: Element) => element.textContent!.replace(/\s+/g, ' ').trim();

  async function answerSignIn(role: Role, personId: string | null = null): Promise<void> {
    (await pendingRequest(http, '/api/auth/me')).flush({ userId: 'u1', userName: role, role, personId });
  }

  async function draw(): Promise<void> {
    await harness.fixture.whenStable();
    harness.detectChanges();
  }

  /** Opens the merge page of p1 at `address` as an editor and answers the read of p1 with `answer`. */
  async function open(address = '/persons/p1/merge', answer: PersonView = anna): Promise<void> {
    harness = await RouterTestingHarness.create();
    const navigation = harness.navigateByUrl(address);
    await answerSignIn('editor');
    await navigation;
    (await pendingRequest(http, '/api/persons/p1')).flush(answer);
    await draw();
  }

  const previewRequest = () => openRequest(http, (r) => r.url === previewUrl);

  it('loads the person when Try again is pressed after a failure, and then compares', async () => {
    harness = await RouterTestingHarness.create();
    const navigation = harness.navigateByUrl('/persons/p1/merge?into=p2');
    await answerSignIn('editor');
    await navigation;
    (await pendingRequest(http, '/api/persons/p1')).flush(null, { status: 500, statusText: 'Server Error' });
    await draw();

    findButton(root(), 'Try again')!.click();
    harness.detectChanges();
    const second = await pendingRequest(http, '/api/persons/p1');
    expect(root().querySelector('[role="alert"]')).toBeNull();
    second.flush(anna);
    await draw();
    (await previewRequest()).flush(preview());
    await draw();
    expect(findButton(root(), 'Merge')).toBeDefined();
  });

  it('shows the two people side by side once one is picked', async () => {
    await open();
    expect(textOf(root().querySelector('h1')!)).toBe('Merge Anna Keller into another person');
    http.expectNone((r) => r.url === previewUrl);

    const box = root().querySelector<HTMLInputElement>('#person-picker-search')!;
    box.value = 'Anna';
    findButton(root(), 'Search')!.click();
    (await openRequest(http, (r) => r.url === '/api/search')).flush({
      kind: 'person',
      truncated: false,
      results: [hit('p1', 'Anna Keller'), hit('p2', 'Anna Weber')],
    });
    await draw();
    const hits = Array.from(root().querySelectorAll<HTMLButtonElement>('button.hit'));
    expect(hits.map(textOf)).toEqual(['Anna Weber']);
    expect(findButton(root(), 'New person')).toBeUndefined();

    hits[0].click();
    const request = await previewRequest();
    expect(url()).toBe('/persons/p1/merge?into=p2');
    expect(request.request.params.get('into')).toBe('p2');
    request.flush(preview());
    await draw();

    expect(textOf(root().querySelector('.into')!)).toContain('Into: Anna Weber');
    const columns = Array.from(root().querySelectorAll('.merge-person'));
    expect(columns).toHaveLength(2);
    const [removed, stays] = columns;
    for (const text of ['Merged and removed', 'Anna Keller', 'Born 12 March 1890', 'Daughter of Otto Keller and Frieda Keller', 'Wife of Josef Weber']) {
      expect(textOf(removed)).toContain(text);
    }
    for (const text of ['Stays', 'Anna Weber', 'Born 1 May 1891', 'Daughter of Karl Braun and Marta Braun', 'Wife of Hans Vogel']) {
      expect(textOf(stays)).toContain(text);
    }
    expect(removed.querySelector('img')!.getAttribute('src')).toBe('/api/persons/p1/photo/k1');
    expect(stays.querySelector('img')!.getAttribute('src')).toBe('/api/persons/p2/photo/k2');

    findButton(root(), 'Choose someone else')!.click();
    await vi.waitFor(() => expect(url()).toBe('/persons/p1/merge'));
    await draw();
    expect(root().querySelector('app-person-picker')).not.toBeNull();
    expect(root().querySelector('.merge-person')).toBeNull();
  });

  it.each([
    { refusal: 'a person who is not there', status: 404, code: 'record_not_found' },
    { refusal: 'a person who was merged', status: 400, code: 'person_merged' },
  ])('says that the person chosen is gone for $refusal', async ({ status, code }) => {
    await open('/persons/p1/merge?into=p2');
    (await previewRequest()).flush({ code, message: 'no' }, { status, statusText: 'Refused' });
    await draw();

    expect(textOf(root())).toContain('The person you chose is no longer in the tree.');
    expect(findButton(root(), 'Choose someone else')).toBeDefined();
  });

  it('says that the comparison could not be loaded after any other failure', async () => {
    await open('/persons/p1/merge?into=p2');
    (await previewRequest()).flush(null, { status: 500, statusText: 'Server Error' });
    await draw();

    expect(textOf(root().querySelector('[role="alert"]')!)).toBe('The comparison could not be loaded. Try again.');
    expect(findButton(root(), 'Choose someone else')).toBeDefined();
  });

  it('sends a viewer away', async () => {
    harness = await RouterTestingHarness.create();
    const navigation = harness.navigateByUrl('/persons/p1/merge');
    await answerSignIn('viewer');
    await navigation;

    expect(url()).toBe('/');
    http.expectNone((r) => r.url === previewUrl);
  });

  it('goes to the kept person when the person was merged already', async () => {
    harness = await RouterTestingHarness.create();
    const navigation = harness.navigateByUrl('/persons/p1/merge');
    await answerSignIn('editor');
    await navigation;
    // Nothing waits for the page to settle here: it goes on at once to p7.
    (await pendingRequest(http, '/api/persons/p1')).flush(personView('p7', 'Anna Weber'));

    await vi.waitFor(() => expect(url()).toBe('/persons/p7'));
    http.expectNone((r) => r.url === previewUrl);
  });

  const radio = (id: string) => root().querySelector<HTMLInputElement>(`#merge-${id}`)!;
  const checked = () => Array.from(root().querySelectorAll<HTMLInputElement>('input[type="radio"]:checked')).map((input) => input.id);
  const legends = () => Array.from(root().querySelectorAll('legend')).map(textOf);
  const optionText = (id: string) => textOf(root().querySelector(`label[for="merge-${id}"]`)!);
  const mergeRequest = () => openRequest(http, '/api/persons/p1/merge');

  /** Opens the comparison of p1 with p2 and draws `answer` as it. */
  async function compare(answer: PersonMergePreview): Promise<void> {
    await open('/persons/p1/merge?into=p2', answer.person);
    (await previewRequest()).flush(answer);
    await draw();
  }

  it('asks only about what differs and sends what is selected', async () => {
    await compare(differing());

    expect(legends()).toEqual(['Name', 'Birth', 'Notes']);
    for (const group of Array.from(root().querySelectorAll('[role="radiogroup"]'))) {
      expect(textOf(document.getElementById(group.getAttribute('aria-labelledby')!)!)).toBe(textOf(group.closest('fieldset')!.querySelector('legend')!));
    }
    expect(checked()).toEqual(['merge-name-into', 'merge-birth-into', 'merge-notes-both']);
    for (const text of ['Merged and removed', 'Anna Keller', 'Married name', 'Keller', 'Surname']) {
      expect(optionText('name-person')).toContain(text);
    }
    expect(optionText('name-into')).toContain('Stays');
    expect(optionText('name-into')).not.toContain('Married name');
    expect(optionText('birth-person')).toContain('12 March 1890');
    expect(optionText('birth-into')).toContain('1 May 1891');
    expect(optionText('notes-person')).toContain('Came from Ulm.');
    expect(optionText('notes-into')).toContain('A baker.');
    expect(optionText('notes-both')).toBe('Keep both');

    radio('birth-person').click();
    await draw();
    findButton(root(), 'Merge')!.click();
    const request = await mergeRequest();
    expect(request.request.method).toBe('POST');
    expect(request.request.body).toEqual({ intoPersonId: 'p2', fingerprint: 'abc', choices: { name: 'into', notes: 'both', personFactTypes: ['birth'] } });
    request.flush(null, noContent);
    await vi.waitFor(() => expect(url()).toBe('/persons/p2'));
  });

  it('keeps who the user is when their own person is merged', async () => {
    harness = await RouterTestingHarness.create();
    const navigation = harness.navigateByUrl('/persons/p1/merge?into=p2');
    await answerSignIn('editor', 'p1');
    await navigation;
    (await pendingRequest(http, '/api/persons/p1')).flush(anna);
    await draw();
    (await previewRequest()).flush(preview());
    await draw();

    findButton(root(), 'Merge')!.click();
    (await mergeRequest()).flush(null, noContent);
    await vi.waitFor(() => expect(url()).toBe('/persons/p2'));
    expect(TestBed.inject(SessionService).user()!.personId).toBe('p2');
  });

  it('offers the sex and the photo when they differ, and leaves the choices out when nothing does', async () => {
    await compare({
      ...preview(),
      person: { ...anna, sex: 'male' },
      differences: { sex: true, photo: true, name: false, notes: false, facts: [] },
    });

    expect(legends()).toEqual(['Sex', 'Photo']);
    expect(optionText('sex-person')).toContain('Male');
    expect(optionText('sex-into')).toContain('Female');
    expect(root().querySelector('label[for="merge-photo-person"] img')!.getAttribute('src')).toBe('/api/persons/p1/photo/k1');
    expect(root().querySelector('label[for="merge-photo-into"] img')!.getAttribute('src')).toBe('/api/persons/p2/photo/k2');

    findButton(root(), 'Choose someone else')!.click();
    await vi.waitFor(() => expect(url()).toBe('/persons/p1/merge'));
    await harness.navigateByUrl('/persons/p1/merge?into=p2');
    (await previewRequest()).flush({ ...preview(), differences: { sex: false, photo: false, name: false, notes: false, facts: [] } });
    await draw();

    expect(root().querySelector('fieldset')).toBeNull();
    expect(textOf(root())).not.toContain('Choose what to keep');
    findButton(root(), 'Merge')!.click();
    expect((await mergeRequest()).request.body).toEqual({ intoPersonId: 'p2', fingerprint: 'abc', choices: {} });
  });

  it('loads the comparison again when something changed', async () => {
    await compare(differing());
    radio('birth-person').click();
    await draw();
    findButton(root(), 'Merge')!.click();
    (await mergeRequest()).flush({ code: 'merge_changed', message: 'Check it again before merging.' }, { status: 400, statusText: 'Refused' });

    const personAgain = await pendingRequest(http, '/api/persons/p1');
    const previewAgain = await previewRequest();
    // What was shown stays while both are read again.
    harness.detectChanges();
    expect(legends()).toEqual(['Name', 'Birth', 'Notes']);
    personAgain.flush(annaMarried);
    previewAgain.flush(differing('def'));
    await draw();

    expect(url()).toBe('/persons/p1/merge?into=p2');
    expect(textOf(root().querySelector('[role="alert"]')!)).toBe('Check it again before merging.');
    expect(checked()).toEqual(['merge-name-into', 'merge-birth-into', 'merge-notes-both']);

    findButton(root(), 'Merge')!.click();
    const second = await mergeRequest();
    expect(second.request.body).toEqual({ intoPersonId: 'p2', fingerprint: 'def', choices: { name: 'into', notes: 'both', personFactTypes: [] } });
    second.flush({ code: 'record_not_found', message: 'No such person.' }, { status: 404, statusText: 'Not Found' });
    (await pendingRequest(http, '/api/persons/p1')).flush(annaMarried);
    (await previewRequest()).flush({ code: 'record_not_found', message: 'No such person.' }, { status: 404, statusText: 'Not Found' });
    await draw();

    expect(textOf(root())).toContain('The person you chose is no longer in the tree.');
    expect(textOf(root().querySelector('[role="alert"]')!)).toBe('No such person.');
    expect(findButton(root(), 'Choose someone else')).toBeDefined();
    expect(findButton(root(), 'Merge')).toBeUndefined();

    // The refusal was about the person given up on, so it goes with them.
    findButton(root(), 'Choose someone else')!.click();
    await vi.waitFor(() => expect(url()).toBe('/persons/p1/merge'));
    await draw();
    expect(root().querySelector('[role="alert"]')).toBeNull();
  });

  it('says there is no such person when the merged person turns out to be deleted', async () => {
    await compare(differing());
    findButton(root(), 'Merge')!.click();
    (await mergeRequest()).flush({ code: 'record_not_found', message: 'That person was deleted.' }, { status: 404, statusText: 'Not Found' });
    (await pendingRequest(http, '/api/persons/p1')).flush(null, { status: 404, statusText: 'Not Found' });
    (await previewRequest()).flush(null, { status: 404, statusText: 'Not Found' });
    await draw();

    expect(missingRecordNotice(root())).toEqual({
      heading: 'No such person',
      words: 'They may have been deleted or merged.',
      link: ['See all people', '/persons'],
    });
    expect(root().querySelectorAll('[role="alert"]').length).toBe(1);
    expect(textOf(root().querySelector('[role="alert"]')!)).toBe('That person was deleted.');
    expect(findButton(root(), 'Merge')).toBeUndefined();
  });

  it('warns about ties and shared citations and still merges', async () => {
    await compare({
      ...preview(),
      person: {
        ...anna,
        associations: [
          associationView('a1', 'friend', { personId: 'p2', sex: 'female', untrusted: { nameAsWritten: 'Anna Weber' } }, { untrusted: { sourceTitle: null, notes: 'Met at the mill.' } }),
        ],
        namedIn: [
          {
            citationNameId: 'cn1',
            citationId: 'c1',
            sourceId: 's1',
            locator: { untrusted: { locator: 'p. 4' }, repositories: [] },
            untrusted: { nameAsWritten: 'Anna Keller', notes: null, sourceTitle: 'Parish register' },
          },
        ],
      },
      removed: { relationshipIds: [], factIds: [], associationIds: ['a1'] },
      citationIdsNamingBoth: ['c1'],
    });

    const warning = root().querySelector('.check-first')!;
    expect(textOf(warning)).toContain('Check before merging');
    expect(textOf(warning)).toContain('Will be removed: Anna Keller, friend of Anna Weber. Notes: "Met at the mill."');
    expect(textOf(warning)).toContain('Both are named in Parish register, p. 4, which suggests they are two people.');
    expect(warning.querySelector('a')!.getAttribute('href')).toBe('/citations/c1');
    expect(findButton(root(), 'Merge')!.disabled).toBe(false);
    expect(textOf(root().querySelector('.summary')!)).toBe('Moves 1 fact, 2 relationships and 1 name.');
  });

  it('warns of nothing when nothing is removed or named together', async () => {
    await compare(preview());

    expect(textOf(root())).not.toContain('Check before merging');
  });
});
