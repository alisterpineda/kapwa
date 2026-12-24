import { Component, computed, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { provideIcons } from '@ng-icons/core';
import { lucideSearchX } from '@ng-icons/lucide';
import { HlmButton } from '@spartan-ng/helm/button';
import { PageNotice } from './page-notice';
import { recordKinds } from './record-kinds';

/** What each kind of record is called here, and what may have become of one that is not there. Only people and places are merged. */
const missing = {
  persons: { noun: 'person', words: 'They may have been deleted or merged.' },
  places: { noun: 'place', words: 'It may have been deleted or merged.' },
  sources: { noun: 'source', words: 'It may have been deleted.' },
  repositories: { noun: 'repository', words: 'It may have been deleted.' },
  citations: { noun: 'citation', words: 'It may have been deleted.' },
  memos: { noun: 'memo', words: 'It may have been deleted.' },
} as const;

/** What a page shows in place of a record the tree does not have, with the way to the list of its kind. */
@Component({
  selector: 'app-missing-record',
  imports: [RouterLink, HlmButton, PageNotice],
  providers: [provideIcons({ lucideSearchX })],
  host: { class: 'block' },
  template: `
    <app-page-notice icon="lucideSearchX" [heading]="'No such ' + record().noun" [text]="record().words">
      <a hlmBtn variant="outline" size="sm" [routerLink]="list().path">See all {{ list().label.toLowerCase() }}</a>
    </app-page-notice>
  `,
})
export class MissingRecord {
  readonly kind = input.required<keyof typeof missing>();

  protected readonly record = computed(() => missing[this.kind()]);
  protected readonly list = computed(() => recordKinds[this.kind()]);
}
