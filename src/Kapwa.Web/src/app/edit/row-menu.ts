import { Component, TemplateRef, effect, input } from '@angular/core';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideEllipsis } from '@ng-icons/lucide';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmDropdownMenuImports } from '@spartan-ng/helm/dropdown-menu';

/**
 * The button at the end of a row that opens the menu of what can be done to it. The page gives the menu as a template
 * and the row as the template's data, so one template serves every row of a list.
 */
@Component({
  selector: 'app-row-menu',
  imports: [HlmButton, HlmDropdownMenuImports, NgIcon],
  providers: [provideIcons({ lucideEllipsis })],
  host: { class: 'shrink-0' },
  template: `
    <button
      hlmBtn
      type="button"
      variant="ghost"
      size="icon-sm"
      class="row-menu"
      [attr.aria-label]="label()"
      [hlmDropdownMenuTrigger]="menu()"
      [hlmDropdownMenuTriggerData]="context"
      align="end"
    >
      <ng-icon name="lucideEllipsis" />
    </button>
  `,
})
export class RowMenu {
  /** What the button is called for someone who cannot see its icon. */
  readonly label = input.required<string>();
  readonly menu = input.required<TemplateRef<unknown>>();
  /** What the menu's template is given: the row, as `$implicit`, and anything else it reads. */
  readonly data = input.required<object>();

  /**
   * The object the menu is given, kept up to date with `data`. The CDK holds on to the first one a menu opens with, so a
   * new object for each change would leave the menu acting on the row as it was then.
   */
  protected readonly context: Record<string, unknown> = {};

  constructor() {
    effect(() => {
      Object.assign(this.context, this.data());
    });
  }
}
