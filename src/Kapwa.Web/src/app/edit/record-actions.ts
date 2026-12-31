import { Component, TemplateRef, input, output } from '@angular/core';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideEllipsis, lucidePencil } from '@ng-icons/lucide';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmButtonGroup } from '@spartan-ng/helm/button-group';
import { HlmDropdownMenuImports } from '@spartan-ng/helm/dropdown-menu';

/**
 * Shared Edit + overflow menu button group in every record detail page header. Extra buttons (such as Memo's
 * "Add link") can be projected between Edit and the overflow trigger.
 */
@Component({
  selector: 'app-record-actions',
  imports: [HlmButton, HlmButtonGroup, HlmDropdownMenuImports, NgIcon],
  providers: [provideIcons({ lucideEllipsis, lucidePencil })],
  host: { class: 'contents' },
  template: `
    <div hlmButtonGroup class="shrink-0">
      <button hlmBtn type="button" variant="outline" size="sm" [disabled]="editDisabled()" (click)="edited.emit()">
        <ng-icon name="lucidePencil" data-icon="inline-start" aria-hidden="true" />
        <span>{{ editLabel() }}</span>
      </button>
      <ng-content />
      <button
        hlmBtn
        type="button"
        variant="outline"
        size="icon-sm"
        class="row-menu"
        [attr.aria-label]="moreLabel()"
        [hlmDropdownMenuTrigger]="menu()"
        [hlmDropdownMenuTriggerData]="menuData()"
        align="end"
      >
        <ng-icon name="lucideEllipsis" />
      </button>
    </div>
  `,
})
export class RecordActions {
  readonly editLabel = input('Edit');
  readonly editDisabled = input(false);
  readonly moreLabel = input.required<string>();
  readonly menu = input.required<TemplateRef<unknown>>();
  readonly menuData = input<unknown>(undefined);
  readonly edited = output<void>();
}
