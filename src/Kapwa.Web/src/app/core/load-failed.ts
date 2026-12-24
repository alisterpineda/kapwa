import { Component, inject, output } from '@angular/core';
import { provideIcons } from '@ng-icons/core';
import { lucideTriangleAlert } from '@ng-icons/lucide';
import { HlmButton } from '@spartan-ng/helm/button';
import { PageNotice } from './page-notice';
import { OpenPage } from './session-refusals';

/** What a page shows in place of its record when the record could not be loaded, with the way to ask for it again. */
@Component({
  selector: 'app-load-failed',
  imports: [HlmButton, PageNotice],
  providers: [provideIcons({ lucideTriangleAlert })],
  host: { class: 'block' },
  template: `
    <div role="alert">
      <app-page-notice icon="lucideTriangleAlert" heading="Could not load this page" text="Check your connection.">
        <button hlmBtn variant="outline" size="sm" type="button" (click)="again.emit()">Try again</button>
      </app-page-notice>
    </div>
  `,
})
export class LoadFailed {
  /** Fires when the user asks for the page to be loaded again. */
  readonly again = output<void>();

  constructor() {
    void inject(OpenPage).checkAfterFailure();
  }
}
