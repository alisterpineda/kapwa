import { Component, Injector, OnDestroy, afterNextRender, afterRenderEffect, computed, inject, input, output, signal, untracked, viewChild } from '@angular/core';
import { BrnCommand } from '@spartan-ng/brain/command';
import { BrnDialogState } from '@spartan-ng/brain/dialog';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmCommandImports } from '@spartan-ng/helm/command';
import { HlmFieldImports } from '@spartan-ng/helm/field';
import { HlmPopoverImports } from '@spartan-ng/helm/popover';
import { ApiService } from '../core/api.service';
import { sameText } from '../core/dates';
import { SearchHit } from '../core/models';
import { PersonHit } from '../edit/person-hit';
import { PickerSearch } from '../edit/picker-search';
import { PersonCellButton, PersonCellLabel } from './person-cell-button';

/** The tree answers the search, so the list shows every hit it gives rather than narrowing them again. */
const keepEvery = () => true;

let nextId = 0;

/**
 * The one control that links a name row to a person: a button that opens a search of the tree, started with the name
 * as written. The people whose name is written the same way come first. The last choice adds the name to the tree as
 * a new person. Once the row is linked the button shows the person, and opening it again changes who that is.
 */
@Component({
  selector: 'app-citation-person-picker',
  imports: [HlmFieldImports, HlmButton, HlmCommandImports, HlmPopoverImports, PersonCellButton, PersonCellLabel, PersonHit],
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
          <hlm-command-list aria-label="People in the tree">
            @if (sameName().length > 0) {
              <hlm-command-group>
                <hlm-command-group-label>Same name</hlm-command-group-label>
                @for (hit of sameName(); track hit.id) {
                  <button hlmCommandItem data-person-option [value]="hit.id" [disabled]="pending()" (selected)="pick(hit)">
                    <app-person-hit [hit]="hit" />
                  </button>
                }
              </hlm-command-group>
            }
            @if (others().length > 0) {
              <hlm-command-group>
                <hlm-command-group-label>
                  {{ sameName().length > 0 ? 'Other people' : 'People' }}
                </hlm-command-group-label>
                @for (hit of others(); track hit.id) {
                  <button hlmCommandItem data-person-option [value]="hit.id" [disabled]="pending()" (selected)="pick(hit)">
                    <app-person-hit [hit]="hit" />
                  </button>
                }
              </hlm-command-group>
            }
            @if (search.failed()) {
              <hlm-field-error forceShow class="block px-2 py-1.5">The search failed. Try again.</hlm-field-error>
            } @else if (query().trim().length < 2) {
              <div hlmCommandEmpty>Type at least two letters of a name.</div>
            } @else if (!pending() && hits().length === 0) {
              <div hlmCommandEmpty>No one in the tree by that name.</div>
            } @else if (search.truncated()) {
              <p class="text-muted-foreground border-t px-2.5 py-2 text-xs">More matches than shown. Narrow the search.</p>
            }
            @if (name().trim() !== '') {
              <hlm-command-separator />
              <hlm-command-group>
                <button hlmCommandItem data-add-person value="add-to-tree" (selected)="add()">
                  Add “{{ name().trim() }}” to the tree
                </button>
              </hlm-command-group>
            }
          </hlm-command-list>
        </hlm-command>
      </hlm-popover-content>
    </hlm-popover>
  `,
})
export class CitationPersonPicker implements OnDestroy {
  /** The name as the citation writes it, which the search starts from. */
  readonly name = input.required<string>();
  /** The name of the person the row is linked to, or null while it is linked to no one. */
  readonly linked = input<string | null>(null);
  readonly picked = output<SearchHit>();
  /** The user chose to add the name to the tree as a new person. */
  readonly added = output<void>();

  protected readonly keepEvery = keepEvery;
  protected readonly inputId = `citation-person-picker-${nextId++}`;
  private readonly injector = inject(Injector);
  protected readonly search = new PickerSearch(inject(ApiService), 'person');
  protected readonly state = signal<BrnDialogState>('closed');
  protected readonly query = signal('');

  protected readonly hits = computed(() => this.search.hits() ?? []);
  protected readonly pending = computed(() => this.search.answered() !== this.query().trim());
  protected readonly sameName = computed(() => this.hits().filter((hit) => sameText(hit.untrusted.nameAsWritten ?? '', this.name())));
  protected readonly others = computed(() => this.hits().filter((hit) => !sameText(hit.untrusted.nameAsWritten ?? '', this.name())));

  private readonly command = viewChild(BrnCommand);

  constructor() {
    // Spartan highlights the first row as the text changes, before the search has answered. Highlight the first
    // available row once the search settles, and none while hits are still pending.
    afterRenderEffect(() => {
      const ready = !this.pending() && (this.hits().length > 0 || this.name().trim() !== '');
      const keys = this.command()?.keyManager;
      untracked(() => {
        if (ready) {
          keys?.setFirstItemActive();
        } else {
          keys?.setActiveItem(-1);
        }
      });
    });
  }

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
    // Spartan lets Enter take a disabled row.
    if (this.pending()) {
      return;
    }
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
