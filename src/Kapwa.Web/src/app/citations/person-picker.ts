import { NgTemplateOutlet } from '@angular/common';
import { Component, Injector, OnDestroy, afterNextRender, computed, inject, input, output, signal } from '@angular/core';
import { BrnDialogState } from '@spartan-ng/brain/dialog';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmCommandImports } from '@spartan-ng/helm/command';
import { HlmPopoverImports } from '@spartan-ng/helm/popover';
import { ApiService } from '../core/api.service';
import { sameText } from '../core/dates';
import { SearchHit } from '../core/models';
import { PickerSearch } from '../edit/picker-search';
import { hitDetails } from '../persons/person-lines';
import { PersonCellButton, PersonCellLabel } from './person-cell-button';
import { HlmFieldImports } from '@spartan-ng/helm/field';

/** The tree answers the search, so the list shows every hit it gives rather than narrowing them again. */
const keepEvery = () => true;

let nextId = 0;

/**
 * The one control that links a name row to a person: a button that opens a search of the tree, started with the name
 * as written. The people whose name is written the same way come first. The last choice adds the name to the tree as
 * a new person. Once the row is linked the button shows the person, and opening it again changes who that is.
 */
@Component({
  selector: 'app-person-picker',
  imports: [NgTemplateOutlet, HlmFieldImports, HlmButton, HlmCommandImports, HlmPopoverImports, PersonCellButton, PersonCellLabel],
  host: { class: 'block min-w-0' },
  template: `
    <hlm-popover align="start" sideOffset="4" [state]="state()" (stateChanged)="changed($event)">
      @if (linked(); as person) {
        <button
          hlmBtn
          hlmPopoverTrigger
          appPersonCellButton
          variant="outline"
          size="sm"
          type="button"
          [attr.aria-label]="'Linked to ' + person + '. Change link'"
        >
          <app-person-cell-label icon="lucideUserCheck" menu>{{ person }}</app-person-cell-label>
        </button>
      } @else {
        <button
          hlmBtn
          hlmPopoverTrigger
          appPersonCellButton
          variant="outline"
          size="sm"
          type="button"
          class="border-warning/30 bg-warning/10 text-warning-foreground hover:bg-warning/20 hover:text-warning-foreground aria-expanded:bg-warning/20 aria-expanded:text-warning-foreground dark:border-warning/30 dark:bg-warning/10 dark:hover:bg-warning/20"
          [attr.aria-label]="'Link ' + (name().trim() || 'this name') + ' to a person'"
        >
          <app-person-cell-label icon="lucideLink">Link person</app-person-cell-label>
        </button>
      }
      <hlm-popover-content class="w-80 p-0" *hlmPopoverPortal="let ctx">
        <hlm-command [filter]="keepEvery" [search]="query()" (searchChange)="type($event)">
          <hlm-command-input placeholder="Search people by name" [inputId]="inputId" />
          <hlm-command-list aria-label="People in the tree" class="p-1">
            @if (sameName().length > 0) {
              <hlm-command-group>
                <hlm-command-group-label class="text-muted-foreground px-2 py-1.5 text-xs">Same name</hlm-command-group-label>
                @for (hit of sameName(); track hit.id) {
                  <button hlmCommandItem data-person-option [value]="hit.id" (selected)="pick(hit)">
                    <ng-container [ngTemplateOutlet]="found" [ngTemplateOutletContext]="{ $implicit: hit }" />
                  </button>
                }
              </hlm-command-group>
            }
            @if (others().length > 0) {
              <hlm-command-group>
                <hlm-command-group-label class="text-muted-foreground px-2 py-1.5 text-xs">
                  {{ sameName().length > 0 ? 'Other people' : 'People' }}
                </hlm-command-group-label>
                @for (hit of others(); track hit.id) {
                  <button hlmCommandItem data-person-option [value]="hit.id" (selected)="pick(hit)">
                    <ng-container [ngTemplateOutlet]="found" [ngTemplateOutletContext]="{ $implicit: hit }" />
                  </button>
                }
              </hlm-command-group>
            }
            @if (search.failed()) {
              <hlm-field-error forceShow class="block px-2 py-1.5">The search failed. Try again.</hlm-field-error>
            } @else if (search.hits()?.length === 0) {
              <p class="text-muted-foreground px-2 py-1.5 text-sm">No one in the tree by that name.</p>
            } @else if (query().trim().length < 2) {
              <p class="text-muted-foreground px-2 py-1.5 text-sm">Type at least two letters of a name.</p>
            }
            @if (name().trim() !== '') {
              <hlm-command-separator class="my-1" />
              <button hlmCommandItem data-add-person value="add-to-tree" (selected)="add()">
                Add “{{ name().trim() }}” to the tree
              </button>
            }
          </hlm-command-list>
        </hlm-command>
      </hlm-popover-content>
    </hlm-popover>

    <ng-template #found let-hit>
      <span class="grid text-start">
        <span>{{ hit.untrusted.nameAsWritten ?? '(no name)' }}</span>
        @if (hit.untrusted.writtenAs) {
          <span class="text-muted-foreground text-xs">{{ hit.untrusted.writtenAs }}</span>
        }
        @if (details(hit); as line) {
          <span class="text-muted-foreground text-xs">{{ line }}</span>
        }
      </span>
    </ng-template>
  `,
})
export class PersonPicker implements OnDestroy {
  /** The name as the citation writes it, which the search starts from. */
  readonly name = input.required<string>();
  /** The name of the person the row is linked to, or null while it is linked to no one. */
  readonly linked = input<string | null>(null);
  readonly picked = output<SearchHit>();
  /** The user chose to add the name to the tree as a new person. */
  readonly added = output<void>();

  protected readonly keepEvery = keepEvery;
  protected readonly details = hitDetails;
  protected readonly inputId = `person-picker-${nextId++}`;
  private readonly injector = inject(Injector);
  protected readonly search = new PickerSearch(inject(ApiService), 'person');
  protected readonly state = signal<BrnDialogState>('closed');
  protected readonly query = signal('');

  private readonly hits = computed(() => this.search.hits() ?? []);
  protected readonly sameName = computed(() => this.hits().filter((hit) => sameText(hit.untrusted.nameAsWritten ?? '', this.name())));
  protected readonly others = computed(() => this.hits().filter((hit) => !sameText(hit.untrusted.nameAsWritten ?? '', this.name())));

  ngOnDestroy(): void {
    this.search.cancel();
  }

  /** Opening starts the search from the name as written, at once; closing forgets what was found. */
  protected changed(state: BrnDialogState): void {
    this.state.set(state);
    if (state === 'open') {
      const name = this.name().trim();
      this.query.set(name);
      this.search.clear();
      if (name.length >= 2) {
        this.search.run(null, name);
      }
      // The name is there to start from; selected, it gives way to whatever is typed instead.
      afterNextRender(() => (document.getElementById(this.inputId) as HTMLInputElement | null)?.select(), { injector: this.injector });
    } else {
      this.search.clear();
    }
  }

  protected type(text: string): void {
    this.query.set(text);
    this.search.runSoon(text);
  }

  protected pick(hit: SearchHit): void {
    this.close();
    this.picked.emit(hit);
  }

  protected add(): void {
    this.close();
    this.added.emit();
  }

  private close(): void {
    this.state.set('closed');
    this.search.clear();
  }
}
