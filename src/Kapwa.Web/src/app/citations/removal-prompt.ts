import { Component, input, output } from '@angular/core';
import { HlmButton } from '@spartan-ng/helm/button';
import { UnsupportedChoice } from '../core/models';

/** What the user chose to do with the facts or relationships that only this citation supports, or that the line stays after all. */
export type RemovalAnswer = UnsupportedChoice | 'cancel';

/** The question a removed line asks when this citation is the only evidence for what it cites. */
@Component({
  selector: 'app-removal-prompt',
  imports: [HlmButton],
  template: `
    <div class="grid gap-2 rounded-md border p-3" role="group" data-removal-prompt>
      <p class="text-sm">{{ text() }}</p>
      <div class="flex flex-wrap gap-2">
        <button hlmBtn variant="outline" size="sm" type="button" (click)="answered.emit('keep')">Keep them, uncited</button>
        <button hlmBtn variant="outline" size="sm" type="button" (click)="answered.emit('remove')">Remove them too</button>
        <button hlmBtn variant="ghost" size="sm" type="button" (click)="answered.emit('cancel')">Cancel</button>
      </div>
    </div>
  `,
})
export class RemovalPrompt {
  /** The sentence that says what this citation is the only evidence for. */
  readonly text = input.required<string>();
  readonly answered = output<RemovalAnswer>();
}
