import { Component, computed, input } from '@angular/core';
import { label, lifeStatusLabel, sexLabel } from '../core/labels';
import { PersonView } from '../core/models';
import { familySearchUrl, identityLine, lifeLine } from './person-lines';

/** What the page says first about a person: when they lived and where they were born, whose child they were, their sex, derived life status (when the read carries one) and external IDs. */
@Component({
  selector: 'app-person-header',
  template: `
    @if (life(); as text) {
      <p class="life-line text-sm text-foreground">{{ text }}</p>
    }
    @if (identity(); as text) {
      <p class="identity text-sm text-muted-foreground">{{ text }}</p>
    }
    <p class="meta text-xs text-muted-foreground">
      {{ sexLabel(person().sex) }}@if (person().lifeStatus; as status) {{{ ' · ' }}<span
        class="mr-1 inline-block size-1.5 rounded-full align-middle"
        [class]="status.status === 'living' ? 'bg-emerald-500' : 'bg-muted-foreground/50'"
        aria-hidden="true"
      ></span>{{ lifeStatusLabel(status) }}}@for (id of person().externalIds; track $index) {{{ ' · ' }}@if (id.system === 'familysearch') {<a class="hover:underline" target="_blank" rel="noopener noreferrer" [href]="familySearchUrl(id.untrusted.value)">FamilySearch {{ id.untrusted.value }}</a>} @else {{{ label(id.system) }} {{ id.untrusted.value }}}}
    </p>
  `,
})
export class PersonHeader {
  readonly person = input.required<PersonView>();
  protected readonly sexLabel = sexLabel;
  protected readonly lifeStatusLabel = lifeStatusLabel;
  protected readonly label = label;
  protected readonly familySearchUrl = familySearchUrl;

  protected readonly life = computed(() => lifeLine(this.person()));
  protected readonly identity = computed(() => identityLine(this.person()));
}
