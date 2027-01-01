import { Component, computed, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TreePersonView } from '../core/models';
import { sexEdge } from '../tree/sex-edge';
import { KinAbout } from './kin-about';
import { KinLine } from './kinship-lines';
import { PersonAvatar } from './person-avatar';
import { relatedName } from './person-lines';

/**
 * A person's box on a chart, drawn as one in the tree is: their photo, name and a line about them, which on a kinship
 * chart is `line` and elsewhere goes inside the box. The name links to their page.
 */
@Component({
  selector: 'app-kin-box',
  imports: [RouterLink, KinAbout, PersonAvatar],
  host: { class: 'block' },
  template: `
    <div class="kin-box flex h-full items-center gap-2.5 overflow-hidden rounded-lg border border-l-4 px-2.5 {{ look() }}" [class.border-dashed]="possible()">
      @if (photo()) {
        <app-person-avatar [person]="person()" />
      }
      <div class="min-w-0 wrap-anywhere">
        <a class="line-clamp-2 text-sm font-semibold leading-5 no-underline hover:underline" [attr.title]="name()" [attr.aria-label]="label()" [routerLink]="['/persons', person().personId]">{{ name() }}</a>
        @if (line(); as line) {
          <app-kin-about class="block" [line]="line" [stacked]="true" />
        }
        <ng-content />
        @if (tie(); as tie) {
          <span class="sr-only">{{ tie }}</span>
        }
      </div>
    </div>
  `,
})
export class KinBox {
  readonly person = input.required<TreePersonView>();
  readonly line = input<KinLine | null>(null);
  /** Whether there is room for their photo. */
  readonly photo = input(true);
  /** Whose child or partner they are on the chart, for a screen reader. */
  readonly tie = input<string | null>(null);
  /** What a screen reader calls the link, when the name alone does not say who the person is on the chart. */
  readonly label = input<string | null>(null);
  /** Whether this is one of the two people compared, which tints the box. */
  readonly compared = input(false);
  /** Whether they are someone's partner only if two people who may be the same person are, which dashes the border. */
  readonly possible = input(false);

  protected readonly name = computed(() => relatedName(this.person()));
  protected readonly look = computed(() => (this.compared() ? 'border-primary bg-primary/10' : `bg-card ${sexEdge(this.person().sex)}`));
}
