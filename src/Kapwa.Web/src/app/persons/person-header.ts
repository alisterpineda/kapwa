import { Component, computed, inject, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { lifeStatusLabel, lifeStatusLooks, sexLabel } from '../core/labels';
import { PersonView } from '../core/models';
import { SessionService } from '../core/session.service';
import { identityLine, lifeLine } from './person-lines';

/**
 * What the page says first about a person: when they lived and where they were born, what they are to the user, whose
 * child they were, their sex and derived life status (when the read carries one).
 */
@Component({
  selector: 'app-person-header',
  imports: [RouterLink],
  template: `
    @if (life(); as text) {
      <p class="life-line text-sm text-foreground">{{ text }}</p>
    }
    @if (kin(); as kin) {
      <p class="kin text-sm">
        @if (kin.link) {
          <a [routerLink]="['/persons', session.user()?.personId, 'relationship']" [queryParams]="{ to: person().id }">{{ kin.text }}</a>
        } @else {
          {{ kin.text }}
        }
      </p>
    }
    @if (identity(); as text) {
      <p class="identity text-sm text-muted-foreground">{{ text }}</p>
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
  /** What the person is to the user, `link` to lead to the page that shows how; null for no such line. */
  readonly kin = input<{ text: string; link: boolean } | null>(null);
  protected readonly session = inject(SessionService);
  protected readonly sexLabel = sexLabel;
  protected readonly lifeStatusLabel = lifeStatusLabel;
  protected readonly lifeStatusLooks = lifeStatusLooks;

  protected readonly life = computed(() => lifeLine(this.person()));
  protected readonly identity = computed(() => identityLine(this.person()));
}
