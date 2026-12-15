import { Component, inject, linkedSignal, signal } from '@angular/core';
import { map, of } from 'rxjs';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmDialogService } from '@spartan-ng/helm/dialog';
import { ApiService } from '../core/api.service';
import { EditService, writeMessage } from '../core/edit.service';
import { LoadFailed } from '../core/load-failed';
import { AdminAccessView, AudienceSettingsView } from '../core/models';
import { Loaded, loadOn } from '../core/route-load';
import { SessionService } from '../core/session.service';
import { askToConfirm } from '../edit/open-dialog';
import { visitorAccessSummary } from './access-summary';
import { AudienceFields } from './audience-fields';

const quiet: AudienceSettingsView = {
  level: 'visible',
  givenName: 'hidden',
  surname: 'full',
  facts: false,
  relationships: true,
  photo: false,
  notes: false,
  externalIds: false,
  citationsInFull: false,
  sourceFiles: true,
};
/** What the signals hold while nothing has loaded. */
const fallback: AdminAccessView = { publicAccess: false, visitors: quiet, viewers: quiet };

/**
 * Who may read the tree without signing in, which an admin turns on, after confirming, or off here, and how living
 * people show to visitors and to viewers, which one Save button sets.
 */
@Component({
  imports: [HlmButton, LoadFailed, AudienceFields],
  template: `
    <h1 class="mb-4 text-2xl font-semibold">Access</h1>
    @if (state(); as current) {
      @if (current.status === 'failed') {
        <app-load-failed />
      } @else if (current.status === 'ready') {
        <section class="mb-8">
          <h2 class="mb-4 text-xl font-semibold">Public access</h2>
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
        </section>
        <section>
          <h2 class="mb-4 text-xl font-semibold">Living people</h2>
          <p class="text-muted-foreground mb-4">
            How living people show to visitors, who read without signing in, and to viewers. Editors and admins always see everyone.
          </p>
          <div class="mb-4 grid gap-6 md:grid-cols-2">
            <app-audience-fields audience="Visitors" [(value)]="visitors" />
            <app-audience-fields audience="Viewers" [(value)]="viewers" />
          </div>
          @if (livingMessage(); as text) {
            <p class="text-destructive mb-4 text-sm" role="alert">{{ text }}</p>
          }
          <button hlmBtn type="button" (click)="saveLiving()">Save</button>
        </section>
      }
    }
  `,
})
export class AccessPage {
  private readonly api = inject(ApiService);
  private readonly edit = inject(EditService);
  private readonly session = inject(SessionService);
  private readonly dialogs = inject(HlmDialogService);

  protected readonly state = loadOn<null, Loaded<AdminAccessView>>(
    of(null),
    () => this.api.adminAccess().pipe(map((value): Loaded<AdminAccessView> => ({ status: 'ready', value }))),
    () => ({ status: 'failed' }),
    { status: 'loading' },
  );
  /** Whether public access is on, as loaded and as changed here since. */
  protected readonly publicAccess = linkedSignal(() => {
    const current = this.state();
    return current.status === 'ready' && current.value.publicAccess;
  });
  /** How living people show to visitors, as edited here, which Save sends. */
  protected readonly visitors = linkedSignal<AudienceSettingsView>(() => this.loaded().visitors);
  /** How living people show to viewers, as edited here, which Save sends. */
  protected readonly viewers = linkedSignal<AudienceSettingsView>(() => this.loaded().viewers);
  /** The visitor settings the server last saved or sent, not the edits since. */
  protected readonly savedVisitors = linkedSignal<AudienceSettingsView>(() => this.loaded().visitors);
  /** Why the last public access change was refused, or null. */
  protected readonly message = signal<string | null>(null);
  /** Why the last save of the living people settings was refused, or null. */
  protected readonly livingMessage = signal<string | null>(null);

  private loaded(): AdminAccessView {
    const current = this.state();
    return current.status === 'ready' ? current.value : fallback;
  }

  protected turnOn(): void {
    askToConfirm(
      this.dialogs,
      {
        title: 'Turn on public access?',
        text: visitorAccessSummary(this.savedVisitors()),
        confirmLabel: 'Turn on',
      },
      () => this.set(true),
    );
  }

  protected turnOff(): void {
    this.set(false);
  }

  protected saveLiving(): void {
    this.livingMessage.set(null);
    const settings = { visitors: this.visitors(), viewers: this.viewers() };
    this.edit.setLivingPeople(settings).subscribe({
      next: () => this.savedVisitors.set(settings.visitors),
      error: (error: unknown) => this.livingMessage.set(writeMessage(error)),
    });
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
