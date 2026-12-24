import { Component, booleanAttribute, computed, input, output } from '@angular/core';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideCheck } from '@ng-icons/lucide';
import { HlmButton } from '@spartan-ng/helm/button';

/**
 * What stands in the footer of a settings card that saves as one: whether it holds unsaved changes or was just saved,
 * and Discard beside the card's own Save button, which goes inside this element.
 */
@Component({
  selector: 'app-save-footer',
  imports: [NgIcon, HlmButton],
  providers: [provideIcons({ lucideCheck })],
  host: { class: 'flex w-full items-center justify-between gap-3' },
  template: `
    <div class="flex items-center gap-2 text-xs">
      @if (dirty()) {
        <span class="bg-primary inline-block size-1.5 rounded-full" aria-hidden="true"></span>
        <span class="font-medium">Unsaved changes</span>
      } @else if (justSaved()) {
        <ng-icon name="lucideCheck" class="text-sm" aria-hidden="true" />
        <span class="font-medium">Saved</span>
      }
    </div>
    <div class="flex items-center gap-2">
      @if (offersDiscard()) {
        <button hlmBtn type="button" variant="outline" size="sm" (click)="discarded.emit()">Discard</button>
      }
      <ng-content />
    </div>
  `,
})
export class SaveFooter {
  /** Whether the card holds something not yet saved. */
  readonly dirty = input.required<boolean>();
  /** Whether the card was just saved, which shows while nothing has changed since. */
  readonly justSaved = input.required<boolean>();
  /** Whether Discard has something to undo even though nothing is changed, such as an open search. */
  readonly discardable = input(false, { transform: booleanAttribute });
  /** Fires when the user asks for the saved values back. */
  readonly discarded = output<void>();
  protected readonly offersDiscard = computed(() => this.dirty() || this.discardable());
}
