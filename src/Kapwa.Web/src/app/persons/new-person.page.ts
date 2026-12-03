import { Component, inject, signal, viewChild } from '@angular/core';
import { Router } from '@angular/router';
import { HlmAlert } from '@spartan-ng/helm/alert';
import { HlmButton } from '@spartan-ng/helm/button';
import { EditService, writeMessage } from '../core/edit.service';
import { PersonForm } from '../edit/person-form';

/** The page that creates a person, and then opens their page. */
@Component({
  imports: [PersonForm, HlmAlert, HlmButton],
  template: `
    <h1 class="mb-4 text-2xl font-semibold">New person</h1>
    <form class="grid max-w-xl gap-6" novalidate (submit)="save($event)">
      <app-person-form />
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

  protected readonly saving = signal(false);
  protected readonly message = signal<string | null>(null);

  protected save(event: Event): void {
    event.preventDefault();
    const person = this.form().value();
    if (!person || this.saving()) {
      return;
    }
    this.message.set(null);
    this.saving.set(true);
    this.edits.createPerson(person).subscribe({
      next: ({ id }) => {
        void this.router.navigate(['/persons', id]);
      },
      error: (error: unknown) => {
        this.message.set(writeMessage(error));
        this.saving.set(false);
      },
    });
  }
}
