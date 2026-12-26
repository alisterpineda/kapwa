import { Component, inject } from '@angular/core';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmCardImports } from '@spartan-ng/helm/card';
import { SessionService } from './session.service';

/** Where a signed-in user with no role lands until an admin gives them one. A failed sign-out shows above it, in the frame. */
@Component({
  imports: [HlmButton, HlmCardImports],
  template: `
    <section hlmCard class="mx-auto w-full max-w-sm md:mt-12">
      <header hlmCardHeader>
        <h2 hlmCardTitle>Waiting for access</h2>
      </header>
      <div hlmCardContent class="flex flex-col items-start gap-3">
        <p>Your account is waiting for an admin to give it access to the tree.</p>
        <button hlmBtn variant="outline" type="button" (click)="session.signOut()">Sign out</button>
      </div>
    </section>
  `,
})
export class WaitingPage {
  protected readonly session = inject(SessionService);
}
