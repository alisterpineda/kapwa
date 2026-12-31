import { Component, computed, effect, inject, input, untracked } from '@angular/core';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucidePin } from '@ng-icons/lucide';
import { HlmButton } from '@spartan-ng/helm/button';
import { KeptRecords } from './kept-records';
import { PageRecordType } from './models';
import { SessionService } from './session.service';

/** The button in a record page's header that pins the record and shows whether it is pinned, for every reader with a session. */
@Component({
  selector: 'app-pin-button',
  imports: [HlmButton, NgIcon],
  providers: [provideIcons({ lucidePin })],
  host: { class: 'contents' },
  template: `
    @if (session.user()) {
      <button
        hlmBtn
        type="button"
        size="icon-sm"
        [variant]="pinned() ? 'secondary' : 'outline'"
        [attr.aria-pressed]="pinned()"
        [attr.aria-label]="(pinned() ? 'Unpin ' : 'Pin ') + name()"
        (click)="toggle()"
      >
        <ng-icon name="lucidePin" />
      </button>
    }
  `,
})
export class PinButton {
  protected readonly session = inject(SessionService);
  private readonly kept = inject(KeptRecords);

  readonly type = input.required<PageRecordType>();
  readonly recordId = input.required<string>();
  /** What the record is called, for someone who cannot see the icon. */
  readonly name = input.required<string>();

  protected readonly pinned = computed(() => this.kept.isPinned(this.type(), this.recordId()));

  constructor() {
    effect(() => {
      if (this.session.user() && this.kept.pins() === null) {
        untracked(() => this.kept.readPins());
      }
    });
  }

  protected toggle(): void {
    if (this.pinned()) {
      this.kept.unpin(this.type(), this.recordId());
    } else {
      this.kept.pin(this.type(), this.recordId());
    }
  }
}
