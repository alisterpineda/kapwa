import { Component, computed, input, viewChild } from '@angular/core';
import { ContinueWidget } from './continue';
import { FamilyWidget } from './family';
import { HowRelatedWidget } from './how-related';
import { LatestChangesWidget } from './latest-changes';
import { LooseEndsWidget } from './loose-ends';
import { OnThisDayWidget } from './on-this-day';
import { OpenMemosWidget } from './open-memos';
import { PinnedWidget } from './pinned';
import { RecentCitationsWidget } from './recent-citations';
import { RecentPeopleWidget } from './recent-people';
import { SomeoneToMeetWidget } from './someone-to-meet';
import { SurnamesWidget } from './surnames';
import { DrawnKey } from './widgets';

/** The widget with the key, which loads what it shows for itself, so that one that fails leaves the others. */
@Component({
  selector: 'app-home-widget',
  imports: [ContinueWidget, FamilyWidget, HowRelatedWidget, LatestChangesWidget, LooseEndsWidget, OnThisDayWidget, OpenMemosWidget, PinnedWidget, RecentCitationsWidget, RecentPeopleWidget, SomeoneToMeetWidget, SurnamesWidget],
  // A widget that draws nothing takes no place in the grid.
  host: { class: 'block', '[class.hidden]': 'undrawn()' },
  template: `
    @let widget = key();
    @switch (widget) {
      @case ('continue') {
        <app-continue-widget />
      }
      @case ('loose-ends') {
        <app-loose-ends-widget />
      }
      @case ('latest-changes') {
        <app-latest-changes-widget />
      }
      @case ('open-memos') {
        <app-open-memos-widget />
      }
      @case ('pinned') {
        <app-pinned-widget />
      }
      @case ('on-this-day') {
        <app-on-this-day-widget />
      }
      @case ('family') {
        <app-family-widget />
      }
      @case ('someone-to-meet') {
        <app-someone-to-meet-widget />
      }
      @case ('how-related') {
        <app-how-related-widget />
      }
      @case ('surnames') {
        <app-surnames-widget />
      }
      @case ('recent-people') {
        <app-recent-people-widget />
      }
      @case ('recent-citations') {
        <app-recent-citations-widget />
      }
      @default never;
    }
  `,
})
export class HomeWidget {
  readonly key = input.required<DrawnKey>();
  private readonly family = viewChild(FamilyWidget);

  /** Whether the widget found nothing to show and draws nothing, not even its card, as only the family one does. */
  readonly undrawn = computed(() => this.family()?.undrawn() ?? false);
}
