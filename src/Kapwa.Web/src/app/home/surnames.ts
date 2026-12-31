import { Component, computed, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { HlmProgressImports } from '@spartan-ng/helm/progress';
import { ApiService } from '../core/api.service';
import { loadOnOpen, readyValue } from '../core/route-load';
import { WidgetCard } from './widget-card';
import { widgetTitle } from './widgets';

/** How many surnames are listed. */
const shownCount = 5;

/** The most common surnames, each with how many people have it, leading to those people. */
@Component({
  selector: 'app-surnames-widget',
  imports: [HlmProgressImports, RouterLink, WidgetCard],
  template: `
    <app-widget-card [heading]="title" [link]="{ text: 'All people', path: '/persons' }" [empty]="common()?.length === 0 ? 'No surnames yet.' : null" [state]="found.state()" what="the surnames" (again)="found.reload()">
      @if (common(); as surnames) {
        <ul class="space-y-2">
          @for (surname of surnames; track surname.untrusted.surname) {
            <li class="grid grid-cols-[minmax(0,1fr)_minmax(0,1fr)_auto] items-center gap-3">
              <a class="truncate font-medium no-underline hover:underline" routerLink="/persons" [queryParams]="{ surname: surname.untrusted.surname }">{{ surname.untrusted.surname }}</a>
              {{ ' ' }}<hlm-progress aria-hidden="true" [value]="surname.count" [max]="surnames[0].count"><hlm-progress-indicator /></hlm-progress>
              <span class="text-muted-foreground text-end tabular-nums">{{ surname.count }}</span>
            </li>
          }
        </ul>
      }
    </app-widget-card>
  `,
})
export class SurnamesWidget {
  protected readonly title = widgetTitle('surnames');
  private readonly api = inject(ApiService);

  protected readonly found = loadOnOpen(() => this.api.personSurnames({}));
  private readonly answer = readyValue(this.found.state);
  /** The first of the surnames, which come with the most common first. */
  protected readonly common = computed(() => this.answer()?.surnames.slice(0, shownCount));
}
