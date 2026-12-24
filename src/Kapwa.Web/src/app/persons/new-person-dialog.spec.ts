import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Component } from '@angular/core';
import { Router, provideRouter } from '@angular/router';
import { NewRecords } from '../edit/new-records';
import { answerDiscardQuestion, cancelDialog, clearOverlays, dialogDrawn, dialogGone, findButton, hostConfirmations, typeInto } from '../testing/dialog';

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
    typeInto('#person-name', 'Ana Reyes');
    typeInto('#person-given', 'Ana');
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

  it('fills the given names and surname only when the suggested split is taken', () => {
    typeInto('#person-name', 'Juan dela Cruz');
    TestBed.tick();
    const box = (id: string) => dialog()!.querySelector<HTMLInputElement>(id)!;
    expect(box('#person-given').value).toBe('');
    findButton(dialog()!, 'Use given names “Juan”, surname “dela Cruz”?')!.click();
    TestBed.tick();
    expect(box('#person-given').value).toBe('Juan');
    expect(box('#person-surname').value).toBe('dela Cruz');
    expect(dialog()!.querySelector('.suggestion')).toBeNull();
    submit().click();
    expect(http.expectOne('/api/persons').request.body).toEqual({
      nameAsWritten: 'Juan dela Cruz',
      sex: 'unknown',
      nameParts: [
        { type: 'given', value: 'Juan' },
        { type: 'surname', value: 'dela Cruz' },
      ],
    });
  });

  it('stops suggesting once a part is typed, and leaves the name type out', () => {
    typeInto('#person-name', 'Ana Reyes');
    TestBed.tick();
    expect(dialog()!.querySelector('.suggestion')).not.toBeNull();
    typeInto('#person-surname', 'Reyes');
    TestBed.tick();
    expect(dialog()!.querySelector('.suggestion')).toBeNull();
    expect(dialog()!.querySelector('#person-name-type')).toBeNull();
  });

  it('sends the parts in the order the name writes them, with a part added in a row', () => {
    typeInto('#person-name', 'Don Juan Cruz');
    typeInto('#person-given', 'Juan');
    typeInto('#person-surname', 'Cruz');
    findButton(dialog()!, 'Add part')!.click();
    TestBed.tick();
    choose('#person-part-type-0', 'title');
    typeInto('input[aria-label="Part value"]', 'Don');
    submit().click();
    expect(http.expectOne('/api/persons').request.body.nameParts.map((p: { type: string }) => p.type)).toEqual(['title', 'given', 'surname']);
  });

  it('sends no request while the name is blank', () => {
    submit().click();
    TestBed.tick();
    http.expectNone('/api/persons');
    expect(dialog()!.textContent).toContain('Enter a name.');
  });

  it('asks before discarding a surname typed without a name', async () => {
    hostConfirmations();
    typeInto('#person-surname', 'Reyes');
    cancelDialog('app-new-person-dialog');
    await answerDiscardQuestion('Keep editing');
    expect(dialog()).not.toBeNull();
    cancelDialog('app-new-person-dialog');
    await answerDiscardQuestion('Discard');
    await dialogGone('app-new-person-dialog');
    http.expectNone('/api/persons');
  });

  it('closes without a request on Cancel', async () => {
    findButton(dialog()!, 'Cancel')!.click();
    await vi.waitFor(() => expect(dialog()).toBeNull());
    http.expectNone('/api/persons');
    expect(TestBed.inject(Router).url).toBe('/');
  });
});
