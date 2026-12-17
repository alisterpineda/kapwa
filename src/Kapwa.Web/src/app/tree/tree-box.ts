import { Component, computed, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideExternalLink } from '@ng-icons/lucide';
import { HlmButton } from '@spartan-ng/helm/button';
import { unnamedPersonName } from '../core/labels';
import { lifeYears } from '../persons/person-lines';
import { PersonNode } from './tree-layout';
import { countsLine } from './tree-lines';

const sexEdges: Record<string, string> = {
  male: 'border-l-sky-700',
  female: 'border-l-rose-700',
};

/**
 * A person's box in the tree: the name, life years and how much is cited, with a link to their page. A partner's box
 * leaves out what is cited and marks a spouse "m.". Clicking the box puts the person at the root of the tree.
 */
@Component({
  selector: 'app-tree-box',
  imports: [RouterLink, HlmButton, NgIcon],
  providers: [provideIcons({ lucideExternalLink })],
  host: { class: 'block h-full' },
  template: `
    <div
      class="tree-box relative h-full rounded-lg border border-l-4 bg-card text-card-foreground {{ edge() }}"
      [class.ring-2]="node().side === 'root'"
      [class.ring-ring]="node().side === 'root'"
    >
      <button
        type="button"
        hlmBtn
        variant="ghost"
        class="h-full w-full flex-col items-start justify-center gap-0 whitespace-normal py-1 pr-8 text-left"
        [attr.aria-label]="node().name"
        (click)="reroot.emit(node().person.personId)"
      >
        <span class="line-clamp-2 text-sm font-semibold leading-5 wrap-anywhere" [attr.title]="name()">{{ name() }}</span>
        <span class="text-xs leading-4 text-muted-foreground">{{ years() }}</span>
        @if (node().side !== 'partner') {
          <span class="line-clamp-1 text-xs leading-4 text-muted-foreground">{{ counts() }}</span>
        }
      </button>
      <a
        hlmBtn
        variant="ghost"
        size="icon-xs"
        class="absolute right-1 top-1"
        [routerLink]="['/persons', node().person.personId]"
        [attr.aria-label]="'Open ' + name()"
      >
        <ng-icon name="lucideExternalLink" size="14" aria-hidden="true" />
      </a>
      @if (node().moreParents > 0) {
        <a class="absolute bottom-1 right-2 text-xs underline" [routerLink]="['/persons', node().person.personId]">+{{ node().moreParents }} more</a>
      }
      @if (node().marriage) {
        <span class="absolute bottom-1 right-2 text-xs text-muted-foreground">m.</span>
      }
    </div>
  `,
})
export class TreeBox {
  readonly node = input.required<PersonNode>();
  readonly reroot = output<string>();

  protected readonly name = computed(() => this.node().person.untrusted.nameAsWritten ?? unnamedPersonName);
  protected readonly years = computed(() => lifeYears(this.node().person.life) ?? 'Dates not recorded');
  protected readonly counts = computed(() => countsLine(this.node().person));
  protected readonly edge = computed(() => sexEdges[this.node().person.sex ?? ''] ?? 'border-l-muted-foreground');
}
