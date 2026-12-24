import { Component, computed, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmPopoverImports } from '@spartan-ng/helm/popover';
import { lifeYears, relatedName } from '../persons/person-lines';
import { TreeAvatar } from './tree-avatar';
import { TreeCard } from './tree-card';
import { PersonNode } from './tree-layout';
import { lifeLine } from './tree-lines';

const sexEdges: Record<string, string> = {
  male: 'border-l-sky-600/50 dark:border-l-sky-400/60',
  female: 'border-l-rose-600/50 dark:border-l-rose-400/60',
};

/**
 * A person's box in the tree: their photo, name, life years and birthplace. A sibling's is a row of one line, their
 * name and life years. A narrow box, on a phone, has no photo or birthplace, and a narrow row only the name. Clicking
 * the box opens a card about the person.
 */
@Component({
  selector: 'app-tree-box',
  imports: [RouterLink, HlmButton, HlmPopoverImports, TreeAvatar, TreeCard],
  host: { class: 'block h-full' },
  template: `
    <div hlmPopover align="start" sideOffset="6" class="block h-full" (stateChanged)="$event === 'open' && opened.emit()">
      <div class="tree-box relative h-full rounded-lg border border-l-4 bg-card text-card-foreground {{ edge() }}">
        @if (row()) {
          <button
            type="button"
            hlmBtn
            hlmPopoverTrigger
            variant="ghost"
            size="sm"
            class="tree-sibling h-full w-full justify-between gap-2 px-2.5 text-left font-normal"
            [attr.aria-label]="node().name"
          >
            <span class="min-w-0 truncate" [attr.title]="name()">{{ name() }}</span>
            @if (narrow() ? null : years(); as years) {
              <span class="shrink-0 text-xs text-muted-foreground">{{ years }}</span>
            }
          </button>
        } @else {
        <button
          type="button"
          hlmBtn
          hlmPopoverTrigger
          variant="ghost"
          class="h-full w-full justify-start gap-2.5 whitespace-normal px-2.5 py-1 text-left"
          [class.pr-14]="node().moreParents > 0 && !narrow()"
          [class.pr-1]="narrow()"
          [class.pb-5]="node().moreParents > 0 && narrow()"
          [attr.aria-label]="node().name"
        >
          @if (!narrow()) {
            <app-tree-avatar [person]="node().person" />
          }
          <span class="flex min-w-0 flex-1 flex-col items-start">
            <span class="line-clamp-2 max-w-full text-sm font-semibold leading-5 wrap-anywhere" [attr.title]="name()">{{ name() }}</span>
            @if (life(); as life) {
              <span class="tree-life line-clamp-1 text-xs leading-4 text-muted-foreground">{{ life }}</span>
            }
          </span>
        </button>
        }
        @if (node().moreParents > 0) {
          <a class="absolute bottom-1 right-2 text-xs underline" [routerLink]="['/persons', node().person.personId]">+{{ node().moreParents }} more</a>
        }
      </div>
      <!-- The overlay is no higher than the room beside the box, so a longer card scrolls. -->
      <hlm-popover-content *hlmPopoverPortal="let ctx" class="tree-card w-80 overflow-y-auto p-3">
        <app-tree-card [person]="node().person" [root]="root()" (centre)="ctx.close(); reroot.emit($event)" />
      </hlm-popover-content>
    </div>
  `,
})
export class TreeBox {
  readonly node = input.required<PersonNode>();
  /** Whether the box is a narrow one, as on a phone. */
  readonly narrow = input(false);
  /** Asks for the tree to be centred on the person. */
  readonly reroot = output<string>();
  /** Says that the card has opened. */
  readonly opened = output<void>();

  protected readonly root = computed(() => this.node().side === 'root');
  /** Whether this is a sibling's row. */
  protected readonly row = computed(() => this.node().side === 'sibling');
  protected readonly years = computed(() => lifeYears(this.node().person.life));
  protected readonly name = computed(() => relatedName(this.node().person));
  /** The line under the name. A narrow box has the years alone, and with a link to more parents no room for either. */
  protected readonly life = computed(() => {
    const { person, moreParents } = this.node();
    if (!this.narrow()) {
      return lifeLine(person);
    }
    return moreParents > 0 ? null : lifeYears(person.life, { birth: 'Born', death: 'Died' });
  });
  protected readonly edge = computed(() => sexEdges[this.node().person.sex ?? ''] ?? 'border-l-muted-foreground/50');
}
