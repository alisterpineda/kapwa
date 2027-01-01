import { Component, computed, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { KinshipConnectionView, KinshipView, TreePersonView } from '../core/models';
import { KinAbout } from './kin-about';
import { KinMarks } from './kin-marks';
import { KinLine, isCompared, kinLine, layPath, pathStops } from './kinship-lines';
import { PersonAvatar } from './person-avatar';
import { relatedName } from './person-lines';

/**
 * The path of one connection as a walk from the one person to the other, a person to a row, for a phone, which has no
 * room for the chart. Non-birth and challenged links and those by a possible match are dashed, with challenged links tinted in warning amber. A couple
 * stands on a band, as on the chart, with no line between them.
 */
@Component({
  selector: 'app-kinship-path',
  imports: [RouterLink, KinAbout, KinMarks, PersonAvatar],
  host: { class: 'block' },
  template: `
    <ol>
      @for (stop of stops(); track $index) {
        <li>
          <div class="grid gap-2" [class]="stop.couple || areCouple(stop.people) ? 'couple -mx-1.5 rounded-[14px] bg-muted-foreground/7 p-1.5 dark:bg-muted-foreground/12' : ''">
            @for (person of stop.people; track person.personId) {
              @if ($index > 0 && stop.couple; as couple) {
                <div class="couple-word flex flex-wrap items-center gap-2 pl-[52px] text-sm text-muted-foreground">
                  <span class="mr-auto">{{ couple.text }}</span>
                  <app-kin-marks [marks]="couple.marks" />
                </div>
              }
              <div class="flex items-center gap-3">
                <span class="flex rounded-full" [class]="compared(person) ? 'ring-2 ring-primary' : ''"><app-person-avatar [person]="person" size="lg" /></span>
                <div class="min-w-0 wrap-anywhere">
                  <a class="font-medium no-underline hover:underline" [routerLink]="['/persons', person.personId]">{{ name(person) }}</a>
                  <app-kin-about class="block" [line]="about(person)" />
                </div>
              </div>
            }
          </div>
          @if (stop.next; as next) {
            <div class="next ml-[19px] flex flex-wrap items-center gap-2 border-l py-3 pl-8 text-sm text-muted-foreground {{ next.dashed ? 'border-dashed' : '' }} {{ next.challenged ? 'border-warning' : 'border-muted-foreground/50' }}">
              <span class="mr-auto">{{ next.text }}</span>
              <app-kin-marks [marks]="next.marks" />
            </div>
          }
        </li>
      }
    </ol>
  `,
})
export class KinshipPath {
  readonly view = input.required<KinshipView>();
  readonly connection = input.required<KinshipConnectionView>();

  protected readonly stops = computed(() => pathStops(layPath(this.view(), this.connection())));
  protected readonly name = relatedName;

  protected about(person: TreePersonView): KinLine {
    return kinLine(this.view(), person, this.connection());
  }

  /** Whether a stop is of two people recorded as a couple, whom a band shows as such, as on the chart. */
  protected areCouple(people: TreePersonView[]): boolean {
    const [first, second, ...more] = people.map((p) => p.personId);
    return more.length === 0 && this.view().couples.some((c) => [c.personId, c.partnerPersonId].includes(first) && [c.personId, c.partnerPersonId].includes(second));
  }

  protected compared(person: TreePersonView): boolean {
    return isCompared(this.view(), person);
  }
}
