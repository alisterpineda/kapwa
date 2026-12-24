import '../testing/layout';
import { DIALOG_DATA } from '@angular/cdk/dialog';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { BrnDialogRef } from '@spartan-ng/brain/dialog';
import { AssociationContext, AssociationDialog } from './association-dialog';

describe('AssociationDialog', () => {
  let http: HttpTestingController;
  const close = vi.fn();

  function create(context: AssociationContext) {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: DIALOG_DATA, useValue: context },
        { provide: BrnDialogRef, useValue: { close } },
      ],
    });
    http = TestBed.inject(HttpTestingController);
    const fixture = TestBed.createComponent(AssociationDialog);
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    const save = () => Array.from(el.querySelectorAll<HTMLButtonElement>('button')).find((b) => b.textContent?.trim() === 'Save')!;
    const sides = () => Array.from(el.querySelectorAll('fieldset label')).map((l) => l.textContent?.trim());
    const role = (value: string) => {
      const select = el.querySelector<HTMLSelectElement>('#association-role')!;
      select.value = value;
      select.dispatchEvent(new Event('change'));
      fixture.detectChanges();
    };
    return { fixture, el, save, sides, role };
  }

  // Finds Juan Cruz with the person picker and chooses him.
  function chooseJuan(fixture: { detectChanges(): void }, el: HTMLElement) {
    const box = el.querySelector<HTMLInputElement>('#person-picker-search')!;
    box.value = 'juan';
    box.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter' }));
    http.expectOne('/api/search?q=juan&kind=person').flush({
      kind: 'person',
      truncated: false,
      results: [
        {
          id: 'p2',
          sex: 'male',
          lifeStatus: null,
          parentPlaceId: null,
          untrusted: { nameAsWritten: 'Juan Cruz', writtenAs: null, writtenInSourceTitle: null },
        },
      ],
    });
    fixture.detectChanges();
    el.querySelector<HTMLButtonElement>('button.hit')!.click();
    fixture.detectChanges();
  }

  beforeEach(() => close.mockReset());
  afterEach(() => http.verify());

  it('asks for a role before it saves a new association', () => {
    const { fixture, el, save, sides, role } = create({ personId: 'p1', personName: 'Maria Santos' });
    chooseJuan(fixture, el);
    const select = el.querySelector<HTMLSelectElement>('#association-role')!;
    expect(select.value).toBe('');
    expect(select.selectedOptions[0].textContent!.trim()).toBe('Choose a role');

    save().click();
    fixture.detectChanges();
    http.expectNone('/api/persons/p1/associations');
    expect(el.textContent).toContain('Choose a role.');
    expect(sides()).toEqual([]);

    role('friend');
    expect(el.textContent).not.toContain('Choose a role.');
    save().click();
    const post = http.expectOne('/api/persons/p1/associations');
    expect(post.request.body).toEqual({ toPersonId: 'p2', role: 'friend' });
  });

  it('asks no side for a role that reads the same both ways and means the same from either person', () => {
    const { fixture, el, save, sides, role } = create({ personId: 'p1', personName: 'Maria Santos' });
    chooseJuan(fixture, el);
    role('friend');
    expect(sides()).toEqual([]);

    save().click();
    const post = http.expectOne('/api/persons/p1/associations');
    expect(post.request.body).toEqual({ toPersonId: 'p2', role: 'friend' });
  });

  it('asks which of the two held an other association, and saves it the way chosen', () => {
    const { fixture, el, save, sides, role } = create({ personId: 'p1', personName: 'Maria Santos' });
    chooseJuan(fixture, el);
    role('other');
    expect(sides()).toEqual(['Associated with Juan Cruz (held by this person)', 'Associated with Juan Cruz (held by them)']);

    el.querySelector<HTMLElement>('#association-side-about')!.click();
    fixture.detectChanges();
    save().click();
    const post = http.expectOne('/api/persons/p2/associations');
    expect(post.request.body).toEqual({ toPersonId: 'p1', role: 'other' });
  });

  it('asks the side of a role whose words differ by side without adding who held it', () => {
    const { fixture, el, sides, role } = create({ personId: 'p1', personName: 'Maria Santos' });
    chooseJuan(fixture, el);
    role('employer');
    expect(sides()).toEqual(['Employer of Juan Cruz', 'Employed by Juan Cruz']);
  });
});
