import { isDevMode, Component, inject } from '@angular/core';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmCardImports } from '@spartan-ng/helm/card';
import { BrowserLocation } from './browser-location';
import { returnTarget, signInUrl } from './session.guard';
import { Site } from './site';

@Component({
  imports: [HlmButton, HlmCardImports],
  template: `
    <section hlmCard>
      <header hlmCardHeader>
        <h2 hlmCardTitle>Signed out</h2>
      </header>
      <div hlmCardContent class="flex flex-col items-start gap-3">
        <p>You are signed out of {{ site.name() }}.</p>
        <a hlmBtn [href]="signInUrl">Sign in</a>
      </div>
    </section>
  `,
})
export class SignedOutPage {
  private readonly location = inject(BrowserLocation);
  protected readonly site = inject(Site);

  readonly signInUrl = signInUrl(this.start());

  private start(): string {
    // The start page is "/", on the page's own origin in dev mode.
    const root = { href: () => new URL('/', this.location.href()).href, path: () => '/' };
    return returnTarget(root, isDevMode());
  }
}
