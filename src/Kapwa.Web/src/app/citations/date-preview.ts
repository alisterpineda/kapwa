import { Component, computed, input } from '@angular/core';
import { readableDate } from '../core/dates';
import { dateFormsMessage } from './citation-form';

/** Under a date box: the typed date in words, or the forms a date can take when it cannot be read. Nothing while the box is blank. */
@Component({
  selector: 'app-date-preview',
  host: { class: 'contents' },
  template: `
    @if (typed() !== '') {
      @if (words(); as shown) {
        <p class="text-muted-foreground text-sm">Shown as {{ shown }}</p>
      } @else {
        <p class="text-destructive text-sm" role="alert">{{ dateForms }}</p>
      }
    }
  `,
})
export class DatePreview {
  readonly date = input.required<string>();

  protected readonly dateForms = dateFormsMessage;
  protected readonly typed = computed(() => this.date().trim());
  protected readonly words = computed(() => readableDate(this.typed()));
}
