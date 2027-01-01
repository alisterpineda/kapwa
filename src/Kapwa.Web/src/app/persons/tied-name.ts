import { Component, computed, input } from '@angular/core';
import { RelatedPersonView } from '../core/models';
import { relatedName } from './person-lines';

/** The name of the person at the other end of a tie, struck through once the tie is disproven. */
@Component({
  selector: 'app-tied-name',
  template: `@if (status() === 'disproven') {<s>{{ name() }}</s>} @else {{{ name() }}}`,
})
export class TiedName {
  readonly person = input.required<RelatedPersonView>();
  /** The tie's status, or null when it has none. */
  readonly status = input.required<string | null>();
  protected readonly name = computed(() => relatedName(this.person()));
}
