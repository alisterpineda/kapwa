import { Component, computed, input, output } from '@angular/core';
import { HlmButton } from '@spartan-ng/helm/button';
import { SearchHit, SelfSuggestionView } from '../core/models';
import { hitDetails, relatedName } from '../persons/person-lines';
import { LinkedPerson } from './linked-person';

/** The most people listed without being asked for. */
const listedUnasked = 3;

/** The heading over the people the user may be, by how many there are. */
export function suggestionTitle({ total }: SelfSuggestionView): string {
  if (total === 1) {
    return 'Is this you?';
  }
  return total <= listedUnasked ? 'Are you one of these people?' : `${total} people in the tree could be you`;
}

/**
 * The people in the tree the user may be, each with a button to say so. More than a few are listed only when
 * `expanded`; until then a button asks for that.
 */
@Component({
  selector: 'app-self-suggestion',
  imports: [HlmButton, LinkedPerson],
  host: { class: 'block' },
  template: `
    @if (listed()) {
      <ul class="divide-y">
        @for (row of rows(); track row.hit.id) {
          <li class="flex flex-wrap items-center justify-between gap-3 py-2 first:pt-0 last:pb-0">
            <app-linked-person [personId]="row.hit.id" [name]="row.name" [details]="row.details" />
            <button hlmBtn type="button" variant="outline" size="sm" [attr.aria-label]="row.buttonLabel" (click)="picked.emit(row.hit)">
              This is me
            </button>
          </li>
        }
      </ul>
      @if (suggestion().total > rows().length) {
        <p class="text-muted-foreground mt-2 text-sm">
          Showing {{ rows().length }} of {{ suggestion().total }}. Use the search box to find the others.
        </p>
      }
    } @else {
      <button hlmBtn type="button" variant="outline" size="sm" (click)="showAll.emit()">Show them</button>
    }
  `,
})
export class SelfSuggestion {
  readonly suggestion = input.required<SelfSuggestionView>();
  /** Whether to list the people however many there are. */
  readonly expanded = input(false);
  /** The person the user says they are. */
  readonly picked = output<SearchHit>();
  /** The user asked to see the people not yet listed. */
  readonly showAll = output<void>();

  protected readonly listed = computed(() => this.expanded() || this.suggestion().total <= listedUnasked);
  protected readonly rows = computed(() =>
    this.suggestion().people.map((hit) => {
      const name = relatedName(hit);
      const details = hitDetails(hit);
      return { hit, name, details, buttonLabel: `This is me: ${details ? `${name}, ${details}` : name}` };
    }),
  );
}
