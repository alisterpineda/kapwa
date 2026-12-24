import { Component, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { provideIcons } from '@ng-icons/core';
import { lucideSearchX } from '@ng-icons/lucide';
import { HlmButton } from '@spartan-ng/helm/button';
import { AppUpdate, updatedMessage } from './app-update';
import { PageNotice } from './page-notice';

/**
 * What an address that no page has shows. A newer build may have a page there that the running one does not, so this looks
 * for an update and, when there is one, offers to reload.
 */
@Component({
  imports: [RouterLink, HlmButton, PageNotice],
  providers: [provideIcons({ lucideSearchX })],
  template: `
    <app-page-notice
      icon="lucideSearchX"
      heading="Page not found"
      [text]="update.available() ? updatedMessage : 'Nothing is at this address.'"
    >
      @if (update.available()) {
        <button hlmBtn variant="outline" size="sm" type="button" (click)="update.reload()">Reload</button>
      } @else {
        <a hlmBtn variant="outline" size="sm" routerLink="/">Go to the start page</a>
      }
    </app-page-notice>
  `,
})
export class NotFoundPage {
  protected readonly update = inject(AppUpdate);
  protected readonly updatedMessage = updatedMessage;

  constructor() {
    void this.update.check();
  }
}
