import '../testing/layout';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TreePersonView } from '../core/models';
import { clearOverlays, commandItems, textOf } from '../testing/dialog';
import { personHit } from '../testing/person-picker';
import { personInSlot, personSlots, slotSearchBox } from '../testing/person-slot';
import { PersonSlot } from './person-slot';

const ana: TreePersonView = {
  personId: 'p1',
  sex: 'female',
  untrusted: { nameAsWritten: 'Ana Cruz' },
  life: { birth: { sortDate: '1990-01-01', year: 1990 } as never, death: null },
};

describe('PersonSlot', () => {
  let http: HttpTestingController;
  let fixture: ComponentFixture<PersonSlot>;
  let cleared: number;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => clearOverlays());

  async function draw(): Promise<void> {
    await fixture.whenStable();
    fixture.detectChanges();
  }

  const slot = () => fixture.nativeElement as HTMLElement;
  const offered = () => commandItems().map(textOf);

  /** Draws a slot with the person in it and opens its list. */
  async function openWith(person: TreePersonView | null, more: Record<string, unknown> = {}): Promise<void> {
    cleared = 0;
    fixture = TestBed.createComponent(PersonSlot);
    for (const [name, value] of Object.entries({ person, label: 'Person of maria', ...more })) {
      fixture.componentRef.setInput(name, value);
    }
    fixture.componentInstance.cleared.subscribe(() => cleared++);
    await draw();
    await personSlots(http, draw).open(slot());
  }

  async function type(text: string): Promise<void> {
    const box = slotSearchBox();
    box.value = text;
    box.dispatchEvent(new Event('input'));
    await draw();
  }

  async function press(key: string, keyCode: number): Promise<void> {
    slotSearchBox().dispatchEvent(new KeyboardEvent('keydown', { key, keyCode, bubbles: true }));
    await draw();
  }

  it('clears the person only when Clear is taken', async () => {
    await openWith(ana, { compact: true, clearable: true });
    const button = slot().querySelector('button.slot')!;
    expect(personInSlot(slot())).toBe('Ana Cruz');
    expect(textOf(button)).toContain('1990');
    expect(button.querySelector('app-person-avatar')).toBeNull();
    expect(offered()).toEqual(['Clear']);

    await press('Enter', 13);
    await type('B');
    await type('');
    expect(offered()).toEqual(['Clear']);
    await press('Enter', 13);
    expect(cleared).toBe(0);

    await personSlots(http, draw).search('Be', [personHit('p2', 'Ben Cruz')]);
    expect(offered()).toEqual(['Ben Cruz']);
    await type('');
    await press('ArrowDown', 40);
    await press('Enter', 13);
    expect(cleared).toBe(1);
    expect(offered()).toEqual([]);

    const { open, pick } = personSlots(http, draw);
    await open(slot());
    await pick('Clear');
    expect(cleared).toBe(2);
  });

  it('offers no Clear when nobody is there or it is not allowed', async () => {
    await openWith(null, { clearable: true });
    expect(slotSearchBox()).not.toBeNull();
    expect(offered()).toEqual([]);
    fixture.destroy();
    clearOverlays();

    await openWith(ana);
    expect(slotSearchBox()).not.toBeNull();
    expect(offered()).toEqual([]);
  });
});
