import { Component, computed, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { Observable, catchError, forkJoin, map, of, switchMap } from 'rxjs';
import { HlmButton } from '@spartan-ng/helm/button';
import { ApiService } from '../core/api.service';
import { readBrowserSelf } from '../core/browser-self';
import { localToday } from '../core/dates';
import { PersonView } from '../core/models';
import { loadOnOpen, readyValue } from '../core/route-load';
import { SessionService } from '../core/session.service';
import { closestKin, yourWord } from '../persons/kinship-lines';
import { joinKnown, lifeOf, lifeYears, personName } from '../persons/person-lines';
import { meetLines } from './meet-lines';
import { WidgetCard } from './widget-card';
import { widgetTitle } from './widgets';

/** The person to meet, with what they are to the reader when that is known: "Your great-uncle". */
interface Someone {
  person: PersonView;
  kin: string | null;
}

/** Introduces one person of the tree who has died, a different one each day. */
@Component({
  selector: 'app-someone-to-meet-widget',
  imports: [HlmButton, RouterLink, WidgetCard],
  template: `
    <app-widget-card [heading]="title" [empty]="met()?.someone === null ? 'Nobody to meet yet.' : null" [state]="read.state()" what="the person to meet" (again)="read.reload()">
      @if (met()?.someone; as someone) {
        <div class="wrap-anywhere">
          <p class="font-medium">{{ nameOf(someone.person) }}</p>
          @if (about(); as line) {
            <p class="text-muted-foreground">{{ line }}</p>
          }
          @if (lines().length > 0) {
            <dl class="mt-3 grid grid-cols-[auto_minmax(0,1fr)] gap-x-4 gap-y-1">
              @for (line of lines(); track line.label) {
                <dt class="text-muted-foreground">{{ line.label }}</dt>
                <dd>{{ line.value }}</dd>
              }
            </dl>
          }
          <a hlmBtn variant="outline" size="sm" class="mt-4" [routerLink]="['/persons', someone.person.id]">Open page</a>
        </div>
      }
    </app-widget-card>
  `,
})
export class SomeoneToMeetWidget {
  protected readonly title = widgetTitle('someone-to-meet');
  private readonly api = inject(ApiService);
  private readonly session = inject(SessionService);

  /** The reader's date as the page opened. */
  private readonly today = localToday();
  protected readonly read = loadOnOpen(() =>
    this.api.homeSomeone(this.today, readBrowserSelf() ?? undefined).pipe(
      switchMap(({ personId }): Observable<Someone | null> => (personId ? forkJoin({ person: this.api.person(personId), kin: this.kinOf(personId) }) : of(null))),
      map((someone) => ({ someone })),
    ),
  );
  protected readonly met = readyValue(this.read.state);
  protected readonly lines = computed(() => {
    const person = this.met()?.someone?.person;
    return person ? meetLines(person) : [];
  });
  /** The person's life years and what they are to the reader, as far as either is known. */
  protected readonly about = computed(() => {
    const someone = this.met()?.someone;
    if (!someone) {
      return null;
    }
    return joinKnown([lifeYears(lifeOf(someone.person)), someone.kin]);
  });

  protected readonly nameOf = personName;

  /** What the person is to the reader, or null when the reader has not said who they are, the tree does not relate the two or it could not be read. */
  private kinOf(personId: string): Observable<string | null> {
    const selfId = this.session.user()?.personId;
    return selfId
      ? this.api.kinship(selfId, personId).pipe(
          map((view) => {
            const closest = closestKin(view);
            return closest && closest !== 'same' ? `${yourWord(closest)} ${closest.kin}` : null;
          }),
          catchError(() => of(null)),
        )
      : of(null);
  }
}
