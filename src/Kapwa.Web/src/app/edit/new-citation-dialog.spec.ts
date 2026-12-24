import '../testing/layout';
import { DIALOG_DATA } from '@angular/cdk/dialog';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { BrnDialogRef } from '@spartan-ng/brain/dialog';
import { HlmDialogService } from '@spartan-ng/helm/dialog';
import {
  answerDiscardQuestion,
  cancelDialog,
  clearOverlays,
  dialogDrawn,
  dialogGone,
  hostConfirmations,
  typeInto,
} from '../testing/dialog';
import { NewCitationContext, NewCitationDialog } from './new-citation-dialog';
import { openEditDialog } from './open-dialog';

describe('NewCitationDialog', () => {
  let http: HttpTestingController;
  const close = vi.fn();

  function create(context: NewCitationContext) {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: DIALOG_DATA, useValue: context },
        { provide: BrnDialogRef, useValue: { close } },
      ],
    });
    http = TestBed.inject(HttpTestingController);
    const fixture = TestBed.createComponent(NewCitationDialog);
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    const save = () => Array.from(el.querySelectorAll<HTMLButtonElement>('button')).find((b) => b.textContent?.trim() === 'Save')!;
    return { fixture, el, save };
  }

  beforeEach(() => {
    vi.useFakeTimers();
    close.mockReset();
  });
  afterEach(() => {
    http.verify();
    vi.useRealTimers();
  });

  it('makes a citation in a new source that names the people offered, and closes with it as a list shows it', () => {
    const { fixture, el, save } = create({ sourceText: 'ellis', people: [{ id: 'p1', name: 'Anna Lindqvist' }, { id: 'p2', name: 'Karl Berg' }] });
    const source = el.querySelector<HTMLInputElement>('app-typeahead input')!;
    expect(source.value).toBe('ellis');

    save().click();
    fixture.detectChanges();
    expect(el.querySelector('[role="alert"]')!.textContent).toContain('Choose a source or add a new one.');

    source.value = 'Ellis Island manifests';
    source.dispatchEvent(new Event('input'));
    vi.advanceTimersByTime(250);
    http.expectOne('/api/search?q=Ellis%20Island%20manifests&kind=source').flush({ kind: 'source', truncated: false, results: [] });
    fixture.detectChanges();
    Array.from(document.body.querySelectorAll<HTMLElement>('[role="option"]')).find((o) => o.textContent?.trim() === 'New source')!.click();
    fixture.detectChanges();
    expect(el.textContent).toContain('A new source, "Ellis Island manifests", is made when you save.');

    const locator = el.querySelector<HTMLInputElement>('#new-citation-locator')!;
    locator.value = 'line 12';
    locator.dispatchEvent(new Event('input'));
    // Karl is left out of the names.
    el.querySelectorAll<HTMLButtonElement>('hlm-checkbox button')[1].click();
    fixture.detectChanges();

    save().click();
    const post = http.expectOne('/api/citations');
    expect(post.request.body).toEqual({
      source: { title: 'Ellis Island manifests' },
      citation: { locator: 'line 12' },
      names: [{ ref: 'name0', nameAsWritten: 'Anna Lindqvist', personId: 'p1' }],
    });
    post.flush({ citationId: 'c9', sourceId: 's9' });
    http.expectOne('/api/citations/c9').flush({
      id: 'c9',
      version: 1,
      source: { id: 's9', holdings: [], untrusted: { title: 'Ellis Island manifests', notes: null } },
      recordDate: null,
      untrusted: { locator: 'line 12', notes: null },
      repositories: [],
      media: [],
      names: [{ id: 'n1', position: 0, untrusted: { nameAsWritten: 'Anna Lindqvist', notes: null }, person: { personId: 'p1', sex: null, untrusted: { nameAsWritten: 'Anna Lindqvist' } } }],
      cites: [],
    });
    expect(close).toHaveBeenCalledWith(
      expect.objectContaining({
        citationId: 'c9',
        sourceId: 's9',
        date: null,
        personIds: ['p1'],
        untrusted: { sourceTitle: 'Ellis Island manifests', locator: 'line 12', names: ['Anna Lindqvist'] },
      }),
    );
  });

  it('reads the citation again, and makes no second one, when Save is pressed after its read failed', () => {
    const { fixture, el, save } = create({ sourceText: '', people: [] });
    const source = el.querySelector<HTMLInputElement>('app-typeahead input')!;
    source.value = 'Gävle marriages';
    source.dispatchEvent(new Event('input'));
    vi.advanceTimersByTime(250);
    http.expectOne('/api/search?q=G%C3%A4vle%20marriages&kind=source').flush({
      kind: 'source',
      truncated: false,
      results: [{ id: 's5', sex: null, lifeStatus: null, parentPlaceId: null, untrusted: { nameAsWritten: 'Gävle marriages', writtenAs: null, writtenInSourceTitle: null } }],
    });
    fixture.detectChanges();
    Array.from(document.body.querySelectorAll<HTMLElement>('[role="option"]')).find((o) => o.textContent?.trim() === 'Gävle marriages')!.click();
    fixture.detectChanges();
    // The source picked shows as chosen, in place of the search.
    expect(el.querySelector('[data-chosen-source]')!.textContent).toContain('Gävle marriages');
    expect(el.querySelector('app-typeahead')).toBeNull();

    save().click();
    const post = http.expectOne('/api/citations');
    expect(post.request.body).toEqual({ sourceId: 's5', citation: {}, names: [] });
    post.flush({ citationId: 'c7', sourceId: 's5' });
    http.expectOne('/api/citations/c7').flush({ message: 'Down' }, { status: 503, statusText: 'Service Unavailable' });
    fixture.detectChanges();
    expect(close).not.toHaveBeenCalled();

    save().click();
    http.expectNone('/api/citations');
    http.expectOne('/api/citations/c7').flush({
      id: 'c7',
      version: 1,
      source: { id: 's5', holdings: [], untrusted: { title: 'Gävle marriages', notes: null } },
      recordDate: null,
      untrusted: { locator: null, notes: null },
      repositories: [],
      media: [],
      names: [],
      cites: [],
    });
    expect(close).toHaveBeenCalledWith(expect.objectContaining({ citationId: 'c7' }));
  });

  it('saves each name as the record writes it, and asks for one left blank', () => {
    const { fixture, el, save } = create({ sourceText: '', source: { id: 's1', title: 'Ellis Island manifests' }, people: [{ id: 'p1', name: 'Anna Lindqvist' }, { id: 'p2', name: 'Karl Berg' }] });
    const spelling = (id: string) => el.querySelector<HTMLInputElement>(`[data-name-for="${id}"] input`)!;
    const spell = (id: string, text: string) => {
      spelling(id).value = text;
      spelling(id).dispatchEvent(new Event('input'));
      fixture.detectChanges();
    };
    expect(el.querySelector('#new-citation-names-label')!.textContent).toBe('Names on this record');
    expect(spelling('p1').value).toBe('Anna Lindqvist');
    expect(spelling('p1').getAttribute('aria-label')).toBe('Anna Lindqvist, as the record writes it');

    spell('p1', '  Anna Lindqvists ');
    expect(el.querySelector('[data-name-for="p1"]')!.textContent).toContain('For Anna Lindqvist');
    spell('p2', ' ');
    save().click();
    fixture.detectChanges();
    expect(el.querySelector('[role="alert"]')!.textContent).toContain('Type each name as the record writes it, or untick it.');

    // Unticked, Karl's box is left out, and so is its blank name.
    el.querySelectorAll<HTMLButtonElement>('hlm-checkbox button')[1].click();
    fixture.detectChanges();
    expect(spelling('p2').disabled).toBe(true);
    save().click();
    expect(http.expectOne('/api/citations').request.body).toEqual({
      sourceId: 's1',
      citation: {},
      names: [{ ref: 'name0', nameAsWritten: 'Anna Lindqvists', personId: 'p1' }],
    });
  });

  it('starts with the source given chosen, and lets it be changed for another', () => {
    const { fixture, el, save } = create({ sourceText: '', source: { id: 's1', title: 'Ellis Island manifests' }, people: [] });
    const chosen = () => el.querySelector('[data-chosen-source]');
    expect(chosen()!.textContent).toContain('Ellis Island manifests');
    expect(el.querySelector('app-typeahead')).toBeNull();
    expect(el.querySelector('#new-citation-locator')!.hasAttribute('cdkfocusinitial')).toBe(true);

    el.querySelector<HTMLButtonElement>('button[aria-label="Change source"]')!.click();
    fixture.detectChanges();
    expect(chosen()).toBeNull();
    const search = el.querySelector<HTMLInputElement>('app-typeahead input')!;
    expect(search.value).toBe('');
    save().click();
    fixture.detectChanges();
    expect(el.querySelector('[role="alert"]')!.textContent).toContain('Choose a source or add a new one.');
  });

  it('saves the citation in the source given', () => {
    const { fixture, el, save } = create({ sourceText: '', source: { id: 's1', title: 'Ellis Island manifests' }, people: [] });
    const locator = el.querySelector<HTMLInputElement>('#new-citation-locator')!;
    locator.value = 'line 13';
    locator.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    save().click();
    const post = http.expectOne('/api/citations');
    expect(post.request.body).toEqual({ sourceId: 's1', citation: { locator: 'line 13' }, names: [] });
  });
});

