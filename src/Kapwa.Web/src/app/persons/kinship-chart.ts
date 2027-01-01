import { Component, DestroyRef, ElementRef, afterNextRender, computed, inject, input, signal } from '@angular/core';
import { KinshipView, TreePersonView } from '../core/models';
import { KinBox } from './kin-box';
import { KinMarks } from './kin-marks';
import { layChart, noteHeight, photoFrom, planChart, widestNote } from './kinship-layout';
import { KinLine, isCompared, kinLine } from './kinship-lines';

/**
 * Every way two people are related in one chart, a generation to a row, drawn as the Tree is: thin lines between parents
 * and children, and a band behind a couple. Picking one way brings its line out in purple and fades the rest. Non-birth and
 * challenged links and those by a possible match are dashed, with challenged links tinted in warning amber when not highlighted.
 */
@Component({
  selector: 'app-kinship-chart',
  imports: [KinBox, KinMarks],
  host: { class: 'block' },
  template: `
    @let chart = layout();
    <div class="overflow-x-auto">
      <div class="kinship-chart relative mx-auto" [style.width.px]="chart.width" [style.height.px]="chart.height">
        <svg class="pointer-events-none absolute inset-0 overflow-visible" [attr.width]="chart.width" [attr.height]="chart.height" aria-hidden="true">
          @for (band of chart.bands; track band.key) {
            <rect [attr.x]="band.x" [attr.y]="band.y" [attr.width]="band.width" [attr.height]="band.height" rx="14" [class.opacity-30]="faded(band.ways)" class="band fill-muted-foreground/7 dark:fill-muted-foreground/12" />
          }
          <g [class.opacity-40]="picked() !== null">
            @for (line of chart.lines; track line.key) {
              <path [attr.d]="line.path" fill="none" class="line {{ line.challenged ? 'stroke-warning' : 'stroke-muted-foreground/50' }}" [attr.stroke-dasharray]="line.dashed ? '4 4' : null" />
            }
          </g>
          @for (line of route(); track line.key) {
            <path [attr.d]="line.path" fill="none" class="route stroke-primary" stroke-width="2" [attr.stroke-dasharray]="line.dashed ? '4 4' : null" />
          }
        </svg>
        @for (box of chart.boxes; track box.person.personId) {
          <app-kin-box
            class="absolute transition-opacity"
            [class.opacity-30]="faded(box.ways)"
            [style.left.px]="box.x"
            [style.top.px]="box.y"
            [style.width.px]="chart.boxWidth"
            [style.height.px]="chart.boxHeight"
            [person]="box.person"
            [line]="about(box.person)"
            [tie]="box.tie"
            [compared]="compared(box.person)"
            [photo]="chart.boxWidth >= photoFrom"
          />
        }
        @for (note of chart.notes; track note.key) {
          <div
            class="note absolute flex -translate-x-1/2 flex-col items-center"
            [class.opacity-30]="faded(note.ways)"
            [style.left.px]="note.x"
            [style.top.px]="note.y"
            [style.max-width.px]="widestNote(chart.boxWidth)"
            [style.line-height.px]="noteHeight"
            aria-hidden="true"
          >
            <app-kin-marks [marks]="note.marks" />
          </div>
        }
      </div>
    </div>
  `,
})
export class KinshipChart {
  readonly view = input.required<KinshipView>();
  /** The way to pick out, by its place in the answer, or null to show them all alike. */
  readonly picked = input<number | null>(null);

  protected readonly photoFrom = photoFrom;
  protected readonly widestNote = widestNote;
  protected readonly noteHeight = noteHeight;
  /** The room there is, null until it is measured. */
  private readonly room = signal<number | null>(null);
  private readonly plan = computed(() => planChart(this.view()));
  protected readonly layout = computed(() => layChart(this.view(), this.room() || Infinity, this.plan()));
  protected readonly route = computed(() => (this.picked() === null ? [] : (this.layout().routes[this.picked()!] ?? [])));

  constructor() {
    const element = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;
    const destroyed = inject(DestroyRef);
    afterNextRender(() => {
      this.room.set(element.clientWidth);
      if (typeof ResizeObserver !== 'undefined') {
        const observer = new ResizeObserver(() => this.room.set(element.clientWidth));
        observer.observe(element);
        destroyed.onDestroy(() => observer.disconnect());
      }
    });
  }

  protected faded(ways: number[]): boolean {
    const picked = this.picked();
    return picked !== null && !ways.includes(picked);
  }

  protected about(person: TreePersonView): KinLine {
    const picked = this.picked();
    const connection = picked === null ? undefined : this.view().connections[picked];
    return kinLine(this.view(), person, connection && (connection.kinOf[person.personId] || this.compared(person)) ? connection : undefined);
  }

  protected compared(person: TreePersonView): boolean {
    return isCompared(this.view(), person);
  }
}
