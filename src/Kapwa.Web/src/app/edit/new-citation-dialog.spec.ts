import { DIALOG_DATA } from '@angular/cdk/dialog';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { BrnDialogRef } from '@spartan-ng/brain/dialog';
import { NewCitationContext, NewCitationDialog } from './new-citation-dialog';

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
    Array.from(el.querySelectorAll<HTMLElement>('[role="option"]')).find((o) => o.textContent?.trim() === 'New source')!.click();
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
      source: { id: 's9', holdings: [], untrusted: { title: 'Ellis Island manifests', notes: null, dateAsWritten: null } },
      recordDate: null,
      untrusted: { locator: 'line 12', notes: null },
      repositories: [],
      media: [],
      names: [{ id: 'n1', position: 0, untrusted: { nameAsWritten: 'Anna Lindqvist', description: null }, person: { personId: 'p1', sex: null, untrusted: { nameAsWritten: 'Anna Lindqvist' } } }],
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
      results: [{ id: 's5', sex: null, livingStatus: null, parentPlaceId: null, untrusted: { nameAsWritten: 'Gävle marriages', writtenAs: null, writtenInSourceTitle: null } }],
    });
    fixture.detectChanges();
    Array.from(el.querySelectorAll<HTMLElement>('[role="option"]')).find((o) => o.textContent?.trim() === 'Gävle marriages')!.click();
    fixture.detectChanges();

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
      source: { id: 's5', holdings: [], untrusted: { title: 'Gävle marriages', notes: null, dateAsWritten: null } },
      recordDate: null,
      untrusted: { locator: null, notes: null },
      repositories: [],
      media: [],
      names: [],
      cites: [],
    });
    expect(close).toHaveBeenCalledWith(expect.objectContaining({ citationId: 'c7' }));
  });
});
