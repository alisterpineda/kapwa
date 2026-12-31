import { Component, input } from '@angular/core';
import { RouterLink } from '@angular/router';

/** A person's name as a link to their page, with a muted line beneath that tells them apart. */
@Component({
  selector: 'app-linked-person',
  imports: [RouterLink],
  host: { class: 'block min-w-0 text-sm wrap-anywhere' },
  template: `
    <a class="font-medium no-underline underline-offset-4 hover:underline" [routerLink]="['/persons', personId()]">{{ name() }}</a>
    @if (details(); as line) {
      <div class="text-muted-foreground">{{ line }}</div>
    }
  `,
})
export class LinkedPerson {
  readonly personId = input.required<string>();
  readonly name = input.required<string>();
  /** What is known of the person, or null to draw no line. */
  readonly details = input<string | null>(null);
}
