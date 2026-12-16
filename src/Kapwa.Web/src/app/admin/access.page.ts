import { Component, computed, inject, linkedSignal, signal } from '@angular/core';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideCheck, lucideRotateCcw } from '@ng-icons/lucide';
import { map, of } from 'rxjs';
import { HlmBadge } from '@spartan-ng/helm/badge';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmCardImports } from '@spartan-ng/helm/card';
import { HlmDialogService } from '@spartan-ng/helm/dialog';
import { HlmSeparator } from '@spartan-ng/helm/separator';
import { HlmSwitch, HlmSwitchImports } from '@spartan-ng/helm/switch';
import { HlmTabsImports } from '@spartan-ng/helm/tabs';
import { ApiService } from '../core/api.service';
import { EditService, writeMessage } from '../core/edit.service';
import { LoadFailed } from '../core/load-failed';
import { AdminAccessView, AudienceSettingsView } from '../core/models';
import { Loaded, loadOn } from '../core/route-load';
import { SessionService } from '../core/session.service';
import { HasUnsavedChanges } from '../core/unsaved-changes.guard';
import { askToConfirm } from '../edit/open-dialog';
import { visitorAccessSummary } from './access-summary';
import { AudienceFields } from './audience-fields';
import { AudiencePreview } from './audience-preview';

const defaultVisitorsFallback: AudienceSettingsView = {
  level: 'masked',
  givenName: 'hidden',
  surname: 'full',
  facts: false,
  relationships: true,
  photo: false,
  notes: false,
  externalIds: false,
  citationsInFull: false,
  sourceFiles: false,
};
const defaultViewersFallback: AudienceSettingsView = {
  ...defaultVisitorsFallback,
  level: 'visible',
  sourceFiles: true,
};
/** What the signals hold while nothing has loaded. */
const fallback: AdminAccessView = {
  publicAccess: false,
  visitors: defaultVisitorsFallback,
  viewers: defaultViewersFallback,
  defaults: { visitors: defaultVisitorsFallback, viewers: defaultViewersFallback },
};

function sameAudience(a: AudienceSettingsView, b: AudienceSettingsView): boolean {
  return (
    a.level === b.level &&
    a.givenName === b.givenName &&
    a.surname === b.surname &&
    a.facts === b.facts &&
    a.relationships === b.relationships &&
    a.photo === b.photo &&
    a.notes === b.notes &&
    a.externalIds === b.externalIds &&
    a.citationsInFull === b.citationsInFull &&
    a.sourceFiles === b.sourceFiles
  );
}

function levelLabel(level: AudienceSettingsView['level']): string {
  return level.charAt(0).toUpperCase() + level.slice(1);
}

/**
 * Who may read the tree without signing in, which an admin turns on, after confirming, or off here, and how living
 * people show to visitors and to viewers, which one Save button sets.
 */
