import { Component, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideList, lucideMap } from '@ng-icons/lucide';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmButtonGroup } from '@spartan-ng/helm/button-group';

/** The switch between the list of places and the map of them. A page shows it only while maps are on. */
@Component({
  selector: 'app-places-view',
  imports: [HlmButton, HlmButtonGroup, NgIcon, RouterLink],
  providers: [provideIcons({ lucideList, lucideMap })],
  template: `
    <nav hlmButtonGroup aria-label="View of the places">
      <a hlmBtn [variant]="view() === 'list' ? 'secondary' : 'outline'" class="border-border" routerLink="/places" [attr.aria-current]="view() === 'list' ? 'page' : null">
        <ng-icon name="lucideList" aria-hidden="true" />List
      </a>
      <a hlmBtn [variant]="view() === 'map' ? 'secondary' : 'outline'" class="border-border" routerLink="/places/map" [attr.aria-current]="view() === 'map' ? 'page' : null">
        <ng-icon name="lucideMap" aria-hidden="true" />Map
      </a>
    </nav>
  `,
})
export class PlacesView {
  /** Which of the two is showing. */
  readonly view = input.required<'list' | 'map'>();
}
