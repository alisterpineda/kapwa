import { Component, computed, inject, linkedSignal, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideCheck, lucideRotateCcw, lucideTriangleAlert } from '@ng-icons/lucide';
import { HlmBadge } from '@spartan-ng/helm/badge';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmCardImports } from '@spartan-ng/helm/card';
import { HlmFieldImports } from '@spartan-ng/helm/field';
import { HlmInputGroupImports } from '@spartan-ng/helm/input-group';
import { HlmSwitch, HlmSwitchImports } from '@spartan-ng/helm/switch';
import { HlmTabsImports } from '@spartan-ng/helm/tabs';
import { ApiService } from '../core/api.service';
import { countText } from '../core/counts';
import { EditService, writeMessage } from '../core/edit.service';
import { ListFailed } from '../core/list-failed';
import { AdminAccessView, AudienceSettingsView, LivingPeopleSettingsView } from '../core/models';
import { OpenIssueCounts } from '../core/open-issue-counts';
import { loadOnOpen } from '../core/route-load';
import { SessionService } from '../core/session.service';
import { HasUnsavedChanges } from '../core/unsaved-changes.guard';
import { askToConfirm } from '../edit/open-dialog';
import { issuesListMemos, privacyIssuesWarning, showsVisitorsMore, visitorAccessSummary } from './access-summary';
import { AudienceFields } from './audience-fields';
import { AudiencePreview } from './audience-preview';
import { Confirmations } from '../edit/confirm-dialog';
import { HlmAlertImports } from '@spartan-ng/helm/alert';

const defaultVisitorsFallback: AudienceSettingsView = { level: 'masked', sourceFiles: false, memos: false };
const defaultViewersFallback: AudienceSettingsView = { level: 'visible', sourceFiles: true, memos: true };
/** What the signals hold while nothing has loaded. */
const fallback: AdminAccessView = {
  publicAccess: false,
  visitors: defaultVisitorsFallback,
  viewers: defaultViewersFallback,
  recentDeathYears: null,
  infersDeaths: false,
  inferredDeaths: 0,
  defaults: { visitors: defaultVisitorsFallback, viewers: defaultViewersFallback, infersDeaths: false },
};

function sameAudience(a: AudienceSettingsView, b: AudienceSettingsView): boolean {
  return a.level === b.level && a.sourceFiles === b.sourceFiles && a.memos === b.memos;
}

/** The settings as the page holds them: any level the server sends but visible is masked. */
function asAudience({ level, sourceFiles, memos }: AudienceSettingsView): AudienceSettingsView {
  return { level: level === 'visible' ? 'visible' : 'masked', sourceFiles, memos };
}

/** What the recent-deaths field's text means: unset when empty, a whole number from 1 to 110, or not valid. */
function parseRecentDeathYears(text: string): { valid: boolean; value: number | null } {
  const trimmed = text.trim();
  if (trimmed === '') {
    return { valid: true, value: null };
  }
  const value = /^\d+$/.test(trimmed) ? Number(trimmed) : NaN;
  return value >= 1 && value <= 110 ? { valid: true, value } : { valid: false, value: null };
}

function levelLabel(level: AudienceSettingsView['level']): string {
  return level.charAt(0).toUpperCase() + level.slice(1);
}

/**
 * Who may read the tree without signing in, which an admin turns on, after confirming, or off here, and how living
 * people show to visitors and to viewers, which one Save button sets. Says how many open privacy issues there are, since
 * those may show living people whatever the settings.
 */