@Component({
  imports: [
    NgIcon,
    HlmBadge,
    HlmButton,
    HlmCardImports,
    HlmSeparator,
    HlmSwitchImports,
    HlmTabsImports,
    LoadFailed,
    AudienceFields,
    AudiencePreview,
  ],
  providers: [provideIcons({ lucideCheck, lucideRotateCcw })],
  host: {
    '(window:beforeunload)': 'onBeforeUnload($event)',
  },
  template: `
    <div class="max-w-4xl space-y-6 pb-8">
      <h1 class="text-2xl font-semibold tracking-tight">Access</h1>

      @if (state(); as current) {
        @if (current.status === 'failed') {
          <app-load-failed />
        } @else if (current.status === 'ready') {
          @let on = publicAccess();

          <!-- Public access -->
          <section hlmCard class="gap-0 py-0" aria-labelledby="public-access-heading">
            <div class="flex flex-col justify-between gap-4 p-5 sm:flex-row sm:items-center">
              <div class="min-w-0 space-y-1">
                <div class="flex items-center gap-2">
                  <h2 class="text-base font-semibold" id="public-access-heading">Public access</h2>
                  <span hlmBadge variant="secondary" class="gap-1.5">
                    <span
                      class="size-1.5 rounded-full"
                      [class]="on ? 'bg-emerald-500' : 'bg-muted-foreground/50'"
                      aria-hidden="true"
                    ></span>
                    {{ on ? 'On' : 'Off' }}
                  </span>
                </div>
                <p class="text-muted-foreground text-sm">
                  Anyone with this site's address can read the tree without signing in. Only signed-in editors and admins can change the
                  tree.
                </p>
              </div>
              <hlm-switch
                #publicSwitch
                class="shrink-0"
                inputId="public-access-switch"
                aria-label="Public access"
                [checked]="on"
                (checkedChange)="togglePublic($event, publicSwitch)"
              />
            </div>

            @if (message(); as text) {
              <div class="px-5 pb-4">
                <p class="text-destructive text-sm" role="alert">{{ text }}</p>
              </div>
            }
          </section>

          <!-- Living people -->
          <section hlmCard class="gap-0 overflow-hidden py-0" aria-labelledby="living-people-heading">
            <hlm-tabs [tab]="activeTab()" (tabActivated)="activeTab.set($any($event))" class="gap-0">
              <div class="border-border flex flex-wrap items-center justify-between gap-3 border-b px-5 py-4">
                <div>
                  <h2 class="text-base font-semibold" id="living-people-heading">Living people</h2>
                  <p class="text-muted-foreground text-xs">Editors and admins always see everyone.</p>
                </div>
                <div class="flex flex-wrap items-center gap-2">
                  @if (!atDefaults()) {
                    <button
                      hlmBtn
                      type="button"
                      variant="ghost"
                      size="sm"
                      class="text-muted-foreground hover:text-foreground gap-1.5"
                      (click)="resetToDefaults()"
                    >
                      <ng-icon name="lucideRotateCcw" class="text-xs" aria-hidden="true" />
                      <span>Reset to defaults</span>
                    </button>
                  }
                  <hlm-tabs-list>
                    <button hlmTabsTrigger="visitors" type="button" class="gap-1.5 px-3">
                      <span>Visitors</span>
                      <span class="text-muted-foreground text-xs font-normal">{{ levelLabel(visitors().level) }}</span>
                    </button>
                    <button hlmTabsTrigger="viewers" type="button" class="gap-1.5 px-3">
                      <span>Viewers</span>
                      <span class="text-muted-foreground text-xs font-normal">{{ levelLabel(viewers().level) }}</span>
                    </button>
                  </hlm-tabs-list>
                </div>
              </div>

              @if (!on && activeTab() === 'visitors') {
                <p class="text-muted-foreground px-5 pt-3 text-xs">
                  Public access is off — visitor settings apply once turned on.
                </p>
              }

              <div hlmTabsContent="visitors" class="mt-0 grid divide-y lg:grid-cols-12 lg:divide-x lg:divide-y-0">
                <div class="p-5 lg:col-span-7">
                  <app-audience-fields audience="Visitors" [(value)]="visitors" />
                </div>
                <div class="bg-muted/20 p-5 lg:col-span-5">
                  <app-audience-preview [value]="visitors()" />
                </div>
              </div>

              <div hlmTabsContent="viewers" class="mt-0 grid divide-y lg:grid-cols-12 lg:divide-x lg:divide-y-0">
                <div class="p-5 lg:col-span-7">
                  <app-audience-fields audience="Viewers" [(value)]="viewers" />
                </div>
                <div class="bg-muted/20 p-5 lg:col-span-5">
                  <app-audience-preview [value]="viewers()" />
                </div>
              </div>
            </hlm-tabs>

            @if (livingMessage(); as text) {
              <div class="border-t px-5 py-3">
                <p class="text-destructive text-sm" role="alert">{{ text }}</p>
              </div>
            }

            <hlm-separator />
            <div class="bg-muted/30 flex items-center justify-between gap-3 px-5 py-3">
              <div class="flex items-center gap-2 text-xs">
                @if (dirty()) {
                  <span class="bg-primary inline-block size-1.5 rounded-full" aria-hidden="true"></span>
                  <span class="font-medium">Unsaved changes</span>
                } @else if (justSaved()) {
                  <ng-icon name="lucideCheck" class="text-sm" aria-hidden="true" />
                  <span class="font-medium">Saved</span>
                }
              </div>
              <div class="flex items-center gap-2">
                @if (dirty()) {
                  <button hlmBtn type="button" variant="outline" size="sm" (click)="discardLiving()">Discard</button>
                }
                <button hlmBtn type="button" size="sm" [disabled]="!dirty()" (click)="saveLiving()">Save</button>
              </div>
            </div>
          </section>
        }
      }
    </div>
  `,
})
export class AccessPage implements HasUnsavedChanges {
  private readonly api = inject(ApiService);
  private readonly edit = inject(EditService);
  private readonly session = inject(SessionService);
  private readonly dialogs = inject(HlmDialogService);

