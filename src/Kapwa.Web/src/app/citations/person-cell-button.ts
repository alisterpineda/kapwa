import { Component, Directive, booleanAttribute, input } from '@angular/core';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideChevronDown, lucideLink, lucideUserCheck, lucideUserPlus } from '@ng-icons/lucide';

/**
 * The button a name row's Person cell shows, whatever the row's link: as wide as the column, so the buttons of every
 * row line up, with its label starting at the left.
 */
@Directive({
  selector: 'button[appPersonCellButton]',
  host: { class: 'w-full justify-start' },
})
export class PersonCellButton {}

/**
 * What the Person cell's button holds: an icon for the row's link, the label, cut short rather than wrapped when the
 * column is narrow, and a chevron when the button opens a menu.
 */
@Component({
  selector: 'app-person-cell-label',
  imports: [NgIcon],
  providers: [provideIcons({ lucideChevronDown, lucideLink, lucideUserCheck, lucideUserPlus })],
  host: { class: 'contents' },
  template: `
    <ng-icon [name]="icon()" />
    <span class="min-w-0 flex-1 truncate text-start"><ng-content /></span>
    @if (menu()) {
      <ng-icon name="lucideChevronDown" class="text-muted-foreground" />
    }
  `,
})
export class PersonCellLabel {
  readonly icon = input.required<'lucideLink' | 'lucideUserCheck' | 'lucideUserPlus'>();
  /** Whether the button opens a menu of choices, which the chevron shows. */
  readonly menu = input(false, { transform: booleanAttribute });
}
