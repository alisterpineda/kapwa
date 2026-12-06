import { Component, computed, input } from '@angular/core';
import { label, livingLabel, sexLabel } from '../core/labels';
import { PersonView } from '../core/models';
import { familySearchUrl, identityParts, lifeLine } from './person-lines';

/** What the page says first about a person: when they lived, if any life date is known, who they were, their sex, living status and external IDs. */
@Component({
  selector: 'app-person-header',
  template: `
    @if (life(); as text) {
      <p class="life-line text-lg">{{ text }}</p>
    }
    @if (identity(); as text) {
      <p class="identity">{{ text }}</p>
    }
    <p class="meta text-sm text-muted-foreground">
      {{ sexLabel(person().sex) }} · {{ livingLabel(person().livingStatus) }}@for (id of person().externalIds; track $index) {{{ ' · ' }}@if (id.system === 'familysearch') {<a class="hover:underline" target="_blank" rel="noopener noreferrer" [href]="familySearchUrl(id.untrusted.value)">FamilySearch {{ id.untrusted.value }}</a>} @else {{{ label(id.system) }} {{ id.untrusted.value }}}}
    </p>
  `,
})
export class PersonHeader {
  readonly person = input.required<PersonView>();
  protected readonly sexLabel = sexLabel;
  protected readonly livingLabel = livingLabel;
  protected readonly label = label;
  protected readonly familySearchUrl = familySearchUrl;

  protected readonly life = computed(() => lifeLine(this.person()));
  /** Who the person was, its first letter in upper case: it may open the header when no life dates are known. */
  protected readonly identity = computed(() => {
    const text = identityParts(this.person()).join(' · ');
    return text.charAt(0).toUpperCase() + text.slice(1);
  });
}
