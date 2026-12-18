import { Component, DestroyRef, ElementRef, afterRenderEffect, inject, input, signal, viewChild } from '@angular/core';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideChevronDown } from '@ng-icons/lucide';

/**
 * A fact's or relationship's notes cut to three lines, with a button that shows the rest. The button shows only when the notes run
 * past three lines at the current width, and the cut notes fade out over their last line.
 */
@Component({
  selector: 'app-clamped-notes',
  imports: [NgIcon],
  providers: [provideIcons({ lucideChevronDown })],
  host: { class: 'block' },
  template: `
    <p
      #text
      class="notes whitespace-pre-line text-sm text-muted-foreground"
      [class]="{ 'line-clamp-3': !expanded(), 'mask-b-from-[calc(100%-1lh)]': overflows() && !expanded() }"
    >{{ notes() }}</p>
    @if (overflows()) {
      <button
        type="button"
        class="notes-toggle mt-0.5 inline-flex items-center gap-1 rounded-sm text-sm font-medium text-foreground underline-offset-4 hover:underline focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring"
        [attr.aria-expanded]="expanded()"
        (click)="expanded.set(!expanded())"
      >{{ expanded() ? 'Show less' : 'Show more' }}<ng-icon
          name="lucideChevronDown"
          size="14"
          class="transition-transform"
          [class.rotate-180]="expanded()"
          aria-hidden="true"
        /></button>
    }
  `,
})
export class ClampedNotes {
  readonly notes = input.required<string>();

  protected readonly expanded = signal(false);
  /** Whether the notes run past three lines; measured while they are cut, and kept while they are open. */
  protected readonly overflows = signal(false);

  private readonly text = viewChild.required<ElementRef<HTMLElement>>('text');

  constructor() {
    afterRenderEffect(() => {
      this.notes();
      this.measure();
    });

    if (typeof ResizeObserver !== 'undefined') {
      const observer = new ResizeObserver(() => this.measure());
      observer.observe(inject(ElementRef<HTMLElement>).nativeElement);
      inject(DestroyRef).onDestroy(() => observer.disconnect());
    }
  }

  private measure(): void {
    if (this.expanded()) {
      return;
    }
    const el = this.text().nativeElement;
    this.overflows.set(el.scrollHeight > el.clientHeight + 1);
  }
}
