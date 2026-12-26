import { isDevMode, Component, inject, signal } from '@angular/core';
import { ActivatedRoute, Router } from '@angular/router';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmCardImports } from '@spartan-ng/helm/card';
import { HlmFieldImports } from '@spartan-ng/helm/field';
import { HlmInputGroupImports } from '@spartan-ng/helm/input-group';
import { SaveState, textOrNull } from '../edit/save-state';
import { BrowserLocation } from './browser-location';
import { providerTarget, safeReturnPath, signInUrl } from './session.guard';
import { SessionService } from './session.service';

/** Signs in with a shared password, or leaves for the identity provider to sign in with an account. */
@Component({
  imports: [HlmButton, HlmCardImports, HlmFieldImports, HlmInputGroupImports],
  template: `
    <section hlmCard>
      <header hlmCardHeader>
        <h2 hlmCardTitle>Sign in</h2>
      </header>
      <form hlmCardContent hlmFieldGroup novalidate (submit)="signIn($event)">
        <hlm-field>
          <label hlmFieldLabel for="sign-in-password">Password</label>
          <div hlmInputGroup>
            <input
              hlmInputGroupInput
              id="sign-in-password"
              autocomplete="current-password"
              autocapitalize="off"
              autocorrect="off"
              spellcheck="false"
              [type]="shown() ? 'text' : 'password'"
              [value]="password()"
              [attr.data-matches-spartan-invalid]="refusal() ? 'true' : null"
              [attr.aria-invalid]="refusal() ? 'true' : null"
              [attr.aria-describedby]="refusal() ? 'sign-in-refusal' : null"
              (input)="password.set($any($event.target).value)"
            />
            <div hlmInputGroupAddon align="inline-end">
              <button hlmInputGroupButton type="button" (click)="shown.set(!shown())">{{ shown() ? 'Hide' : 'Show' }}</button>
            </div>
          </div>
          @if (refusal(); as text) {
            <hlm-field-error forceShow id="sign-in-refusal">{{ text }}</hlm-field-error>
          }
        </hlm-field>
        <button hlmBtn type="submit" class="w-full" [disabled]="saving()">Sign in</button>
        <!-- The word sits on a patch that hides the line behind it, so it takes the card's colour. -->
        <hlm-field-separator class="*:data-[slot=field-separator-content]:bg-card">or</hlm-field-separator>
        <a hlmBtn variant="outline" class="w-full" [href]="accountUrl()">Sign in with an account</a>
      </form>
    </section>
  `,
})
export class SignInPage {
  private readonly session = inject(SessionService);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly location = inject(BrowserLocation);

  protected readonly password = signal('');
  protected readonly shown = signal(false);

  private readonly write = new SaveState({
    serverFailed:
      'The server ran into a problem while signing you in. Try again, and if it keeps failing, tell whoever gave you the password.',
    otherwise: 'Could not sign in. Try again.',
  });
  protected readonly saving = this.write.saving;
  /** What is said under the box: that it is empty, or why the server refused what it held. */
  protected readonly refusal = this.write.message;

  private returnPath(): string {
    return safeReturnPath(this.route.snapshot.queryParamMap.get('returnUrl'));
  }

  protected accountUrl(): string {
    return signInUrl(providerTarget(this.returnPath(), this.location, isDevMode()));
  }

  protected signIn(event: Event): void {
    event.preventDefault();
    if (textOrNull(this.password()) === null) {
      this.refusal.set('Enter the password.');
      return;
    }
    // The page stays open when the one it leads to cannot be opened, so it has to take another try.
    this.write.run(
      this.session.signInWithPassword(this.password()),
      () => void this.router.navigateByUrl(this.returnPath()).finally(() => this.saving.set(false)),
    );
  }
}
