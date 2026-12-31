import { Component, computed, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideX } from '@ng-icons/lucide';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmItemImports } from '@spartan-ng/helm/item';
import { ApiService } from '../core/api.service';
import { closeBrowserSelfQuestion, readBrowserSelf, readBrowserSelfQuestionClosed } from '../core/browser-self';
import { EditService } from '../core/edit.service';
import { loadOnOpen, readyValue } from '../core/route-load';
import { SessionService } from '../core/session.service';
import { Toasts } from '../core/toasts';
import { relatedName } from '../persons/person-lines';
import { FamilyChart } from './family-chart';
import { WidgetCard, WidgetFrame, WidgetLink } from './widget-card';
import { widgetTitle } from './widgets';

/**
 * The reader's parents and grandparents, or the family of the tree's starting person for a reader who is not shown their
 * own, with the question of who they are above it until they answer or close it. With no family to show it draws
 * nothing, and `undrawn` says so, except in Customize, where its card says that there is none.
 */
@Component({
  selector: 'app-family-widget',
  imports: [FamilyChart, HlmButton, HlmItemImports, NgIcon, RouterLink, WidgetCard],
  providers: [provideIcons({ lucideX })],
  host: { class: 'block' },
  template: `
    @if (!undrawn()) {
      <app-widget-card
        [heading]="title()"
        [link]="link()"
        [empty]="none() ? 'There is no family to show you here yet.' : null"
        [state]="read.state()"
        what="the family"
        (again)="read.reload()"
      >
        @if (none() ? null : family(); as shown) {
          @if (asks()) {
            <div hlmItem variant="muted" class="family-question mb-4">
              <div hlmItemContent>
                <div hlmItemTitle>Are you in this tree?</div>
                <p hlmItemDescription>Say who you are, and this shows your own parents and grandparents.</p>
              </div>
              <div hlmItemActions>
                <a hlmBtn variant="outline" size="sm" routerLink="/preferences" [queryParams]="{ show: 'matches' }">Find yourself</a>
                <button hlmBtn type="button" variant="ghost" size="icon-sm" aria-label="Close" (click)="close()"><ng-icon name="lucideX" /></button>
              </div>
            </div>
          }
          <app-family-chart [family]="shown" />
        }
      </app-widget-card>
    }
  `,
})
export class FamilyWidget {
  private readonly api = inject(ApiService);
  private readonly edit = inject(EditService);
  private readonly session = inject(SessionService);
  private readonly toasts = inject(Toasts);
  private readonly frame = inject(WidgetFrame, { optional: true });

  protected readonly read = loadOnOpen(() => this.api.homeFamily(readBrowserSelf() ?? undefined));
  protected readonly family = readyValue(this.read.state);
  protected readonly none = computed(() => this.family()?.kind === 'none');
  readonly undrawn = computed(() => this.none() && !this.frame);
  /** The person the chart starts from. */
  private readonly root = computed(() => this.family()?.starting?.root.person ?? this.family()?.own?.slots[0]);
  protected readonly link = computed<WidgetLink | null>(() => {
    const root = this.root();
    return root ? { text: 'Open the tree', path: `/persons/${root.personId}/tree` } : null;
  });
  protected readonly title = computed(() => {
    const family = this.family();
    if (!family?.starting) {
      return widgetTitle('family');
    }
    return family.surname ? `The ${family.surname} family` : `${relatedName(family.starting.root.person)}'s family`;
  });

  /** Whether the question was closed: here, or before in this browser for a shared password's session. The server knows of an account's. */
  private readonly closed = signal(this.session.user()?.sharedPassword === true && readBrowserSelfQuestionClosed());
  protected readonly asks = computed(() => this.family()?.asksWho === true && !this.closed());

  protected close(): void {
    this.closed.set(true);
    if (this.session.user()?.sharedPassword) {
      closeBrowserSelfQuestion();
    } else {
      this.edit.closeHomeCard().subscribe({ error: () => this.toasts.error('Could not close this for good') });
    }
  }
}
