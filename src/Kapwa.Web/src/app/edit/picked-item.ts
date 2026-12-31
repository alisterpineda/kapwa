import { Component } from '@angular/core';
import { HlmItemImports } from '@spartan-ng/helm/item';

/**
 * Input-height bordered box showing a picked record (person, place, source) with its leading icon, content, and
 * trailing clear/change action, built on SpartanNG's `HlmItem`.
 */
@Component({
  selector: 'app-picked-item',
  imports: [HlmItemImports],
  host: { class: 'block' },
  template: `
    <div hlmItem variant="outline" size="xs" class="picked border-input min-h-8 gap-2 py-0.5 ps-2.5 pe-1">
      <ng-content />
    </div>
  `,
})
export class PickedItem {}
