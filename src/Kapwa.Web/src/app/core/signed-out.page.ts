import { Component, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmCardImports } from '@spartan-ng/helm/card';
import { Site } from './site';

@Component({
  imports: [RouterLink, HlmButton, HlmCardImports],
  template: `
    <section hlmCard>
      <header hlmCardHeader>
        <h2 hlmCardTitle>Signed out</h2>
      </header>
      <div hlmCardContent class="flex flex-col items-start gap-3">
        <p>You are signed out of {{ site.name() }}.</p>
        <a hlmBtn routerLink="/sign-in">Sign in</a>
      </div>
    </section>
  `,
})
export class SignedOutPage {
  protected readonly site = inject(Site);
}
