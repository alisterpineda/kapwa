import { Component } from '@angular/core';
import { provideIcons } from '@ng-icons/core';
import { lucideMapPinOff } from '@ng-icons/lucide';
import { PageNotice } from '../core/page-notice';

/** What a page of a map shows while maps are off, with, projected, where to go instead. */
@Component({
  selector: 'app-maps-off-notice',
  imports: [PageNotice],
  providers: [provideIcons({ lucideMapPinOff })],
  host: { class: 'block' },
  template: `
    <app-page-notice icon="lucideMapPinOff" heading="Maps are disabled on this instance" text="An admin can turn them on under System.">
      <ng-content />
    </app-page-notice>
  `,
})
export class MapsOffNotice {}
