import { Component, ElementRef, Injector, afterNextRender, computed, inject } from '@angular/core';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucidePinOff } from '@ng-icons/lucide';
import { HlmButton } from '@spartan-ng/helm/button';
import { KeptRecords } from '../core/kept-records';
import { NamedRecordView } from '../core/models';
import { loadOnOpen, readyValue } from '../core/route-load';
import { KeptRecord, recordName } from './kept-record';
import { WidgetCard } from './widget-card';
import { widgetTitle } from './widgets';

/** Every record the reader has pinned, each with a button that unpins it. */
@Component({
  selector: 'app-pinned-widget',
  imports: [HlmButton, KeptRecord, NgIcon, WidgetCard],
  providers: [provideIcons({ lucidePinOff })],
  template: `
    <app-widget-card [heading]="title" [empty]="rows()?.length === 0 ? 'Pin a record from its page to keep it here.' : null" [state]="pins.state()" what="your pins" (again)="pins.reload()">
      <ul class="-mx-2.5 -my-1">
        @for (record of rows(); track record.id) {
          <li class="group/pin" [appKeptRecord]="record">
            <button
              hlmBtn
              type="button"
              variant="ghost"
              size="icon-xs"
              class="unpin text-muted-foreground opacity-0 group-hover/pin:opacity-100 focus-visible:opacity-100 pointer-coarse:opacity-100"
              [attr.aria-label]="'Unpin ' + recordName(record)"
              (click)="unpin(record, $index)"
            >
              <ng-icon name="lucidePinOff" />
            </button>
          </li>
        }
      </ul>
    </app-widget-card>
  `,
})
export class PinnedWidget {
  protected readonly title = widgetTitle('pinned');
  private readonly kept = inject(KeptRecords);
  private readonly injector = inject(Injector);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);

  protected readonly pins = loadOnOpen(() => this.kept.loadPins());
  private readonly read = readyValue(this.pins.state);
  /** The pins as read, without those unpinned since. */
  protected readonly rows = computed(() => this.read()?.filter((record) => this.kept.isPinned(record.type, record.id)));
  protected readonly recordName = recordName;

  /** Unpins the record, and leaves the keyboard on the row that takes its place, or on the one before when it was the last. */
  protected unpin(record: NamedRecordView, at: number): void {
    this.kept.unpin(record.type, record.id);
    afterNextRender(
      () => {
        const buttons = this.host.nativeElement.querySelectorAll<HTMLButtonElement>('button.unpin');
        buttons[Math.min(at, buttons.length - 1)]?.focus();
      },
      { injector: this.injector },
    );
  }
}
