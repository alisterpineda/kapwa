import { NgTemplateOutlet } from '@angular/common';
import { Component, Directive, TemplateRef, inject, input, output } from '@angular/core';
import { Params, RouterLink } from '@angular/router';
import { HlmCardImports } from '@spartan-ng/helm/card';
import { HlmSkeletonImports } from '@spartan-ng/helm/skeleton';
import { ListFailed } from '../core/list-failed';
import { Loaded } from '../core/route-load';

/** Where a widget's card leads for more than it shows. */
export interface WidgetLink {
  text: string;
  path: string;
  query?: Params;
}

/** Around a widget that is being arranged: what its card then has before its title, and at its right in place of the link. */
@Directive({ selector: '[appWidgetFrame]' })
export class WidgetFrame {
  readonly parts = input.required<{ handle: TemplateRef<void>; actions: TemplateRef<void> }>({ alias: 'appWidgetFrame' });
}

/**
 * The card every widget of the home page is drawn in: its title, at its right a link to more, and, projected, what it
 * shows, in whose place it says that this is still loading or could not be loaded.
 */
@Component({
  selector: 'app-widget-card',
  imports: [HlmCardImports, HlmSkeletonImports, ListFailed, NgTemplateOutlet, RouterLink],
  host: { class: 'block' },
  template: `
    <section hlmCard [class]="frame ? 'border border-dashed ring-0' : ''">
      <header hlmCardHeader>
        <div class="flex min-w-0 items-center gap-1.5">
          <ng-container [ngTemplateOutlet]="frame?.parts()?.handle ?? null" />
          <h2 hlmCardTitle>{{ heading() }}</h2>
        </div>
        @if (frame) {
          <div hlmCardAction class="-my-1 -me-1 flex"><ng-container [ngTemplateOutlet]="frame.parts().actions" /></div>
        } @else if (link(); as more) {
          <a hlmCardAction class="text-muted-foreground no-underline hover:underline" [routerLink]="more.path" [queryParams]="more.query">{{ more.text }}</a>
        }
      </header>
      <div hlmCardContent>
        @switch (state().status) {
          @case ('loading') {
            <div class="space-y-3 py-1" role="status" aria-label="Loading">
              <hlm-skeleton class="h-4 w-3/4" />
              <hlm-skeleton class="h-4 w-1/2" />
              <hlm-skeleton class="h-4 w-2/3" />
            </div>
          }
          @case ('ready') {
            @if (empty(); as text) {
              <p class="text-muted-foreground">{{ text }}</p>
            } @else {
              <ng-content />
            }
          }
          @default {
            <app-list-failed [what]="what()" (again)="again.emit()" />
          }
        }
      </div>
    </section>
  `,
})
export class WidgetCard {
  /** Set while the widget is being arranged. */
  protected readonly frame = inject(WidgetFrame, { optional: true });
  readonly heading = input.required<string>();
  readonly link = input<WidgetLink | null>(null);
  /** How far the widget's load has come. A widget that loads nothing leaves it out. */
  readonly state = input<Loaded<unknown>>({ status: 'ready', value: null });
  /** What to say in place of the content when there is nothing to show, or null when there is. */
  readonly empty = input<string | null>(null);
  /** What could not be loaded when the load failed, as it reads after "Could not load". */
  readonly what = input('this');
  /** Fires when the user asks for a failed load again. */
  readonly again = output<void>();
}