  protected readonly levelLabel = levelLabel;
  protected readonly activeTab = signal<'visitors' | 'viewers'>('visitors');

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
  /** The viewer settings the server last saved or sent, not the edits since. */
  protected readonly savedViewers = linkedSignal<AudienceSettingsView>(() => this.loaded().viewers);
  /** Server-defined defaults for both audiences. */
  protected readonly defaultVisitors = computed(() => this.loaded().defaults?.visitors ?? defaultVisitorsFallback);
  protected readonly defaultViewers = computed(() => this.loaded().defaults?.viewers ?? defaultViewersFallback);
  /** Whether either audience has edits not yet saved. */
  protected readonly dirty = computed(
    () => !sameAudience(this.visitors(), this.savedVisitors()) || !sameAudience(this.viewers(), this.savedViewers()),
  );
  /** Whether both audiences currently match the server defaults. */
  protected readonly atDefaults = computed(
    () => sameAudience(this.visitors(), this.defaultVisitors()) && sameAudience(this.viewers(), this.defaultViewers()),
  );
  /** Why the last public access change was refused, or null. */
  protected readonly message = signal<string | null>(null);
  /** Why the last save of the living people settings was refused, or null. */
  protected readonly livingMessage = signal<string | null>(null);
  /** Shows a brief Saved indicator right after a successful living-people save. */
  protected readonly justSaved = signal(false);

  /** Used by `unsavedChangesGuard` to warn before navigating away with unsaved edits. */
  hasUnsavedChanges(): boolean {
    return this.dirty();
  }

  protected onBeforeUnload(event: BeforeUnloadEvent): void {
    if (this.dirty()) {
      event.preventDefault();
    }
  }

  private loaded(): AdminAccessView {
    const current = this.state();
    return current.status === 'ready' ? current.value : fallback;
  }

  protected togglePublic(next: boolean, sw: HlmSwitch): void {
    if (next) {
      this.turnOn(sw);
    } else {
      this.turnOff(sw);
    }
  }

  protected turnOn(sw?: HlmSwitch): void {
    askToConfirm(
      this.dialogs,
      {
        title: 'Turn on public access?',
        text: visitorAccessSummary(this.savedVisitors()),
        confirmLabel: 'Turn on',
      },
      () => this.set(true, sw),
      () => sw?.checked.set(false),
    );
  }

  protected turnOff(sw?: HlmSwitch): void {
    this.set(false, sw);
  }

  protected discardLiving(): void {
    this.livingMessage.set(null);
    this.justSaved.set(false);
    this.visitors.set(this.savedVisitors());
    this.viewers.set(this.savedViewers());
  }

  /** Stages the server's default living-people settings into the form so the admin can review and Save. */
  protected resetToDefaults(): void {
    this.livingMessage.set(null);
    this.justSaved.set(false);
    this.visitors.set(this.defaultVisitors());
    this.viewers.set(this.defaultViewers());
  }

  protected saveLiving(): void {
    this.livingMessage.set(null);
    this.justSaved.set(false);
    const settings = { visitors: this.visitors(), viewers: this.viewers() };
    this.edit.setLivingPeople(settings).subscribe({
      next: () => {
        this.savedVisitors.set(settings.visitors);
        this.savedViewers.set(settings.viewers);
        this.justSaved.set(true);
      },
      error: (error: unknown) => this.livingMessage.set(writeMessage(error)),
    });
  }

  private set(on: boolean, sw?: HlmSwitch): void {
    this.message.set(null);
    this.edit.setPublicAccess(on).subscribe({
      next: () => {
        this.publicAccess.set(on);
        this.session.publicAccess.set(on);
        sw?.checked.set(on);
      },
      error: (error: unknown) => {
        sw?.checked.set(this.publicAccess());
        this.message.set(writeMessage(error));
      },
    });
  }
}
