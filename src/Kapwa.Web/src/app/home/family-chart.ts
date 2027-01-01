import { Component, DestroyRef, ElementRef, Injector, afterNextRender, computed, effect, inject, input, signal, viewChild } from '@angular/core';
import { DescendantView, HomeFamilyView, PedigreeSlotView } from '../core/models';
import { KinBox } from '../persons/kin-box';
import { TreeLayout, TreeSizes, layoutTree, narrowSizes, wideSizes } from '../tree/tree-layout';
import { boxLife } from '../tree/tree-lines';

/** A family laid out as the tree is. The tree has descendants to the left, so the lines of a `mirrored` one are to be drawn mirrored. */
interface Chart {
  layout: TreeLayout;
  mirrored: boolean;
  narrow: boolean;
}

/**
 * The family of the home page, as boxes joined by lines that read from left to right: the reader, their parents and
 * their grandparents, or the starting person and their spouses, children and grandchildren. It is laid out as the
 * family tree is, and nothing stands for the people who are not in it. Past a set height it scrolls.
 */
@Component({
  selector: 'app-family-chart',
  imports: [KinBox],
  host: { class: 'block' },
  template: `
    <!-- Its own width never counts towards the card's, so a chart wider than the card scrolls and does not widen the page. -->
    <div #viewport class="max-h-112 overflow-auto contain-inline-size">
      @let shown = chart();
      @let layout = shown.layout;
      <div class="relative" [style.width.px]="layout.width" [style.height.px]="layout.height">
        <svg class="pointer-events-none absolute inset-0" [attr.width]="layout.width" [attr.height]="layout.height" aria-hidden="true">
          @for (band of layout.bands; track band.key) {
            <rect [attr.x]="band.x" [attr.y]="band.y" [attr.width]="band.width" [attr.height]="band.height" rx="14" class="fill-muted-foreground/7 dark:fill-muted-foreground/12" />
          }
          <g [attr.transform]="shown.mirrored ? 'translate(' + layout.width + ') scale(-1 1)' : null">
            @for (link of layout.links; track link.key) {
              <path [attr.d]="link.path" fill="none" class="stroke-muted-foreground/50" [attr.stroke-dasharray]="link.possible ? '4 4' : null" />
            }
          </g>
        </svg>
        @for (node of layout.nodes; track node.key) {
          <div class="family-node absolute" [style.left.px]="node.x" [style.top.px]="node.y" [style.width.px]="node.width" [style.height.px]="node.height">
            @if (node.kind === 'person') {
              <app-kin-box class="h-full" [person]="node.person" [photo]="!shown.narrow" [label]="node.name" [possible]="!!node.possible">
                @if (lifeOf(node.person, shown.narrow); as life) {
                  <div class="line-clamp-1 text-xs leading-4 text-muted-foreground">{{ life }}</div>
                }
              </app-kin-box>
            } @else {
              <div class="flex h-full items-center justify-center rounded-lg border border-dashed border-muted-foreground/40 bg-card px-3 text-center">
                <span class="text-xs text-muted-foreground">Other parent not recorded</span>
              </div>
            }
          </div>
        }
      </div>
    </div>
  `,
})
export class FamilyChart {
  /** A family of the kind `own` or `starting`, with that family in it. */
  readonly family = input.required<HomeFamilyView>();

  private readonly injector = inject(Injector);
  private readonly viewport = viewChild.required<ElementRef<HTMLElement>>('viewport');
  /** How wide the card lets the chart be, any scrollbar's width included, so that one coming or going changes nothing. */
  private readonly width = signal(0);

  protected readonly chart = computed(() => {
    const family = this.family();
    const wide = chartOf(family, wideSizes);
    return this.width() >= wide.layout.width ? wide : chartOf(family, narrowSizes);
  });

  protected readonly lifeOf = boxLife;

  constructor() {
    const destroyRef = inject(DestroyRef);
    afterNextRender(() => {
      const viewport = this.viewport().nativeElement;
      const measure = () => this.width.set(viewport.offsetWidth);
      measure();
      if (typeof ResizeObserver !== 'undefined') {
        const observer = new ResizeObserver(measure);
        observer.observe(viewport);
        destroyRef.onDestroy(() => observer.disconnect());
      }
    });
    // The person a tall chart starts from stands midway down it, where only scrolling would otherwise find them.
    effect(() => {
      const { root } = this.chart().layout;
      afterNextRender(
        () => {
          const viewport = this.viewport().nativeElement;
          viewport.scrollTop = root.y + root.height / 2 - viewport.clientHeight / 2;
        },
        { injector: this.injector },
      );
    });
  }
}

function chartOf(family: HomeFamilyView, sizes: TreeSizes): Chart {
  const narrow = sizes === narrowSizes;
  if (family.starting) {
    const root = withNoneBeyond(family.starting.root);
    const slot: PedigreeSlotView = { ...root.person, number: 1, moreParents: 0 };
    return { layout: mirror(layoutTree(new Map([[1, slot]]), root, false, undefined, sizes)), mirrored: true, narrow };
  }
  const slots = (family.own?.slots ?? []).map((slot): PedigreeSlotView => ({ ...slot, parentsBeyond: false, siblings: 0 }));
  const root: DescendantView = { person: slots[0], families: [], childrenBeyond: false };
  return { layout: layoutTree(new Map(slots.map((slot) => [slot.number, slot])), root, false, undefined, sizes), mirrored: false, narrow };
}

/** The descendants with nobody said to have children who are not among them. */
function withNoneBeyond(descendant: DescendantView): DescendantView {
  return {
    ...descendant,
    childrenBeyond: false,
    families: descendant.families.map((family) => ({ ...family, children: family.children.map(withNoneBeyond) })),
  };
}

/** The layout with its boxes and bands on the other side of its middle. Its lines are left as they are. */
function mirror(layout: TreeLayout): TreeLayout {
  const across = <T extends { x: number; width: number }>(placed: T): T => ({ ...placed, x: layout.width - placed.x - placed.width });
  return { ...layout, nodes: layout.nodes.map(across), bands: layout.bands.map(across), root: across(layout.root) };
}
