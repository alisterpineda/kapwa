import { Component, computed, inject, input, output } from '@angular/core';
import { ApiService } from '../core/api.service';
import { SearchHit } from '../core/models';
import { PickerSearch } from './picker-search';
import { SearchBox } from './search-box';

/**
 * A search box that looks for records while the user types and offers what it finds in a list beneath. An optional
 * last option, such as "New source", reports the typed text instead of a record.
 */
@Component({
  selector: 'app-typeahead',
  imports: [SearchBox],
  host: { class: 'block' },
  template: `
    <app-search-box
      [search]="search()"
      [label]="label()"
      [placeholder]="placeholder()"
      [titleOf]="titleOf"
      [metaOf]="metaOf"
      [text]="text()"
      [extra]="extra()"
      (picked)="picked.emit($event)"
      (extraPicked)="extraPicked.emit($event)"
      (typed)="typed.emit($event)"
    >
      <ng-content />
    </app-search-box>
  `,
})
export class Typeahead {
  readonly kind = input.required<'person' | 'place' | 'source' | 'repository'>();
  readonly label = input.required<string>();
  readonly placeholder = input('');
  /** The text the box starts with. */
  readonly text = input('');
  /** The label of an optional last option, which reports the typed text. */
  readonly extra = input<string | null>(null);

  readonly picked = output<SearchHit>();
  readonly extraPicked = output<string>();
  readonly typed = output<string>();

  private readonly api = inject(ApiService);
  protected readonly search = computed(() => new PickerSearch(this.api, this.kind()));

  protected readonly titleOf = (hit: SearchHit) => hit.untrusted.nameAsWritten ?? '';
  /** The other name a person was found by. */
  protected readonly metaOf = (hit: SearchHit) => (this.kind() === 'person' ? hit.untrusted.writtenAs : null);
}