describe('closing NewCitationDialog', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
    hostConfirmations();
  });

  afterEach(() => clearOverlays());

  it('asks before closing once a source is picked or added, not while its title is searched', async () => {
    const openNew = async () => {
      const context: NewCitationContext = { sourceText: '', people: [{ id: 'p1', name: 'Anna Lindqvist' }] };
      openEditDialog(TestBed.inject(HlmDialogService), NewCitationDialog, context, () => {});
      await dialogDrawn('app-new-citation-dialog');
    };
    const search = async (title: string, found: string[]) => {
      typeInto('app-new-citation-dialog app-typeahead input', title);
      TestBed.tick();
      const request = await vi.waitFor(() => http.expectOne(`/api/search?q=${encodeURIComponent(title)}&kind=source`));
      request.flush({
        kind: 'source',
        truncated: false,
        results: found.map((name, i) => ({ id: `s${i}`, sex: null, lifeStatus: null, parentPlaceId: null, untrusted: { nameAsWritten: name, writtenAs: null, writtenInSourceTitle: null } })),
      });
      TestBed.tick();
    };
    const option = () => Array.from(document.body.querySelectorAll<HTMLElement>('[role="option"]'));

    await openNew();
    await search('Ellis', ['Ellis Island manifests']);
    cancelDialog('app-new-citation-dialog');
    await dialogGone('app-new-citation-dialog');

    await openNew();
    await search('Ellis', ['Ellis Island manifests']);
    option()[0].click();
    TestBed.tick();
    cancelDialog('app-new-citation-dialog');
    await answerDiscardQuestion('Discard');
    await dialogGone('app-new-citation-dialog');

    await openNew();
    await search('Gävle marriages', []);
    option().at(-1)!.click();
    TestBed.tick();
    cancelDialog('app-new-citation-dialog');
    await answerDiscardQuestion('Discard');
    await dialogGone('app-new-citation-dialog');
    http.expectNone('/api/citations');
  });
});
