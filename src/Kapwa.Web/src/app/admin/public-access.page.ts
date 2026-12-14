import { Component, inject, linkedSignal, signal } from '@angular/core';
import { map, of } from 'rxjs';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmDialogService } from '@spartan-ng/helm/dialog';
import { ApiService } from '../core/api.service';
import { EditService, writeMessage } from '../core/edit.service';
import { LoadFailed } from '../core/load-failed';
import { AccessView } from '../core/models';
import { Loaded, loadOn } from '../core/route-load';
import { SessionService } from '../core/session.service';
import { askToConfirm } from '../edit/open-dialog';

/** Whether anyone may read the tree without signing in, which an admin turns on, after confirming, or off here. */
@Component({
  imports: [HlmButton, LoadFailed],
  template: `
    <h1 class="mb-4 text-2xl font-semibold">Public access</h1>
    @if (state(); as current) {
      @if (current.status === 'failed') {
        <app-load-failed />
      } @else if (current.status === 'ready') {
        @let on = publicAccess();
        <p class="mb-4">{{ on ? 'Public access is on.' : 'Public access is off.' }}</p>
        <p class="text-muted-foreground mb-4">
          While it is on, anyone with this site's address can read the tree without signing in. Only signed-in editors and
          admins can change the tree.
        </p>
        @if (message(); as text) {
          <p class="text-destructive mb-4 text-sm" role="alert">{{ text }}</p>
        }
        @if (on) {
          <button hlmBtn type="button" variant="outline" (click)="turnOff()">Turn off</button>
        } @else {
          <button hlmBtn type="button" (click)="turnOn()">Turn on</button>
        }
      }
    }
  `,
})
export class PublicAccessPage {
  private readonly api = inject(ApiService);
  private readonly edit = inject(EditService);
  private readonly session = inject(SessionService);
  private readonly dialogs = inject(HlmDialogService);

  protected readonly state = loadOn<null, Loaded<AccessView>>(
    of(null),
    () => this.api.access().pipe(map((value): Loaded<AccessView> => ({ status: 'ready', value }))),
    () => ({ status: 'failed' }),
    { status: 'loading' },
  );
  /** Whether public access is on, as loaded and as changed here since. */
  protected readonly publicAccess = linkedSignal(() => {
    const current = this.state();
    return current.status === 'ready' && current.value.publicAccess;
  });
  /** Why the last change was refused, or null. */
  protected readonly message = signal<string | null>(null);

  protected turnOn(): void {
    askToConfirm(
      this.dialogs,
      {
        title: 'Turn on public access?',
        text: "Anyone with this site's address will see every person in the tree, living people included: their names, dates, places and record images. No sign-in is needed.",
        confirmLabel: 'Turn on',
      },
      () => this.set(true),
    );
  }

  protected turnOff(): void {
    this.set(false);
  }

  private set(on: boolean): void {
    this.message.set(null);
    this.edit.setPublicAccess(on).subscribe({
      next: () => {
        this.publicAccess.set(on);
        this.session.publicAccess.set(on);
      },
      error: (error: unknown) => this.message.set(writeMessage(error)),
    });
  }
}
