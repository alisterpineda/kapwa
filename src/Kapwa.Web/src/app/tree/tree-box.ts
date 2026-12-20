import { Component, computed, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideLocateFixed, lucideUserRound } from '@ng-icons/lucide';
import { HlmAvatarImports } from '@spartan-ng/helm/avatar';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmPopoverImports } from '@spartan-ng/helm/popover';
import { photoUrl } from '../core/api.service';
import { nameInitials, unnamedPersonName } from '../core/labels';
import { lifeYears } from '../persons/person-lines';
import { PersonNode } from './tree-layout';
import { citedShare, countsLine, evidenceOf, lifeLine, otherChildrenLine } from './tree-lines';

const sexEdges: Record<string, string> = {
  male: 'border-l-sky-700',
  female: 'border-l-rose-700',
};

/**
 * A person's box in the tree: their photo, name, life years and birthplace, and how much is cited. A partner's box
 * leaves out what is cited, and a sibling's is a row of one line, their name and life years. Clicking the box opens a
 * card with a partner's or a sibling's tie to the person they stand by, for an ancestor how many children the tree
 * does not draw from them, and the way to
 * their page and to centre the tree on them; a double-click centres it at once. With `evidence`, a ring round the photo fills with the share of
 * their facts and relationships that are cited, amber when it is under two thirds.
 */
@Component({
  selector: 'app-tree-box',
  imports: [RouterLink, HlmAvatarImports, HlmButton, HlmPopoverImports, NgIcon],
  providers: [provideIcons({ lucideLocateFixed, lucideUserRound })],
  host: { class: 'block h-full' },
  template: `
    <div hlmPopover align="start" sideOffset="6" class="block h-full">
      <div
        class="tree-box relative h-full rounded-lg border border-l-4 bg-card text-card-foreground {{ edge() }}"
        [class.ring-2]="root()"
        [class.ring-primary]="root()"
        [class.ring-offset-2]="root()"
        [class.ring-offset-background]="root()"
      >
        @if (row()) {
          <button
            type="button"
            hlmBtn
            hlmPopoverTrigger
            variant="ghost"
            size="sm"
            class="tree-sibling h-full w-full justify-between gap-2 px-2.5 text-left font-normal"
            [attr.aria-label]="node().name"
            (dblclick)="centre()"
          >
            <span class="min-w-0 truncate" [attr.title]="name()">{{ name() }}</span>
            @if (years(); as years) {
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
          [class.pr-14]="node().moreParents > 0"
          [attr.aria-label]="node().name"
          (dblclick)="centre()"
        >
          <span class="tree-ring shrink-0 rounded-full p-0.5" [style.background]="ring()">
            <span class="block rounded-full bg-card p-0.5">
              <span hlmAvatar aria-hidden="true">
                @if (photo(); as src) {
                  <img hlmAvatarImage [src]="src" alt="" />
                }
                <span hlmAvatarFallback class="text-xs font-medium">{{ initials() }}</span>
              </span>
            </span>
          </span>
          <span class="flex min-w-0 flex-1 flex-col items-start">
            <span class="line-clamp-2 max-w-full text-sm font-semibold leading-5 wrap-anywhere" [attr.title]="name()">{{ name() }}</span>
            <span class="line-clamp-1 text-xs leading-4 text-muted-foreground">{{ life() }}</span>
            @if (node().side !== 'partner') {
              <span class="tree-counts line-clamp-1 text-xs leading-4" [class.text-warning-foreground]="weak()" [class.text-muted-foreground]="!weak()">
                {{ counts() }}
              </span>
            }
          </span>
        </button>
        }
        @if (node().moreParents > 0) {
          <a class="absolute bottom-1 right-2 text-xs underline" [routerLink]="['/persons', node().person.personId]">+{{ node().moreParents }} more</a>
        }
      </div>
      <hlm-popover-content *hlmPopoverPortal="let ctx" class="tree-card w-72 gap-3 p-3">
        <div class="flex items-center gap-3">
          <span hlmAvatar size="lg" aria-hidden="true">
            @if (photo(); as src) {
              <img hlmAvatarImage [src]="src" alt="" />
            }
            <span hlmAvatarFallback class="text-sm font-medium">{{ initials() }}</span>
          </span>
          <div hlmPopoverHeader class="min-w-0">
            <h2 hlmPopoverTitle class="wrap-anywhere">{{ name() }}</h2>
            @if (node().relation; as relation) {
              <p hlmPopoverDescription class="tree-relation text-xs">{{ relation }}</p>
            }
            <p hlmPopoverDescription class="text-xs">{{ life() }}</p>
          </div>
        </div>
        <p class="text-muted-foreground text-xs">{{ countsInFull() }}</p>
        @if (otherChildren(); as line) {
          <p class="tree-other-children text-xs">{{ line }}</p>
        }
        <div class="flex flex-wrap gap-2">
          <a hlmBtn size="sm" [routerLink]="['/persons', node().person.personId]">
            <ng-icon name="lucideUserRound" aria-hidden="true" />
            Person page
          </a>
          @if (!root()) {
            <button type="button" hlmBtn size="sm" variant="outline" (click)="ctx.close(); centre()">
              <ng-icon name="lucideLocateFixed" aria-hidden="true" />
              Centre tree here
            </button>
          }
        </div>
        @if (!root()) {
          <p class="text-muted-foreground text-xs">Double-click a box to centre the tree on it.</p>
        }
      </hlm-popover-content>
    </div>
  `,
})
export class TreeBox {
  readonly node = input.required<PersonNode>();
  /** Whether the ring round the photo shows how much of the person's facts and relationships are cited. */
  readonly evidence = input(false);
  /** Asks for the tree to be centred on this person. */
  readonly reroot = output<string>();

  protected readonly root = computed(() => this.node().side === 'root');
  /** Whether this is a sibling's row. */
  protected readonly row = computed(() => this.node().side === 'sibling');
  protected readonly years = computed(() => lifeYears(this.node().person.life));
  protected readonly name = computed(() => this.node().person.untrusted.nameAsWritten ?? unnamedPersonName);
  protected readonly initials = computed(() => nameInitials(this.node().person.untrusted.nameAsWritten));
  protected readonly photo = computed(() => {
    const { personId, photoKey } = this.node().person;
    return photoKey ? photoUrl(personId, photoKey) : null;
  });
  protected readonly life = computed(() => lifeLine(this.node().person));
  protected readonly counts = computed(() => countsLine(this.node().person));
  protected readonly otherChildren = computed(() => otherChildrenLine(this.node().slot));
  protected readonly countsInFull = computed(() => countsLine(this.node().person, true));
  protected readonly edge = computed(() => sexEdges[this.node().person.sex ?? ''] ?? 'border-l-muted-foreground');
  protected readonly weak = computed(() => this.evidence() && evidenceOf(this.node().person) === 'weak');
  /** The ring round the photo: the share cited filled in, the rest in the border colour; none when off or nothing is concluded. */
  protected readonly ring = computed(() => {
    const cited = citedShare(this.node().person);
    if (!this.evidence() || cited === null) {
      return 'transparent';
    }
    const share = 100 * cited;
    const fill = this.weak() ? 'var(--warning)' : 'var(--foreground)';
    return `conic-gradient(${fill} 0% ${share}%, var(--border) ${share}% 100%)`;
  });

  protected centre(): void {
    if (!this.root()) {
      this.reroot.emit(this.node().person.personId);
    }
  }
}
