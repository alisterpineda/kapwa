import { isDevMode, Component, inject } from '@angular/core';
import { BrowserLocation } from './browser-location';
import { returnTarget, signInUrl } from './session.guard';

@Component({
  template: `
    <p>You are signed out of Kapwa.</p>
    <p><a [href]="signInUrl">Sign in</a></p>
  `,
})
export class SignedOutPage {
  private readonly location = inject(BrowserLocation);

  readonly signInUrl = signInUrl(this.start());

  private start(): string {
    // The start page is "/", on the page's own origin in dev mode.
    const root = { href: () => new URL('/', this.location.href()).href, path: () => '/' };
    return returnTarget(root, isDevMode());
  }
}
