import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { PersonPicker } from './person-picker';

describe('PersonPicker', () => {
  it('offers the persons a search finds and a new person', async () => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    const http = TestBed.inject(HttpTestingController);
    const fixture = TestBed.createComponent(PersonPicker);
    const picker = fixture.componentInstance;
    const el = fixture.nativeElement as HTMLElement;
    fixture.detectChanges();
    expect(picker.value()).toBeNull();

    const box = el.querySelector<HTMLInputElement>('#person-picker-search')!;
    box.value = 'alag';
    box.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter' }));
    const request = http.expectOne('/api/search?q=alag&kind=person');
    request.flush({
      kind: 'person',
      truncated: false,
      results: ['p1', 'p2'].map((id, i) => ({
        id,
        sex: 'male',
        livingStatus: null,
        parentPlaceId: null,
        untrusted: { nameAsWritten: `Alag ${i}`, writtenAs: null, writtenInSourceTitle: null },
      })),
    });
    fixture.detectChanges();

    const hits = el.querySelectorAll<HTMLButtonElement>('button.hit');
    expect(hits.length).toBe(2);
    hits[1].click();
    expect(picker.value()).toEqual({ personId: 'p2' });

    Array.from(el.querySelectorAll('button')).find((b) => b.textContent?.trim() === 'New person')!.click();
    fixture.detectChanges();
    expect(picker.value()).toBeNull();
    const name = el.querySelector<HTMLInputElement>('#person-name-as-written')!;
    name.value = 'Jose Cruz';
    name.dispatchEvent(new Event('input'));
    expect(picker.value()).toMatchObject({ person: { nameAsWritten: 'Jose Cruz' } });
    http.verify();
  });
});
