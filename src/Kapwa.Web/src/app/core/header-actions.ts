import { Component, inject, input } from '@angular/core';
import { PageRecordType } from './models';
import { PinButton } from './pin-button';
import { SessionService } from './session.service';

/** The buttons of a record page's header: the pin, and after it those projected. With no session there are none. */
@Component({
  selector: 'app-header-actions',
  imports: [PinButton],
  host: { class: 'contents' },
  template: `
    @if (session.user()) {
      <div class="flex flex-wrap items-center gap-2">
        <app-pin-button [type]="type()" [recordId]="recordId()" [name]="name()" />
        <ng-content />
      </div>
    }
  `,
})
export class HeaderActions {
  protected readonly session = inject(SessionService);

  readonly type = input.required<PageRecordType>();
  readonly recordId = input.required<string>();
  readonly name = input.required<string>();
}
