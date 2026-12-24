import { NgTemplateOutlet } from '@angular/common';
import { Component, computed, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { HlmBadge } from '@spartan-ng/helm/badge';
import { HlmItemImports } from '@spartan-ng/helm/item';
import { KinshipConnectionView, KinshipView, RelatedPersonView } from '../core/models';
import { pathColumns } from './kinship-lines';
import { joinKnown, lifeYears, relatedName } from './person-lines';

/**
 * The path of one connection, running down from the shared ancestors in one box to the two people in a column each.
 * Between two boxes stands what the lower person is to the upper one, with what that link rests on.
 */
@Component({
  selector: 'app-kinship-path',
  imports: [NgTemplateOutlet, RouterLink, HlmBadge, HlmItemImports],
  host: { class: 'block max-w-xl' },
  template: `
    <div class="flex justify-center">
      <div hlmItem variant="outline" size="sm" class="top w-fit max-w-full justify-center gap-x-6" [class]="compared(path().top) ? 'border-primary bg-primary/10' : ''">
        @for (person of path().top; track person.personId) {
          <ng-container *ngTemplateOutlet="named; context: { $implicit: person }" />
        }
      </div>
    </div>
    <div class="grid items-start gap-x-3" [class]="path().columns.length > 1 ? 'grid-cols-2' : 'grid-cols-[minmax(0,1fr)]'">
      @for (rows of path().columns; track $index) {
        <div class="column flex min-w-0 flex-col items-center">
          @for (row of rows; track row.person.personId) {
            <div class="link max-w-full py-1.5 text-center text-xs text-muted-foreground wrap-anywhere">
              {{ linkText(row.word, row.marks) }}
              @if (row.challenged) {
                {{ ' ' }}<span hlmBadge variant="outline" class="h-auto max-w-full whitespace-normal">{{ row.challenged }}</span>
              }
            </div>
            <div hlmItem variant="outline" size="sm" class="w-fit max-w-full justify-center" [class]="compared([row.person]) ? 'border-primary bg-primary/10' : ''">
              <ng-container *ngTemplateOutlet="named; context: { $implicit: row.person }" />
            </div>
          }
        </div>
      }
    </div>

    <ng-template #named let-person>
      <div class="min-w-0 max-w-full text-center wrap-anywhere">
        <a class="font-medium no-underline hover:underline" [routerLink]="['/persons', person.personId]">{{ name(person) }}</a>
        @if (lifeYears(person.life); as years) {
          <div class="text-xs text-muted-foreground">{{ years }}</div>
        }
      </div>
    </ng-template>
  `,
})
export class KinshipPath {
  readonly view = input.required<KinshipView>();
  readonly connection = input.required<KinshipConnectionView>();

  protected readonly path = computed(() => pathColumns(this.view(), this.connection()));

  protected readonly name = relatedName;
  protected readonly lifeYears = lifeYears;

  /** Whether a box holds one of the two compared, which tints it. */
  protected compared(people: RelatedPersonView[]): boolean {
    const view = this.view();
    return people.some((p) => p.personId === view.personId || p.personId === view.otherPersonId);
  }

  protected linkText(word: string, marks: string[]): string {
    return joinKnown([word, ...marks]);
  }
}
