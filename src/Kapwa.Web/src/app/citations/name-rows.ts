import { Component, EffectRef, ElementRef, Injector, OnDestroy, effect, inject, input, output, signal, untracked } from '@angular/core';
import { RouterLink } from '@angular/router';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmInput } from '@spartan-ng/helm/input';
import { HlmLabel } from '@spartan-ng/helm/label';
import { HlmNativeSelectImports } from '@spartan-ng/helm/native-select';
import { ApiService } from '../core/api.service';
import { sameText } from '../core/dates';
import { label } from '../core/labels';
import { SearchHit } from '../core/models';
import { sexes } from '../core/vocabulary';
import { PickerSearch } from '../edit/picker-search';
import { NameMatch, NameRow, Problems, nameKey, withTrailingEmptyName } from './citation-form';
import { RemovedMarker } from './removed-marker';
import { Typeahead } from './typeahead';

/** Unknown first, so a new person's sex is not guessed. */
const sexChoices = ['unknown', ...sexes.filter((sex) => sex !== 'unknown')];

interface RowSearch {
  search: PickerSearch;
  watch: EffectRef;
}

/**
 * The names the citation writes, one row each. A row is a name only until the user links it to a person, finds one, or
 * adds it to the tree as a new person. The last row is always empty. Typing a name searches the tree for people
 * written the same way and asks whether the row is that person.
 */
