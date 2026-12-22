import { EffectRef, Injectable, Injector, OnDestroy, effect, inject, untracked } from '@angular/core';
import { ApiService } from '../core/api.service';
import { sameText } from '../core/dates';
import { SearchHit } from '../core/models';
import { PickerSearch } from '../edit/picker-search';
import { NameMatch, NameRow } from './citation-form';

/** The tree searches behind the names being typed, one for each name row, made when its name is first edited. */
@Injectable()
export class NameSearches implements OnDestroy {
  private readonly api = inject(ApiService);
  private readonly injector = inject(Injector);
  private readonly searches = new Map<number, { search: PickerSearch; watch: EffectRef }>();

  /** Searches the tree for the row's name once typing pauses, and gives `found` what it finds: null while it looks. */
  run(key: number, text: string, found: (hits: SearchHit[] | null) => void): void {
    let held = this.searches.get(key);
    if (!held) {
      const search = new PickerSearch(this.api, 'person');
      const watch = effect(
        () => {
          const hits = search.hits();
          untracked(() => found(hits));
        },
        { injector: this.injector },
      );
      held = { search, watch };
      this.searches.set(key, held);
    }
    held.search.runSoon(text);
  }

  /** Ends the row's search, whose answer is no longer wanted. */
  drop(key: number): void {
    const held = this.searches.get(key);
    if (held) {
      held.search.cancel();
      held.watch.destroy();
      this.searches.delete(key);
    }
  }

  ngOnDestroy(): void {
    for (const key of [...this.searches.keys()]) {
      this.drop(key);
    }
  }
}

/** The question a row asks of what its search found: the people whose name is the same text, unless the user said no to it. */
export function nameMatch(row: NameRow, hits: SearchHit[] | null): NameMatch | null {
  if (row.declined !== null && sameText(row.declined, row.nameAsWritten)) {
    return null;
  }
  const same = new Map<string, string>();
  for (const hit of hits ?? []) {
    const name = hit.untrusted.nameAsWritten ?? '';
    if (sameText(name, row.nameAsWritten)) {
      same.set(hit.id, name);
    }
  }
  if (same.size === 0) {
    return null;
  }
  const [[personId, personName]] = [...same];
  return same.size === 1 ? { count: 1, personId, personName } : { count: same.size, personId: null, personName: '' };
}
