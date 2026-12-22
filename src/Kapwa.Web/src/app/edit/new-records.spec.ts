import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { clearOverlays, dialogDrawn, typeInto } from '../testing/dialog';
import { CreatedInDialog, NewRecords } from './new-records';

@Component({ template: '' })
class Stub {}

describe('NewRecords', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([{ path: ':kind/:id', component: Stub }])],
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => clearOverlays());

  const cases: [CreatedInDialog, string, string, string][] = [
    ['places', 'app-place-dialog', '#place-name', 'Enter a name.'],
    ['sources', 'app-source-dialog', '#source-title', 'Enter a title.'],
    ['repositories', 'app-repository-dialog', '#repository-name', 'Enter a name.'],
  ];

  for (const [kind, dialog, field, blank] of cases) {
    it(`flags a blank field, then creates and opens a record of ${kind}`, async () => {
      TestBed.inject(NewRecords).create(kind);
      await dialogDrawn(dialog);
      const submit = document.body.querySelector<HTMLButtonElement>(`${dialog} button[type="submit"]`)!;

      submit.click();
      TestBed.tick();
      http.expectNone(`/api/${kind}`);
      expect(document.body.querySelector(`${dialog} hlm-field-error`)!.textContent).toContain(blank);
      expect(document.body.querySelector(`${dialog} [hlmAlert]`)).toBeNull();

      typeInto(field, 'Something new');
      submit.click();
      http.expectOne(`/api/${kind}`).flush({ id: 'n1' });
      await vi.waitFor(() => expect(TestBed.inject(Router).url).toBe(`/${kind}/n1`));
    });
  }
});