@Component({
  selector: 'app-name-rows',
  imports: [RouterLink, RemovedMarker, Typeahead, HlmButton, HlmInput, HlmLabel, HlmNativeSelectImports],
  template: `
    <div class="grid gap-4">
      @for (row of names(); track row.key; let last = $last) {
        <div class="grid gap-2 border-l-2 pl-3" data-name-row>
          <div class="grid gap-3 sm:grid-cols-2">
            <div class="grid gap-2">
              <label hlmLabel [for]="'name-' + row.key">Name as written</label>
              <input
                hlmInput
                data-name-box
                type="text"
                autocomplete="off"
                [id]="'name-' + row.key"
                [value]="row.nameAsWritten"
                [disabled]="row.removed"
                [class.line-through]="row.removed"
                (input)="typeName(row, $event)"
                (keydown.enter)="nextRow($event, row)"
              />
            </div>
            <div class="grid gap-2">
              <label hlmLabel [for]="'described-' + row.key">Described as</label>
              <input
                hlmInput
                data-description-box
                type="text"
                [id]="'described-' + row.key"
                [value]="row.description"
                [disabled]="row.removed"
                [class.line-through]="row.removed"
                (input)="typeDescription(row, $event)"
                (keydown.enter)="nextRow($event, row)"
              />
            </div>
          </div>

          @if (!last && row.removed) {
            <app-removed-marker (undo)="undoRemove(row)" />
          } @else if (!last) {
            <div class="flex flex-wrap items-center gap-2 text-sm">
              @switch (row.link) {
                @case ('person') {
                  <span>Linked to <a [routerLink]="['/persons', row.personId]" target="_blank" class="underline">{{ row.personName }}</a></span>
                  <button hlmBtn variant="ghost" size="sm" type="button" (click)="change(row)">Change</button>
                }
                @case ('new') {
                  <span class="font-medium">New person</span>
                  <hlm-native-select [selectId]="'sex-' + row.key" aria-label="Sex" [value]="row.sex" (valueChange)="setSex(row, $event)">
                    @for (sex of sexes; track sex) {
                      <option hlmNativeSelectOption [value]="sex">{{ label(sex) }}</option>
                    }
                  </hlm-native-select>
                  <button hlmBtn variant="ghost" size="sm" type="button" (click)="change(row)">Change</button>
                }
                @default {
                  <span class="text-muted-foreground">Name only</span>
                  @if (row.match; as match) {
                    @if (match.count === 1) {
                      <span class="font-medium">Same person?</span>
                      <a [routerLink]="['/persons', match.personId]" target="_blank" class="underline">{{ match.personName }}</a>
                      <button hlmBtn variant="outline" size="sm" type="button" (click)="link(row, match)">Yes, link</button>
                      <button hlmBtn variant="outline" size="sm" type="button" (click)="decline(row)">No</button>
                    } @else {
                      <span>{{ match.count }} people in the tree have this name</span>
                    }
                  }
                  @if (row.nameAsWritten.trim() !== '') {
                    <button hlmBtn variant="ghost" size="sm" type="button" (click)="addToTree(row)">Add to tree</button>
                  }
                  <button hlmBtn variant="ghost" size="sm" type="button" (click)="startFinding(row)">Find in the tree</button>
                }
              }
              <button hlmBtn variant="ghost" size="sm" type="button" [attr.aria-label]="'Remove ' + (row.nameAsWritten || 'this row')" (click)="remove(row)">
                Remove
              </button>
            </div>
            @if (row.link === 'none' && finding().has(row.key)) {
              <div class="flex items-end gap-2">
                <div class="grow">
                  <app-typeahead kind="person" label="Person in the tree" placeholder="Search people by name" (picked)="picked(row, $event)" />
                </div>
                <button hlmBtn variant="ghost" size="sm" type="button" (click)="stopFinding(row)">Never mind</button>
              </div>
            }
          }
          @if (shown()[nameKey(row)]; as text) {
            <p class="text-destructive text-sm" role="alert">{{ text }}</p>
          }
        </div>
      }
    </div>
  `,
})
export class NameRows implements OnDestroy {
  private readonly api = inject(ApiService);
  private readonly injector = inject(Injector);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);

  /** The form's name rows, always ending in an empty one. */
  readonly names = input.required<NameRow[]>();
  /** The messages to show, keyed as `problems` keys them. */
  readonly shown = input<Problems>({});
  readonly changed = output<NameRow[]>();

  protected readonly label = label;
  protected readonly sexes = sexChoices;
  protected readonly nameKey = nameKey;
  protected readonly finding = signal<ReadonlySet<number>>(new Set());

  private searches = new Map<number, RowSearch>();

  ngOnDestroy(): void {
    for (const key of [...this.searches.keys()]) {
      this.dropSearch(key);
    }
  }

  private emit(rows: NameRow[]): void {
    this.changed.emit(withTrailingEmptyName(rows));
  }

  private update(row: NameRow, patch: Partial<NameRow>): void {
    this.emit(this.names().map((r) => (r.key === row.key ? { ...r, ...patch } : r)));
  }

  protected typeName(row: NameRow, event: Event): void {
    const text = (event.target as HTMLInputElement).value;
    this.update(row, { nameAsWritten: text, match: null });
    if (row.link === 'none') {
      this.searchFor(row.key).runSoon(text);
    }
  }

  protected typeDescription(row: NameRow, event: Event): void {
    this.update(row, { description: (event.target as HTMLInputElement).value });
  }

  protected nextRow(event: Event, row: NameRow): void {
    event.preventDefault();
    const rows = this.names();
    const next = rows[rows.findIndex((r) => r.key === row.key) + 1];
    if (next) {
      this.host.nativeElement.querySelector<HTMLInputElement>(`#name-${next.key}`)?.focus();
    }
  }

  protected link(row: NameRow, match: NameMatch): void {
    this.dropSearch(row.key);
    this.update(row, { link: 'person', personId: match.personId, personName: match.personName, match: null });
  }

  protected decline(row: NameRow): void {
    this.update(row, { declined: row.nameAsWritten, match: null });
  }

  protected addToTree(row: NameRow): void {
    this.dropSearch(row.key);
    this.update(row, { link: 'new', personId: null, sex: 'unknown', match: null });
  }

  protected setSex(row: NameRow, sex: string | null | undefined): void {
    this.update(row, { sex: sex ?? 'unknown' });
  }

  protected change(row: NameRow): void {
    this.update(row, { link: 'none', personId: null, personName: '', sex: 'unknown', match: null });
  }

  protected startFinding(row: NameRow): void {
    this.dropSearch(row.key);
    this.update(row, { match: null });
    this.finding.update((keys) => new Set(keys).add(row.key));
  }

  protected stopFinding(row: NameRow): void {
    this.finding.update((keys) => {
      return new Set([...keys].filter((key) => key !== row.key));
    });
  }

  protected picked(row: NameRow, hit: SearchHit): void {
    this.stopFinding(row);
    this.update(row, { link: 'person', personId: hit.id, personName: hit.untrusted.nameAsWritten ?? row.nameAsWritten, match: null });
  }

  /** Drops a row written in this form; a stored row is marked, and goes when the citation is saved. */
  protected remove(row: NameRow): void {
    this.dropSearch(row.key);
    this.stopFinding(row);
    if (row.id !== null) {
      this.update(row, { removed: true });
      return;
    }
    this.emit(this.names().filter((r) => r.key !== row.key));
  }

  protected undoRemove(row: NameRow): void {
    this.update(row, { removed: false });
  }

  /** The row's own search, made when the user first edits its name. */
  private searchFor(key: number): PickerSearch {
    let cached = this.searches.get(key);
    if (!cached) {
      const search = new PickerSearch(this.api, 'person');
      const watch = effect(
        () => {
          const hits = search.hits();
          untracked(() => this.settle(key, hits));
        },
        { injector: this.injector },
      );
      cached = { search, watch };
      this.searches.set(key, cached);
    }
    return cached.search;
  }

  private dropSearch(key: number): void {
    const cached = this.searches.get(key);
    if (cached) {
      cached.search.cancel();
      cached.watch.destroy();
      this.searches = new Map([...this.searches].filter(([other]) => other !== key));
    }
  }

  /** Decides the row's question from what the search found: the people whose name is the same text. */
  private settle(key: number, hits: SearchHit[] | null): void {
    const row = this.names().find((r) => r.key === key);
    if (!row || row.link !== 'none') {
      return;
    }
    const same = new Map<string, string>();
    for (const hit of hits ?? []) {
      const name = hit.untrusted.nameAsWritten ?? '';
      if (sameText(name, row.nameAsWritten)) {
        same.set(hit.id, name);
      }
    }
    const answered = row.declined !== null && sameText(row.declined, row.nameAsWritten);
    let match: NameMatch | null = null;
    if (!answered && same.size > 0) {
      const [[personId, personName]] = [...same];
      match = same.size === 1 ? { count: 1, personId, personName } : { count: same.size, personId: null, personName: '' };
    }
    if (match !== null || row.match !== null) {
      this.update(row, { match });
    }
  }
}
