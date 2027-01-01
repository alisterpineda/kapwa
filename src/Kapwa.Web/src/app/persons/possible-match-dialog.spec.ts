import '../testing/layout';
import { DIALOG_DATA } from '@angular/cdk/dialog';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { BrnDialogRef } from '@spartan-ng/brain/dialog';
import { noContent, textOf } from '../testing/dialog';
import { possibleMatchView } from '../testing/person';
import { personBox, personHit, pickPerson } from '../testing/person-picker';
import { PossibleMatchContext, PossibleMatchDialog } from './possible-match-dialog';

describe('PossibleMatchDialog', () => {
  let http: HttpTestingController;
  const close = vi.fn();
  const maria = { personId: 'p1', personName: 'Maria Santos' };
  const cruz = { personId: 'p2', sex: 'female', untrusted: { nameAsWritten: 'Maria Cruz' } };

  function create(context: PossibleMatchContext) {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: DIALOG_DATA, useValue: context },
        { provide: BrnDialogRef, useValue: { close } },
      ],
    });
    http = TestBed.inject(HttpTestingController);
    const fixture = TestBed.createComponent(PossibleMatchDialog);
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    const status = el.querySelector<HTMLSelectElement>('#possible-match-status')!;
    const notes = el.querySelector<HTMLTextAreaElement>('#possible-match-notes')!;
    const save = () => {
      el.querySelector<HTMLButtonElement>('button[type="submit"]')!.click();
      fixture.detectChanges();
    };
    const set = (field: HTMLSelectElement | HTMLTextAreaElement, value: string) => {
      field.value = value;
      field.dispatchEvent(new Event(field === status ? 'change' : 'input'));
      fixture.detectChanges();
    };
    return { fixture, el, status, notes, save, set };
  }

  beforeEach(() => close.mockReset());
  afterEach(() => http.verify());

  it('records whom the person may be', async () => {
    const { el, status, notes, save, set } = create(maria);
    expect(Array.from(status.options).map(textOf)).toEqual(['Open', 'Disproven']);
    save();
    http.expectNone('/api/persons/p1/possible-matches');
    expect(el.textContent).toContain('Choose a person in the tree.');

    await pickPerson(http, el, 'maria', personHit('p2', 'Maria Cruz'));
    set(notes, '  Same age and village.  ');
    save();
    const post = http.expectOne('/api/persons/p1/possible-matches');
    expect(post.request.method).toBe('POST');
    expect(post.request.body).toEqual({ otherPersonId: 'p2', status: null, notes: 'Same age and village.' });
    post.flush({ id: 'm1' });
    expect(close).toHaveBeenCalledWith(true);
  });

  it('changes its status and notes', () => {
    const match = possibleMatchView('m1', cruz, { untrusted: { notes: 'Same age.' } });
    const { el, status, notes, save, set } = create({ ...maria, match });
    expect(personBox(el)).toBeNull();
    expect(textOf(el.querySelector('.match-people')!)).toBe('Maria Santos and Maria Cruz');
    expect([status.value, notes.value]).toEqual(['', 'Same age.']);

    set(status, 'disproven');
    set(notes, '');
    save();
    const put = http.expectOne('/api/possible-matches/m1');
    expect(put.request.method).toBe('PUT');
    expect(put.request.body).toEqual({ status: 'disproven', notes: null });
    put.flush(null, noContent);
    expect(close).toHaveBeenCalledWith(true);
  });

  it('opens a disproven one again', () => {
    const match = possibleMatchView('m1', cruz, { status: 'disproven', followed: false });
    const { status, save, set } = create({ ...maria, match });
    expect(status.value).toBe('disproven');
    set(status, '');
    save();
    expect(http.expectOne('/api/possible-matches/m1').request.body).toEqual({ status: null, notes: null });
  });

  it('shows why it was refused', async () => {
    const { fixture, el, save } = create(maria);
    await pickPerson(http, el, 'maria', personHit('p2', 'Maria Cruz'));
    save();
    http
      .expectOne('/api/persons/p1/possible-matches')
      .flush(
        { code: 'possible_match_exists', message: 'These two people already have a possible match between them.' },
        { status: 400, statusText: 'Bad Request' },
      );
    fixture.detectChanges();
    expect(el.textContent).toContain('These two people already have a possible match between them.');
    expect(close).not.toHaveBeenCalled();
  });
});
