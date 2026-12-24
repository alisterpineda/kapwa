import { Component, inject, input, output } from '@angular/core';
import { HlmAlertImports } from '@spartan-ng/helm/alert';
import { HlmButton } from '@spartan-ng/helm/button';
import { OpenPage } from './session-refusals';

/**
 * What stands in place of a list, or of a part of a page like one, that could not be loaded, with the way to ask for it
 * again.
 */
@Component({
  selector: 'app-list-failed',
  imports: [HlmAlertImports, HlmButton],
  host: { class: 'block' },
  template: `
    <div hlmAlert variant="destructive" role="alert">
      <p hlmAlertDescription>Could not load {{ what() }}.</p>
      <div hlmAlertAction>
        <button hlmBtn variant="outline" size="xs" type="button" (click)="again.emit()">Try again</button>
      </div>
    </div>
  `,
})
export class ListFailed {
  /** What could not be loaded, as it reads after "Could not load", such as "the people". */
  readonly what = input.required<string>();
  /** Fires when the user asks for it to be loaded again. */
  readonly again = output<void>();

  constructor() {
    void inject(OpenPage).checkAfterFailure();
  }
}
