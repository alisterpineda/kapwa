import { isDevMode, Component, inject, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router } from '@angular/router';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmCardImports } from '@spartan-ng/helm/card';
import { HlmFieldImports } from '@spartan-ng/helm/field';
import { HlmInputGroupImports } from '@spartan-ng/helm/input-group';
import { map } from 'rxjs';
import { SaveState, textOrNull } from '../edit/save-state';
import { BrowserLocation } from './browser-location';
import { providerTarget, safeReturnPath, signInUrl } from './session.guard';
import { SessionService } from './session.service';
import { Site } from './site';

/**
 * Offers the ways to sign in that work: a shared password while there is one, and leaving for the identity provider to
 * sign in with an account while there is a provider. While there are both, it says who each is for. It says so when
 * there is neither. Someone who has just signed out is told that they are.
 */
@Component({
  imports: [HlmButton, HlmCardImports, HlmFieldImports, HlmInputGroupImports],
  template: `
    <section hlmCard class="mx-auto w-full max-w-sm md:mt-12">
      <header hlmCardHeader>
        <h2 hlmCardTitle>Sign in</h2>
        @if (arrival().signedOut) {
          <p hlmCardDescription>You are signed out of {{ site.name() }}.</p>
        }
      </header>
      <div hlmCardContent hlmFieldGroup>
        @if (session.sharedPasswords()) {
          <!-- The form takes no box of its own, so that its parts are spaced as the rest of the card's content is. -->
          <form class="contents" novalidate (submit)="signIn($event)">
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
                  [attr.aria-describedby]="refusal() ? 'sign-in-hint sign-in-refusal' : 'sign-in-hint'"
                  (input)="password.set($any($event.target).value)"
                />
                <div hlmInputGroupAddon align="inline-end">
                  <button hlmInputGroupButton type="button" (click)="shown.set(!shown())">{{ shown() ? 'Hide' : 'Show' }}</button>
                </div>
              </div>
              <p hlmFieldDescription id="sign-in-hint">Use the password your family gave you.</p>
              @if (refusal(); as text) {
                <hlm-field-error forceShow id="sign-in-refusal">{{ text }}</hlm-field-error>
              }
            </hlm-field>
            <button hlmBtn type="submit" class="w-full" [disabled]="saving()">Sign in</button>
          </form>
        }
        @if (session.sharedPasswords() && session.accountSignIn()) {
          <!-- The word sits on a patch that hides the line behind it, so it takes the card's colour. -->
          <hlm-field-separator class="*:data-[slot=field-separator-content]:bg-card">or</hlm-field-separator>
        }
        @if (session.accountSignIn()) {
          <a hlmBtn class="w-full" [variant]="session.sharedPasswords() ? 'outline' : 'default'" [href]="accountUrl()">
            {{ session.sharedPasswords() ? 'I have my own account' : 'Sign in with an account' }}
          </a>
        }
        @if (!session.sharedPasswords() && !session.accountSignIn()) {
          <p>Sign-in is not set up on this site.</p>
        }
      </div>
    </section>
  `,
})
export class SignInPage {
  protected readonly session = inject(SessionService);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly location = inject(BrowserLocation);
  protected readonly site = inject(Site);
  /**
   * The query, and whether the navigation that brought it is the one signing out makes. Read as it changes, since the page
   * stays open when another page that needs a session is asked for. The mark is in neither the address nor the history, so
   * a reload or a later visit is not told of signing out.
   */
  protected readonly arrival = toSignal(
    this.route.queryParamMap.pipe(
      map((query) => ({
        query,
        signedOut: (this.router.currentNavigation()?.extras.info as { signedOut?: boolean } | undefined)?.signedOut === true,
      })),
    ),
    { requireSync: true },
  );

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
    return safeReturnPath(this.arrival().query.get('returnUrl'));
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
