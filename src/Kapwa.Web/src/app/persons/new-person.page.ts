import { Component, inject, viewChild } from '@angular/core';
import { Router } from '@angular/router';
import { HlmAlert } from '@spartan-ng/helm/alert';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmFieldGroup } from '@spartan-ng/helm/field';
import { EditService } from '../core/edit.service';
import { PersonForm, PersonNotesField } from '../edit/person-form';
import { SaveState } from '../edit/save-state';

/** The page that creates a person, with notes on them if any are given, and then opens their page. */
@Component({
  imports: [PersonForm, PersonNotesField, HlmAlert, HlmButton, HlmFieldGroup],
  template: `
    <h1 class="mb-4 text-2xl font-semibold">New person</h1>
    <form hlmFieldGroup class="max-w-xl" novalidate (submit)="save($event)">
      <app-person-form />
      <app-person-notes-field />
      @if (message(); as text) {
        <div hlmAlert variant="destructive" role="alert">{{ text }}</div>
      }
      <div>
        <button hlmBtn type="submit" [disabled]="saving()">Save</button>
      </div>
    </form>
  `,
})
export class NewPersonPage {
  private readonly edits = inject(EditService);
  private readonly router = inject(Router);
  private readonly form = viewChild.required(PersonForm);
  private readonly notesField = viewChild.required(PersonNotesField);

  private readonly write = new SaveState();
  protected readonly saving = this.write.saving;
  protected readonly message = this.write.message;

  protected save(event: Event): void {
    event.preventDefault();
    const person = this.form().value();
    if (!person) {
      return;
    }
    const notes = this.notesField().value();
    this.write.run(
      this.edits.createPerson({ ...person, ...(notes ? { notes } : {}) }),
      ({ id }) => void this.router.navigate(['/persons', id]),
    );
  }
}
