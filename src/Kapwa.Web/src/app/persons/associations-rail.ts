import { Component, computed, inject, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { HlmSeparator } from '@spartan-ng/helm/separator';
import { joinedList, label, rolePluralLabel } from '../core/labels';
import { AssociationView, PersonView } from '../core/models';
import { SessionService } from '../core/session.service';
import { relatedName, yearOf } from './person-lines';

/**
 * The person's ties drawn from the roles on citation names, one line each: what role they held and at which event, or
 * who held which role at the event they are about. Each line links to its citation. Shown when there is a line or the
 * user can edit.
 */
@Component({
  selector: 'app-associations-rail',
  imports: [RouterLink, HlmSeparator],
  host: { class: 'block' },
  template: `
    @if (shown()) {
      <hlm-separator class="my-5" />
      <section class="associations space-y-3">
        <header class="flex items-center justify-between gap-2">
          <h2 class="text-sm font-semibold">Associations</h2>
        </header>
        @if (person().associations.length > 0) {
          <ul class="divide-y divide-border/70">
            @for (line of person().associations; track $index) {
              <li class="association py-1.5 text-sm leading-snug first:pt-0 last:pb-0">
                @if (line.side === 'held') {
                  <a class="no-underline hover:underline" [routerLink]="['/citations', line.citationId]">{{ heldText(line) }}</a>
                } @else {
                  <a class="no-underline hover:underline" [routerLink]="['/citations', line.citationId]">{{ pluralRole(line) }}:</a>
                  @for (name of line.names; track name.citationNameId; let last = $last) {
                    {{ ' ' }}
                    @if (name.person; as linked) {
                      <a class="font-medium no-underline hover:underline" [routerLink]="['/persons', linked.personId]">{{ nameOf(name) }}</a>
                    } @else {
                      <span>{{ nameOf(name) }}</span>
                    }@if (!last) {,}
                  }
                }
              </li>
            }
          </ul>
        } @else {
          <p class="text-xs text-muted-foreground">None recorded</p>
        }
      </section>
    }
  `,
})
export class AssociationsRail {
  protected readonly session = inject(SessionService);
  readonly person = input.required<PersonView>();

  protected readonly shown = computed(() => this.person().associations.length > 0 || this.session.canEdit());

  protected pluralRole(line: AssociationView): string {
    return rolePluralLabel(line.role);
  }

  protected nameOf(name: AssociationView['names'][number]): string {
    return relatedName(name.person ?? name);
  }

  /** "Godparent at the baptism of Juan Cruz, 1914", or "Godparent in Libro 1, 1914" with no event. */
  protected heldText(line: AssociationView): string {
    const year = line.date ? `, ${yearOf(line.date)}` : '';
    if (line.eventType && line.about.length > 0) {
      return `${label(line.role)} at the ${label(line.eventType).toLowerCase()} of ${joinedList(line.about.map(relatedName))}${year}`;
    }
    return `${label(line.role)} in ${line.untrusted.sourceTitle ?? 'a citation'}${year}`;
  }
}
