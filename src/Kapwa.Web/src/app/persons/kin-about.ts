import { Component, input } from '@angular/core';
import { KinLine } from './kinship-lines';

/** What a person is to the first and their life years, in small print under their name: on one line, or a line each when `stacked`. */
@Component({
  selector: 'app-kin-about',
  host: { class: 'kin-line text-xs leading-4 text-muted-foreground' },
  template: `
    @if (line().kin; as kin) {
      <span [class]="stacked() ? 'line-clamp-2' : ''" [attr.title]="stacked() ? kin : null">{{ kin }}</span>
      @if (!stacked() && line().years) {
        {{ '·' }}
      }
    }
    @if (line().years; as years) {
      <span class="whitespace-nowrap" [class.block]="stacked()">{{ years }}</span>
    }
  `,
})
export class KinAbout {
  readonly line = input.required<KinLine>();
  readonly stacked = input(false);
}
