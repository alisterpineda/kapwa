import { Component, input } from '@angular/core';

/**
 * A record's own notes in its page's side rail, under a Notes heading. It sits on the `section` it fills, so the rail's
 * sections stay its direct children.
 */
@Component({
  selector: 'section[appRailNotes]',
  host: { class: 'space-y-2', '[attr.aria-labelledby]': 'headingId()' },
  template: `
    <h2 [id]="headingId()" class="text-sm font-semibold">Notes</h2>
    <p class="notes whitespace-pre-line text-xs leading-relaxed text-muted-foreground">{{ notes() }}</p>
  `,
})
export class RailNotes {
  /** The heading's ID, unique on the page, which the section is labelled by. */
  readonly headingId = input.required<string>();
  readonly notes = input.required<string>();
}