@Component({
  imports: [
    HlmAlertImports,
    NgIcon,
    RouterLink,
    HlmBadge,
    HlmButton,
    HlmCardImports,
    HlmFieldImports,
    HlmInputGroupImports,
    HlmSwitchImports,
    HlmTabsImports,
    ListFailed,
    AudienceFields,
    AudiencePreview,
  ],
  providers: [provideIcons({ lucideCheck, lucideRotateCcw, lucideTriangleAlert })],
  host: {
    '(window:beforeunload)': 'onBeforeUnload($event)',
  },
  template: `
    <div class="max-w-4xl space-y-6 pb-8">
      <h1 class="text-2xl font-semibold tracking-tight">Access</h1>

      @if (state(); as current) {
        @if (current.status === 'failed') {
          <app-list-failed what="the settings" (again)="settings.reload()" />
        } @else if (current.status === 'ready') {
          @let on = publicAccess();

          <!-- Public access -->
          <section hlmCard aria-labelledby="public-access-heading">
            <div hlmCardHeader>
                <div class="flex items-center gap-2">
                  <h2 hlmCardTitle id="public-access-heading">Public access</h2>
                  <span hlmBadge variant="secondary" class="gap-1.5">
                    <span
                      class="size-1.5 rounded-full"
                      [class]="on ? 'bg-emerald-500' : 'bg-muted-foreground/50'"
                      aria-hidden="true"
                    ></span>
                    {{ on ? 'On' : 'Off' }}
                  </span>
                </div>
                <p hlmCardDescription>
                  Anyone with this site's address can read the tree without signing in. Only signed-in editors and admins can change the
                  tree.
                </p>
              <div hlmCardAction>
                <hlm-switch
                  #publicSwitch
                  inputId="public-access-switch"
                  aria-label="Public access"
                  [checked]="on"
                  (checkedChange)="togglePublic($event, publicSwitch)"
                />
              </div>
            </div>

            @if (openPrivacy(); as count) {
              <div hlmCardContent>
                <div hlmAlert role="status">
                  <ng-icon name="lucideTriangleAlert" aria-hidden="true" />
                  <div hlmAlertDescription>
                    {{ privacyIssuesWarning(count) }} Check {{ count === 1 ? 'it' : 'them' }} in <a routerLink="/issues">Issues</a>.
                  </div>
                </div>
              </div>
            }

            @if (message(); as text) {
              <div hlmCardContent>
                <div hlmAlert variant="destructive">{{ text }}</div>
              </div>
            }
          </section>

          <!-- Living people -->
          <section hlmCard class="gap-0" aria-labelledby="living-people-heading">
            <hlm-tabs [tab]="activeTab()" (tabActivated)="activeTab.set($any($event))" class="gap-0">
              <div hlmCardHeader class="border-b">
                <h2 hlmCardTitle id="living-people-heading">Living people</h2>
                <p hlmCardDescription>Editors and admins always see everyone. People whose life status is unknown count as living.</p>
                <div hlmCardAction class="flex flex-wrap items-center justify-end gap-2">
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
                </div>
              </div>

              <div class="space-y-5 border-b p-4">
                <hlm-field orientation="horizontal">
                  <hlm-field-content>
                    <label hlmFieldLabel class="cursor-pointer" for="infers-deaths">Infer deaths</label>
                    <hlm-field-description>
                      Show people with no recorded death in full when their facts or close family put their birth more than 110 years
                      ago. Off, only their own birth or baptism counts.{{ inferredText() }}
                    </hlm-field-description>
                  </hlm-field-content>
                  <hlm-switch inputId="infers-deaths" [checked]="infersDeaths()" (checkedChange)="infersDeaths.set($event)" />
                </hlm-field>
                <hlm-field orientation="horizontal" class="border-border border-t pt-5">
                  <hlm-field-content>
                    <label hlmFieldLabel for="recent-death-years">Treat recent deaths as living</label>
                    <hlm-field-description>
                      People who died within this many years show as living people do. A death with no date counts as recent unless
                      the person was born more than 110 years ago.
                    </hlm-field-description>
                    @if (!recentDeaths().valid) {
                      <hlm-field-error forceShow>Enter a whole number from 1 to 110, or leave it empty.</hlm-field-error>
                    }
                  </hlm-field-content>
                  <div hlmInputGroup class="w-28 shrink-0">
                    <input
                      hlmInputGroupInput
                      id="recent-death-years"
                      type="text"
                      inputmode="numeric"
                      placeholder="Off"
                      [value]="recentDeathText()"
                      [attr.data-matches-spartan-invalid]="recentDeaths().valid ? null : 'true'"
                      (input)="recentDeathText.set($any($event.target).value)"
                    />
                    @if (recentDeathText().trim() !== '') {
                      <div hlmInputGroupAddon align="inline-end">
                        <span hlmInputGroupText>years</span>
                      </div>
                    }
                  </div>
                </hlm-field>
              </div>

              <div class="px-4 pt-4">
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

              @if (!on && activeTab() === 'visitors') {
                <p class="text-muted-foreground px-4 pt-3 text-xs">
                  Public access is off — visitor settings apply once turned on.
                </p>
              }

              <div hlmTabsContent="visitors" class="mt-0 grid divide-y lg:grid-cols-12 lg:divide-x lg:divide-y-0">
                <div class="p-4 lg:col-span-7">
                  <app-audience-fields audience="Visitors" [memosListed]="memosListed()" [(value)]="visitors" />
                </div>
                <div class="bg-muted/20 p-4 lg:col-span-5">
                  <app-audience-preview [value]="visitors()" />
                </div>
              </div>

              <div hlmTabsContent="viewers" class="mt-0 grid divide-y lg:grid-cols-12 lg:divide-x lg:divide-y-0">
                <div class="p-4 lg:col-span-7">
                  <app-audience-fields audience="Viewers" [memosListed]="memosListed()" [(value)]="viewers" />
                </div>
                <div class="bg-muted/20 p-4 lg:col-span-5">
                  <app-audience-preview [value]="viewers()" />
                </div>
              </div>
            </hlm-tabs>

            @if (livingMessage(); as text) {
              <div hlmCardContent class="border-t py-3">
                <div hlmAlert variant="destructive">{{ text }}</div>
              </div>
            }

            <div hlmCardFooter class="justify-between gap-3">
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
                <button hlmBtn type="button" size="sm" [disabled]="!dirty() || !recentDeaths().valid" (click)="saveLiving()">Save</button>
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
  private readonly confirmations = inject(Confirmations);
  private readonly issueCounts = inject(OpenIssueCounts);

  protected readonly levelLabel = levelLabel;
  protected readonly privacyIssuesWarning = privacyIssuesWarning;
  /** How many open privacy issues there are, or 0 while that is not known. */
  protected readonly openPrivacy = computed(() => this.issueCounts.counts()?.openPrivacy ?? 0);
  protected readonly activeTab = signal<'visitors' | 'viewers'>('visitors');

  protected readonly settings = loadOnOpen(() => this.api.adminAccess());
  protected readonly state = this.settings.state;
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
  /** The recent-deaths number the server last saved or sent, or null while unset. */
  protected readonly savedRecentDeathYears = linkedSignal<number | null>(() => this.loaded().recentDeathYears ?? null);
  /** The recent-deaths field's text, as typed. */
  protected readonly recentDeathText = linkedSignal(() => String(this.loaded().recentDeathYears ?? ''));
  /** Whether deaths are inferred, as the server last saved or sent it. */
  protected readonly savedInfersDeaths = linkedSignal(() => this.loaded().infersDeaths);
  /** Whether deaths are inferred, as edited here, which Save sends. */
  protected readonly infersDeaths = linkedSignal(() => this.loaded().infersDeaths);
  /** How many people inferring deaths shows in full, or null when they were counted with another recent-deaths number than this. */
  private inferredDeaths(years: number | null): number | null {
    const { recentDeathYears, inferredDeaths } = this.loaded();
    return years === (recentDeathYears ?? null) ? inferredDeaths : null;
  }
  protected readonly inferredText = computed(() => {
    const count = this.inferredDeaths(this.recentDeaths().value);
    return count === null ? '' : ` This applies to ${countText(count, 'person', 'people')} now.`;
  });
  /** What the field's text means. */
  protected readonly recentDeaths = computed(() => parseRecentDeathYears(this.recentDeathText()));
  /** Server-defined defaults. */
  protected readonly defaultVisitors = computed(() => this.loaded().defaults?.visitors ?? defaultVisitorsFallback);
  protected readonly defaultViewers = computed(() => this.loaded().defaults?.viewers ?? defaultViewersFallback);
  protected readonly defaultInfersDeaths = computed(() => this.loaded().defaults?.infersDeaths ?? false);
  /** Whether Issues lists memos about living people under the saved settings. */
  protected readonly memosListed = computed(() => issuesListMemos(this.savedVisitors(), this.savedViewers()));
  /** Whether either audience has edits not yet saved. */
  protected readonly dirty = computed(
    () =>
      !sameAudience(this.visitors(), this.savedVisitors()) ||
      !sameAudience(this.viewers(), this.savedViewers()) ||
      this.infersDeaths() !== this.savedInfersDeaths() ||
      !this.recentDeaths().valid ||
      this.recentDeaths().value !== this.savedRecentDeathYears(),
  );
  /** Whether both audiences currently match the server defaults, inferring deaths does too and the recent-deaths field is empty. */
  protected readonly atDefaults = computed(
    () =>
      sameAudience(this.visitors(), this.defaultVisitors()) &&
      sameAudience(this.viewers(), this.defaultViewers()) &&
      this.infersDeaths() === this.defaultInfersDeaths() &&
      this.recentDeathText().trim() === '',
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
    if (current.status !== 'ready') {
      return fallback;
    }
    const { visitors, viewers } = current.value;
    return { ...current.value, visitors: asAudience(visitors), viewers: asAudience(viewers) };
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
      this.confirmations,
      {
        title: 'Turn on public access?',
        text: visitorAccessSummary(
          this.savedVisitors(),
          this.openPrivacy(),
          false,
          this.savedInfersDeaths() ? { count: this.inferredDeaths(this.savedRecentDeathYears()) } : null,
        ),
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
    this.infersDeaths.set(this.savedInfersDeaths());
    this.recentDeathText.set(String(this.savedRecentDeathYears() ?? ''));
  }

  /** Stages the server's default living-people settings into the form so the admin can review and Save. */
  protected resetToDefaults(): void {
    this.livingMessage.set(null);
    this.justSaved.set(false);
    this.visitors.set(this.defaultVisitors());
    this.viewers.set(this.defaultViewers());
    this.infersDeaths.set(this.defaultInfersDeaths());
    this.recentDeathText.set('');
  }

  protected saveLiving(): void {
    this.livingMessage.set(null);
    this.justSaved.set(false);
    const years = this.recentDeaths();
    if (!years.valid) {
      return;
    }
    const settings: LivingPeopleSettingsView = {
      visitors: this.visitors(),
      viewers: this.viewers(),
      recentDeathYears: years.value,
      infersDeaths: this.infersDeaths(),
    };
    const saved = {
      visitors: this.savedVisitors(),
      recentDeathYears: this.savedRecentDeathYears(),
      infersDeaths: this.savedInfersDeaths(),
    };
    if (this.publicAccess() && showsVisitorsMore(saved, settings)) {
      askToConfirm(
        this.confirmations,
        {
          title: 'Show visitors more?',
          text: visitorAccessSummary(
            settings.visitors,
            0,
            issuesListMemos(settings.visitors) && !this.memosListed(),
            settings.infersDeaths ? { count: this.inferredDeaths(settings.recentDeathYears) } : null,
          ),
          confirmLabel: 'Save',
        },
        () => this.putLiving(settings),
      );
    } else {
      this.putLiving(settings);
    }
  }

  private putLiving(settings: LivingPeopleSettingsView): void {
    this.edit.setLivingPeople(settings).subscribe({
      next: () => {
        this.savedVisitors.set(settings.visitors);
        this.savedViewers.set(settings.viewers);
        this.savedRecentDeathYears.set(settings.recentDeathYears);
        this.savedInfersDeaths.set(settings.infersDeaths);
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
