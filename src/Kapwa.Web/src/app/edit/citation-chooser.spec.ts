import '../testing/layout';
import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { CitationLinkView, CitationListItem, SearchHit } from '../core/models';
import { CitationChooser } from './citation-chooser';

function item(id: string, title: string, locator: string, names: string[], personIds: string[] = []): CitationListItem {
  return {
    citationId: id,
    sourceId: `s-${id}`,
    isPrivate: false,
    createdAt: '2026-01-01T00:00:00Z',
    date: null,
    personIds,
    untrusted: { sourceTitle: title, locator, names },
  };
}

function source(id: string, title: string): SearchHit {
  return { id, sex: null, lifeStatus: null, parentPlaceId: null, untrusted: { nameAsWritten: title, writtenAs: null, writtenInSourceTitle: null } };
}

const anna = { id: 'p1', name: 'Anna Lindqvist' };

describe('CitationChooser', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    vi.useFakeTimers();
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => {
    http.verify();
    vi.useRealTimers();
  });

  function create(people = [anna]) {
    const fixture = TestBed.createComponent(CitationChooser);
    fixture.componentRef.setInput('people', people);
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    const box = () => el.querySelector<HTMLInputElement>('input[role="combobox"]')!;
    // The list floats in an overlay on the page, not inside the chooser.
    const options = () => Array.from(document.body.querySelectorAll<HTMLElement>('[role="option"]'));
    /** Answers the source search for the text, which runs beside the citation search. */
    const answerSources = (text: string, sources: SearchHit[] = []) =>
      http
        .expectOne(`/api/search?q=${encodeURIComponent(text)}&kind=source&limit=3`)
        .flush({ kind: 'source', truncated: false, results: sources });
    const typeIn = (text: string, sources: SearchHit[] = []) => {
      box().value = text;
      box().dispatchEvent(new Event('input'));
      vi.advanceTimersByTime(250);
      answerSources(text, sources);
      fixture.detectChanges();
    };
    return { fixture, chooser: fixture.componentInstance, el, box, options, typeIn, answerSources };
  }

  it('offers the citations that name the person and the newest ones before anything is typed', () => {
    const { fixture, el, box, options } = create();
    expect(el.querySelector(`label[for="${box().id}"]`)?.textContent?.trim()).toBe('Citations');

    box().dispatchEvent(new FocusEvent('focusin', { bubbles: true }));
    http.expectOne('/api/citations?limit=5&personId=p1').flush({ truncated: false, results: [item('c1', 'Uppsala births', 'p. 42', ['Anna Lindqvist'], ['p1'])] });
    http.expectOne('/api/citations?limit=5').flush({
      truncated: false,
      results: [item('c2', 'Gävle marriages', 'vol. 3', ['Karl Berg']), item('c1', 'Uppsala births', 'p. 42', ['Anna Lindqvist'], ['p1'])],
    });
    fixture.detectChanges();

    const headings = Array.from(document.body.querySelectorAll('[data-slot="autocomplete-label"]')).map((h) => h.textContent?.trim());
    expect(headings).toEqual(['Names Anna Lindqvist', 'Recent']);
    // The citation in both lists is offered once, under the person.
    expect(options().map((o) => o.textContent?.trim().split(' · ')[0])).toEqual(['Uppsala births', 'Gävle marriages', 'New citation…']);
    expect(options()[0].textContent).toContain('names Anna Lindqvist');
    expect(options()[1].textContent).not.toContain('names');

    // Focusing again asks nothing more.
    box().dispatchEvent(new FocusEvent('focusin', { bubbles: true }));
  });

  it('starts from the citations its links cite and gives back only what was changed', () => {
    const { fixture, chooser, el, options, typeIn } = create();
    const link = (id: string, citationId: string, title: string): CitationLinkView => ({
      citationLinkId: id,
      citationId,
      sourceId: `s-${citationId}`,
      personIds: ['p1'],
      untrusted: { sourceTitle: title, names: ['Anna Lindqvist'] },
    });
    fixture.componentRef.setInput('links', [link('l1', 'c1', 'Uppsala births'), link('l2', 'c2', 'Gävle marriages'), link('l3', 'c1', 'Uppsala births')]);
    fixture.detectChanges();
    const chosen = () => Array.from(el.querySelectorAll('[data-chosen-citation]')).map((c) => c.getAttribute('data-chosen-citation'));
    expect(chosen()).toEqual(['c1', 'c2']);
    expect(chooser.changes()).toEqual({ addCitations: [], removeCitationLinkIds: [] });

    el.querySelector<HTMLButtonElement>('[data-chosen-citation="c2"] button[aria-label="Remove Gävle marriages"]')!.click();
    typeIn('Visby');
    http.expectOne('/api/citations?q=Visby&limit=8').flush({ truncated: false, results: [item('c3', 'Visby deaths', 'f. 9', [])] });
    fixture.detectChanges();
    options()[0].click();
    fixture.detectChanges();
    expect(chosen()).toEqual(['c1', 'c3']);
    expect(chooser.changes()).toEqual({ addCitations: [{ citationId: 'c3' }], removeCitationLinkIds: ['l2'] });
  });

  it('keeps several citations, offers none twice, and lets each be removed', () => {
    const { fixture, chooser, el, options, typeIn } = create();
    expect(chooser.value()).toEqual([]);

    typeIn('Uppsala');
    http.expectOne('/api/citations?q=Uppsala&limit=8').flush({
      truncated: false,
      results: [item('c2', 'Uppsala census', 'sheet 14', ['Karl Berg']), item('c1', 'Uppsala births', 'p. 42', ['Anna Lindqvist'], ['p1'])],
    });
    fixture.detectChanges();
    // The citation that names the person comes first.
    expect(options().map((o) => o.textContent?.trim().split(' · ')[0])).toEqual(['Uppsala births', 'Uppsala census', 'New citation…']);
    options()[0].click();
    fixture.detectChanges();
    expect(chooser.value()).toEqual([{ citationId: 'c1' }]);
    expect(el.querySelectorAll('[data-chosen-citation]').length).toBe(1);

    typeIn('Uppsala');
    http.expectOne('/api/citations?q=Uppsala&limit=8').flush({
      truncated: false,
      results: [item('c2', 'Uppsala census', 'sheet 14', ['Karl Berg']), item('c1', 'Uppsala births', 'p. 42', ['Anna Lindqvist'], ['p1'])],
    });
    fixture.detectChanges();
    expect(options().map((o) => o.textContent?.trim().split(' · ')[0])).toEqual(['Uppsala census', 'New citation…']);
    options()[0].click();
    fixture.detectChanges();
    expect(chooser.value()).toEqual([{ citationId: 'c1' }, { citationId: 'c2' }]);
    expect(el.querySelectorAll('[data-chosen-citation]').length).toBe(2);

    el.querySelector<HTMLButtonElement>('button[aria-label="Remove Uppsala births"]')!.click();
    fixture.detectChanges();
    expect(chooser.value()).toEqual([{ citationId: 'c2' }]);
  });

  it('chooses the top result with Enter once the search answers, not the New citation row', async () => {
    const { fixture, chooser, box, typeIn } = create();
    typeIn('census');
    http.expectOne('/api/citations?q=census&limit=8').flush({ truncated: false, results: [item('c2', 'Uppsala census', 'sheet 14', ['Karl Berg'])] });
    fixture.detectChanges();
    await fixture.whenStable();
    box().dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', bubbles: true }));
    fixture.detectChanges();
    expect(chooser.value()).toEqual([{ citationId: 'c2' }]);
  });

  it('offers nothing to choose while a new search has not answered the text', async () => {
    const { fixture, chooser, box, options, answerSources } = create();
    const enter = () => {
      box().dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', bubbles: true }));
      fixture.detectChanges();
    };
    const typeIn = (text: string) => {
      box().value = text;
      box().dispatchEvent(new Event('input'));
      fixture.detectChanges();
    };

    typeIn('Uppsala');
    vi.advanceTimersByTime(250);
    http.expectOne('/api/citations?q=Uppsala&limit=8').flush({ truncated: false, results: [item('c1', 'Uppsala births', 'p. 42', [], ['p1'])] });
    answerSources('Uppsala');
    fixture.detectChanges();
    await fixture.whenStable();

    // The last search's hit is not offered, nor New citation, until the search for the new text answers.
    typeIn('Uppsala marriages');
    expect(options()).toEqual([]);
    enter();
    expect(chooser.value()).toEqual([]);

    vi.advanceTimersByTime(250);
    http.expectOne('/api/citations?q=Uppsala%20marriages&limit=8').flush({ truncated: false, results: [item('c3', 'Uppsala marriages', 'vol. 1', [])] });
    // The citation search has answered, the source search not yet: still nothing to choose.
    fixture.detectChanges();
    expect(options()).toEqual([]);
    answerSources('Uppsala marriages');
    fixture.detectChanges();
    await fixture.whenStable();
    box().dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowDown', bubbles: true }));
    fixture.detectChanges();
    expect(options().map((o) => o.textContent?.trim().split(' · ')[0])).toEqual(['Uppsala marriages', 'New citation…']);
  });

  it('says when a chosen citation does not name the person and adds them to it', () => {
    const { fixture, el, options, typeIn } = create();
    typeIn('census');
    http.expectOne('/api/citations?q=census&limit=8').flush({ truncated: false, results: [item('c2', 'Uppsala census', 'sheet 14', ['Karl Berg'])] });
    fixture.detectChanges();
    options()[0].click();
    fixture.detectChanges();

    const card = () => el.querySelector('[data-chosen-citation]')!;
    expect(card().textContent).toContain("This citation doesn't name Anna Lindqvist.");
    Array.from(card().querySelectorAll('button')).find((b) => b.textContent?.trim() === 'Add Anna Lindqvist to it')!.click();
    const post = http.expectOne('/api/citations/c2/names');
    expect(post.request.body).toEqual({ nameAsWritten: 'Anna Lindqvist', notes: null, personId: 'p1' });
    post.flush({ id: 'n9', personId: 'p1' });
    fixture.detectChanges();
    expect(card().textContent).not.toContain("doesn't name");
    expect(card().textContent).toContain('Karl Berg, Anna Lindqvist');
  });

  it('offers a new citation when nothing matches', () => {
    const { fixture, el, options, typeIn } = create();
    typeIn('ellis island');
    http.expectOne('/api/citations?q=ellis%20island&limit=8').flush({ truncated: false, results: [] });
    fixture.detectChanges();
    expect(document.body.querySelector('[role="listbox"]')!.textContent).toContain('No citations match.');
    expect(options().map((o) => o.textContent?.trim())).toEqual(['New citation…']);
  });

  it('still offers the citations found and New citation when the source search fails', () => {
    const { fixture, el, box, options } = create();
    box().value = 'Uppsala';
    box().dispatchEvent(new Event('input'));
    vi.advanceTimersByTime(250);
    http.expectOne('/api/citations?q=Uppsala&limit=8').flush({ truncated: false, results: [item('c1', 'Uppsala births', 'p. 42', [], ['p1'])] });
    http.expectOne('/api/search?q=Uppsala&kind=source&limit=3').flush({ message: 'Down' }, { status: 503, statusText: 'Service Unavailable' });
    fixture.detectChanges();
    expect(options().map((o) => o.textContent?.trim().split(' · ')[0])).toEqual(['Uppsala births', 'New citation…']);
    expect(el.querySelector('[role="alert"]')!.textContent).toContain('The search failed.');
  });

  it('takes back the failure once the suggestions load', () => {
    const { fixture, el, box } = create();
    const focus = () => box().dispatchEvent(new FocusEvent('focusin', { bubbles: true }));
    focus();
    http.expectOne('/api/citations?limit=5&personId=p1').flush({ message: 'Down' }, { status: 503, statusText: 'Service Unavailable' });
    http.expectOne('/api/citations?limit=5');
    fixture.detectChanges();
    expect(el.querySelector('[role="alert"]')?.textContent).toContain('The search failed.');

    focus();
    http.expectOne('/api/citations?limit=5&personId=p1').flush({ truncated: false, results: [] });
    http.expectOne('/api/citations?limit=5').flush({ truncated: false, results: [] });
    fixture.detectChanges();
    expect(el.querySelector('[role="alert"]')).toBeNull();
  });

  it('offers a new citation in each source whose title matches, and opens it with the source chosen', () => {
    const { fixture, options, typeIn } = create();
    typeIn('ellis', [source('s1', 'Ellis Island manifests')]);
    http.expectOne('/api/citations?q=ellis&limit=8').flush({ truncated: false, results: [item('c1', 'Ellis Island manifests', 'line 12', ['María Alagon'])] });
    fixture.detectChanges();
    expect(options().map((o) => o.textContent?.trim().replace(/\s+/g, ' '))).toEqual([
      'Ellis Island manifests · line 12María Alagon',
      'New citation in Ellis Island manifests',
      'New citation in another source…',
    ]);

    options()[1].click();
    fixture.detectChanges();
    const dialog = document.body.querySelector('app-new-citation-dialog')!;
    expect(dialog.querySelector('[data-chosen-source]')!.textContent).toContain('Ellis Island manifests');
    expect(dialog.querySelector('app-typeahead')).toBeNull();
  });
});
