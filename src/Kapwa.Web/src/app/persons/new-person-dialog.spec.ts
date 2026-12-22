import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Component } from '@angular/core';
import { Router, provideRouter } from '@angular/router';
import { NewRecords } from '../edit/new-records';
import { clearOverlays, dialogDrawn, findButton, typeInto } from '../testing/dialog';

@Component({ template: '' })
class Stub {}

describe('NewPersonDialog', () => {
  let http: HttpTestingController;

  const dialog = () => document.body.querySelector<HTMLElement>('app-new-person-dialog');
  const submit = () => dialog()!.querySelector<HTMLButtonElement>('button[type="submit"]')!;

  beforeEach(async () => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([{ path: 'persons/:personId', component: Stub }])],
    });
    http = TestBed.inject(HttpTestingController);
    TestBed.inject(NewRecords).create('persons');
    await dialogDrawn('app-new-person-dialog');
  });

  afterEach(() => clearOverlays());

  function choose(selector: string, value: string): void {
    const select = dialog()!.querySelector<HTMLSelectElement>(selector)!;
    select.value = value;
    select.dispatchEvent(new Event('change'));
  }

  function fillAndSave(): void {
    typeInto('#person-name-as-written', 'Ana Reyes');
    findButton(dialog()!, 'Add part')!.click();
    TestBed.tick();
    choose('#person-part-type-0', 'given');
    typeInto('input[aria-label="Part value"]', 'Ana');
    choose('#person-sex', 'female');
    submit().click();
    TestBed.tick();
  }

  it('creates the person, closes and opens their page', async () => {
    fillAndSave();
    const post = http.expectOne('/api/persons');
    expect(post.request.method).toBe('POST');
    expect(post.request.body).toEqual({
      nameAsWritten: 'Ana Reyes',
      sex: 'female',
      nameParts: [{ type: 'given', value: 'Ana' }],
    });
    expect(submit().disabled).toBe(true);
    post.flush({ id: 'p9' });
    await vi.waitFor(() => expect(TestBed.inject(Router).url).toBe('/persons/p9'));
    await vi.waitFor(() => expect(dialog()).toBeNull());
  });

  it('sends the notes typed, trimmed, with the new person', () => {
    typeInto('#person-notes', '  Seen in the 1903 census  ');
    fillAndSave();
    expect(http.expectOne('/api/persons').request.body).toEqual({
      nameAsWritten: 'Ana Reyes',
      sex: 'female',
      nameParts: [{ type: 'given', value: 'Ana' }],
      notes: 'Seen in the 1903 census',
    });
  });

  it("shows the server's message when the person is refused", () => {
    fillAndSave();
    http
      .expectOne('/api/persons')
      .flush({ code: 'unknown_sex', message: 'No such sex.' }, { status: 400, statusText: 'Bad Request' });
    TestBed.tick();
    expect(dialog()!.querySelector('[hlmAlert]')?.textContent).toContain('No such sex.');
    expect(submit().disabled).toBe(false);
  });

  it('sends no request while the name is blank', () => {
    submit().click();
    TestBed.tick();
    http.expectNone('/api/persons');
    expect(dialog()!.textContent).toContain('Enter the name as written.');
  });

  it('closes without a request on Cancel', async () => {
    findButton(dialog()!, 'Cancel')!.click();
    await vi.waitFor(() => expect(dialog()).toBeNull());
    http.expectNone('/api/persons');
    expect(TestBed.inject(Router).url).toBe('/');
  });
});
