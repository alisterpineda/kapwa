import { Component, computed, inject, linkedSignal } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmDialogService } from '@spartan-ng/helm/dialog';
import { HlmTableImports } from '@spartan-ng/helm/table';
import { Subject, tap } from 'rxjs';
import { ApiService } from '../core/api.service';
import { PlaceChildView, PlacePageView } from '../core/models';
import { label } from '../core/labels';
import { SessionService } from '../core/session.service';
import { LoadFailed } from '../core/load-failed';
import { loadByRoute, namePageWhenLoaded, readyValue } from '../core/route-load';
import { openEditDialog } from '../edit/open-dialog';
import { CitationChip } from '../persons/citation-chip';
import { relatedName } from '../persons/person-lines';
import { DeletePlaceDialog } from './delete-place-dialog';
import { MergePlaceDialog } from './merge-place-dialog';
import { PlaceDialog } from './place-dialog';
import {
  childCountsText,
  dateCellText,
  distinctCitationLinks,
  placeCountsText,
  typeCounts,
  visibleFacts,
  whoOf,
} from './place-lines';

/** One place: where it sits, the facts recorded there, and the places under it. */
@Component({
  imports: [LoadFailed, RouterLink, HlmButton, HlmTableImports, CitationChip],
  template: `
    @switch (state().status) {
      @case ('missing') {
        <p>No such place.</p>
      }
      @case ('failed') {
        <app-load-failed />
      }
      @case ('ready') {
        @if (ready(); as place) {
          <header class="mb-4 space-y-1">
            <div class="flex items-center gap-2">
              <h1 class="mr-auto text-2xl font-semibold">{{ place.untrusted.name }}</h1>
              @if (session.canEdit()) {
                <button hlmBtn type="button" variant="outline" size="sm" (click)="edit(place)">Edit</button>
                <button hlmBtn type="button" variant="outline" size="sm" [disabled]="inUse(place)" (click)="remove(place)">Delete</button>
                <button hlmBtn type="button" variant="outline" size="sm" (click)="merge(place)">Merge into another place…</button>
                @if (inUse(place)) {
                  <span class="in-use text-sm text-muted-foreground">Move or remove its facts and the places in it first.</span>
                }
              }
            </div>
            @if (place.untrusted.alternativeNames.length > 0) {
              <p class="also-written text-muted-foreground">Also written: {{ place.untrusted.alternativeNames.join(', ') }}</p>
            }
            @if (place.ancestors.length > 0) {
              <p class="ancestors">
                In
                @for (above of place.ancestors; track above.id; let last = $last) {<a class="hover:underline" [routerLink]="['/places', above.id]">{{ above.untrusted.name }}</a>{{ last ? '' : ', ' }}}
              </p>
            }
            <p class="counts text-muted-foreground">{{ counts() }}</p>
          </header>
          <h2 class="mb-1 text-lg font-semibold">Facts here</h2>
          @if (facts().length === 0) {
            <p class="mb-4 text-muted-foreground">No facts are recorded here.</p>
          } @else {
            <div class="fact-filters mb-2 flex flex-wrap gap-1">
              <button hlmBtn type="button" size="sm" [variant]="type() === null ? 'default' : 'outline'" (click)="type.set(null)">All {{ facts().length }}</button>
              @for (t of types(); track t.type) {
                <button hlmBtn type="button" size="sm" [variant]="type() === t.type ? 'default' : 'outline'" (click)="type.set(t.type)">{{ label(t.type) }} {{ t.count }}</button>
              }
            </div>
            <div hlmTableContainer class="mb-4 rounded-md border">
              <table hlmTable>
                <thead hlmTHead>
                  <tr hlmTr>
                    <th hlmTh scope="col" [attr.aria-sort]="ascending() ? 'ascending' : 'descending'">
                      <button hlmBtn type="button" variant="ghost" size="sm" (click)="ascending.set(!ascending())">Date</button>
                    </th>
                    <th hlmTh scope="col">Fact</th>
                    <th hlmTh scope="col">Who</th>
                    <th hlmTh scope="col">Cited by</th>
                  </tr>
                </thead>
                <tbody hlmTBody>
                  @for (fact of rows(); track fact.id) {
                    <tr hlmTr>
                      <td hlmTd class="whitespace-normal">{{ dateCellText(fact) }}</td>
                      <td hlmTd class="whitespace-normal">{{ label(fact.type) }}</td>
                      <td hlmTd class="whitespace-normal">
                        @for (who of whoOf(fact); track $index; let last = $last) {<a class="no-underline hover:underline" [routerLink]="['/persons', who.personId]">{{ relatedName(who) }}</a>{{ last ? '' : ' & ' }}}
                      </td>
                      <td hlmTd class="whitespace-normal">
                        @let links = distinctCitationLinks(fact);
                        @if (links.length === 1 || (links.length > 1 && expanded().has(fact.id))) {
                          <span class="flex flex-wrap gap-1">
                            @for (c of links; track c.citationId) {
                              <app-citation-chip
                                [citationId]="c.citationId"
                                [linkId]="c.citationLinkId"
                                [recordDate]="c.recordDate"
                                [locator]="c.locator"
                                [sourceTitle]="c.untrusted.sourceTitle"
                                [recordEvent]="c.recordEvent"
                              />
                            }
                          </span>
                        } @else if (links.length > 1) {
                          <button hlmBtn type="button" variant="ghost" size="sm" (click)="expand(fact.id)">{{ links.length }} citations</button>
                        }
                      </td>
                    </tr>
                  }
                </tbody>
              </table>
            </div>
          }
          <h2 class="mb-1 text-lg font-semibold">Places in {{ place.untrusted.name }}</h2>
          @if (place.children.length === 0) {
            <p class="text-muted-foreground">None.</p>
          } @else {
            <ul class="children divide-y divide-border">
              @for (child of place.children; track child.id) {
                <li class="py-1">
                  <a class="no-underline hover:underline" [routerLink]="['/places', child.id]">{{ child.untrusted.name }}</a>
                  <span class="text-muted-foreground"> · {{ childCounts(child) }}</span>
                </li>
              }
            </ul>
          }
        }
      }
    }
  `,
})
export class PlacePage {
  protected readonly session = inject(SessionService);
  private readonly api = inject(ApiService);
  private readonly dialogs = inject(HlmDialogService);
  private readonly router = inject(Router);
  /** Fires when a write has succeeded, so the page loads again. */
  private readonly saved = new Subject<void>();

