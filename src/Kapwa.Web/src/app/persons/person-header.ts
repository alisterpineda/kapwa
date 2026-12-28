import { Component, computed, inject, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { lifeStatusLabel, lifeStatusLooks, sexLabel } from '../core/labels';
import { PersonView } from '../core/models';
import { SessionService } from '../core/session.service';
import { lifeLine } from './person-lines';

/**
 * What the page says first about a person: on one line, when they lived and where they were born and what they are to
 * the user, then their sex and derived life status (when the read carries one). Their family is left to the page.
 */
@Component({
  selector: 'app-person-header',
  imports: [RouterLink],
  template: `
    @if (life() || kin()) {
      <p class="text-sm text-foreground">
        @if (life(); as text) {<span class="life-line">{{ text }}</span>}@if (kin(); as kin) {@if (life()) {{{ ' · ' }}}<span class="kin">{{ kin.text }}@if (kin.link) {{{ ' ' }}<a
          [routerLink]="['/persons', session.user()?.personId, 'relationship']"
          [queryParams]="{ to: person().id }"
        >{{ kin.link }}</a>}</span>}
      </p>
    }
    <p class="meta text-xs text-muted-foreground">
      {{ sexLabel(person().sex) }}@if (person().lifeStatus; as status) {{{ ' · ' }}<span
        class="mr-1 inline-block size-1.5 rounded-full align-middle"
        [class]="lifeStatusLooks[status.status].headerDot"
        aria-hidden="true"
      ></span>{{ lifeStatusLabel(status) }}}
    </p>
  `,
})
export class PersonHeader {
  readonly person = input.required<PersonView>();
  /** What the person is to the user: `text`, then the words in `link` leading to the page that shows how; null to say nothing. */
  readonly kin = input<{ text: string; link: string | null } | null>(null);
  protected readonly session = inject(SessionService);
  protected readonly sexLabel = sexLabel;
  protected readonly lifeStatusLabel = lifeStatusLabel;
  protected readonly lifeStatusLooks = lifeStatusLooks;

  protected readonly life = computed(() => lifeLine(this.person()));
}