  protected readonly state = loadByRoute((params) => {
    const requested = params.get('placeId') ?? '';
    return this.api.place(requested).pipe(
      tap((view) => {
        // A merged place's address answers with the place it was merged into: the address follows it.
        if (view.id !== requested) {
          void this.router.navigate(['/places', view.id], { replaceUrl: true });
        }
      }),
    );
  }, this.saved);
  protected readonly ready = readyValue(this.state);

  /** The place shown; the filter, the order and the opened citations start afresh when it changes. */
  private readonly placeId = computed(() => this.ready()?.id);
  protected readonly type = linkedSignal<string | undefined, string | null>({ source: this.placeId, computation: () => null });
  protected readonly ascending = linkedSignal({ source: this.placeId, computation: () => true });
  /** The facts whose citations are all shown as chips. */
  protected readonly expanded = linkedSignal<string | undefined, ReadonlySet<string>>({ source: this.placeId, computation: () => new Set() });

  protected readonly facts = computed(() => this.ready()?.facts ?? []);
  protected readonly types = computed(() => typeCounts(this.facts()));
  protected readonly rows = computed(() => visibleFacts(this.facts(), this.type(), this.ascending()));
  protected readonly counts = computed(() => {
    const place = this.ready();
    return place ? placeCountsText(place.factCount, place.personCount ?? 0, place.citationCount ?? 0, place.children.length) : '';
  });

  protected readonly label = label;
  protected readonly dateCellText = dateCellText;
  protected readonly whoOf = whoOf;
  protected readonly relatedName = relatedName;
  protected readonly distinctCitationLinks = distinctCitationLinks;

  protected expand(factId: string): void {
    this.expanded.update((ids) => new Set(ids).add(factId));
  }

  protected childCounts(child: PlaceChildView): string {
    return childCountsText(child.factCount ?? 0, child.personCount ?? 0);
  }

  constructor() {
    namePageWhenLoaded(this.state, 'placeId', (place) => place.untrusted.name);
  }

  protected inUse(place: PlacePageView): boolean {
    return place.factCount > 0 || place.children.length > 0;
  }

  protected remove(place: PlacePageView): void {
    openEditDialog(this.dialogs, DeletePlaceDialog, { placeId: place.id }, () => void this.router.navigateByUrl('/places'));
  }

  protected merge(place: PlacePageView): void {
    openEditDialog<string>(
      this.dialogs,
      MergePlaceDialog,
      {
        placeId: place.id,
        name: place.untrusted.name,
        alternativeNames: place.untrusted.alternativeNames,
        factCount: place.factCount,
        childCount: place.children.length,
      },
      (keptId) => void this.router.navigate(['/places', keptId]),
    );
  }

  protected edit(place: PlacePageView): void {
    const parent = place.ancestors[0];
    openEditDialog(
      this.dialogs,
      PlaceDialog,
      { place: { id: place.id, name: place.untrusted.name, alternativeNames: place.untrusted.alternativeNames, parent: parent ? { id: parent.id, name: parent.untrusted.name } : null } },
      () => this.saved.next(),
    );
  }
}
