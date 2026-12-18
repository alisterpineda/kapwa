import { Component, EffectRef, ElementRef, Injector, OnDestroy, effect, inject, input, output, untracked } from '@angular/core';
import { RouterLink } from '@angular/router';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmDropdownMenuImports } from '@spartan-ng/helm/dropdown-menu';
import { HlmInput } from '@spartan-ng/helm/input';
import { ApiService } from '../core/api.service';
import { sameText } from '../core/dates';
import { label, sexLabel } from '../core/labels';
import { SearchHit } from '../core/models';
import { SessionService } from '../core/session.service';
import { citationNameRoles, sexes } from '../core/vocabulary';
import { PickerSearch } from '../edit/picker-search';
import { RowMenu } from '../edit/row-menu';
import { NameMatch, NameRow, Problems, nameKey, withTrailingEmptyName } from './citation-form';
import { PersonCellButton, PersonCellLabel } from './person-cell-button';
import { PersonPicker } from './person-picker';
import { RemovedMarker } from './removed-marker';
import { HlmFieldImports } from '@spartan-ng/helm/field';
import { HlmItemImports } from '@spartan-ng/helm/item';
import { HlmNativeSelectImports } from '@spartan-ng/helm/native-select';

/** Unknown first, so a new person's sex is not guessed. */
const sexChoices = ['unknown', ...sexes.filter((sex) => sex !== 'unknown')];

interface RowSearch {
  search: PickerSearch;
  watch: EffectRef;
}

/**
 * The names the citation writes, one row each. A row is a name only until the user links it to a person or adds it to
 * the tree as a new person, both from the one Link to a person… control. The Person cell holds one control in every
 * state, so it never wraps: the picker, showing the person once linked, or for a new person the menu of its sex. The
 * last row is always empty. Typing a name searches the
 * tree for people written the same way and asks whether the row is that person.
 */
@Component({
  selector: 'app-name-rows',
  imports: [HlmItemImports, HlmFieldImports, RouterLink, PersonCellButton, PersonCellLabel, PersonPicker, RemovedMarker, RowMenu, HlmButton, HlmDropdownMenuImports, HlmInput, HlmNativeSelectImports],
  host: { class: 'block min-w-0' },
  template: `
    <div class="max-sm:overflow-x-auto">
      <table class="w-full table-fixed text-sm max-sm:min-w-[38rem]">
        <colgroup>
          <col class="w-[46%]" />
          <col class="w-36" />
          <col />
          <col class="w-10" />
        </colgroup>
        <thead>
          <tr class="text-muted-foreground border-b border-border text-left text-xs">
            <th class="px-1.5 py-2 font-medium">Name as written &amp; notes</th>
            <th class="px-1.5 py-2 font-medium">Role</th>
            <th class="px-1.5 py-2 font-medium">Person</th>
            <td class="w-10"></td>
          </tr>
        </thead>
        <tbody class="divide-y divide-border/70">
          @for (row of names(); track row.key; let last = $last; let index = $index) {
            @if (!last || session.canEdit()) {
            <tr data-name-row class="align-top transition-colors hover:bg-muted/25">
              <td class="px-1 py-1.5">
                <div class="grid gap-0.5">
                  <input
                    hlmInput
                    data-name-box
                    type="text"
                    autocomplete="off"
                    class="h-8 w-full border-transparent bg-transparent px-1.5 font-medium shadow-none hover:border-border/70 focus-visible:border-ring focus-visible:bg-background"
                    [class.font-normal]="last"
                    [id]="'name-' + row.key"
                    [attr.aria-label]="'Name as written, row ' + (index + 1)"
                    [attr.placeholder]="last ? 'Add another name…' : null"
                    [value]="row.nameAsWritten"
                    [disabled]="row.removed"
                    [class.line-through]="row.removed"
                    (input)="typeName(row, $event)"
                    (keydown.enter)="nextRow($event, row)"
                  />
                  <input
                    hlmInput
                    data-notes-box
                    type="text"
                    class="text-muted-foreground placeholder:text-muted-foreground/60 w-full border-transparent bg-transparent px-1.5 text-xs shadow-none hover:border-border/70 focus-visible:border-ring focus-visible:bg-background focus-visible:text-foreground"
                    [class]="last && !row.notes ? 'h-0 min-h-0 overflow-hidden border-0 py-0 opacity-0 focus-visible:h-7 focus-visible:border focus-visible:py-1 focus-visible:opacity-100' : 'h-7'"
                    [id]="'name-notes-' + row.key"
                    [attr.aria-label]="'Notes, row ' + (index + 1)"
                    [attr.placeholder]="session.canEdit() && !row.removed ? 'Add note…' : null"
                    [value]="row.notes"
                    [disabled]="row.removed"
                    [class.line-through]="row.removed"
                    (input)="typeNotes(row, $event)"
                    (keydown.enter)="nextRow($event, row)"
                  />
                </div>
              </td>
              <td class="px-1.5 py-1.5">
                @if (!last && !row.removed) {
                  @if (!session.canEdit()) {
                    <span class="inline-block py-1 text-sm" data-role-text>{{ label(row.role) }}</span>
                  } @else {
                    <label class="sr-only" [for]="'name-role-' + row.key">Role, row {{ index + 1 }}</label>
                    <hlm-native-select data-role size="sm" [selectId]="'name-role-' + row.key" [value]="row.role" (valueChange)="setRole(row, $event ?? '')">
                      <option hlmNativeSelectOption value=""></option>
                      @for (role of roles; track role) {
                        <option hlmNativeSelectOption [value]="role">{{ label(role) }}</option>
                      }
                    </hlm-native-select>
                  }
                }
              </td>
              <td class="px-1.5 py-2">
                @if (!last && !row.removed) {
                  @if (!session.canEdit()) {
                    @if (row.link === 'person') {
                      <a class="inline-block py-1 text-sm hover:underline" [routerLink]="['/persons', row.personId]">{{ row.personName }}</a>
                    }
                  } @else if (row.link === 'new') {
                    <button
                      hlmBtn
                      appPersonCellButton
                      variant="outline"
                      size="sm"
                      type="button"
                      data-sex-menu
                      align="start"
                      [attr.aria-label]="'New person, ' + sexLabel(row.sex) + '. Change sex'"
                      [hlmDropdownMenuTrigger]="sexMenu"
                      [hlmDropdownMenuTriggerData]="{ $implicit: row }"
                    >
                      <app-person-cell-label icon="lucideUserPlus" menu>New person · {{ sexLabel(row.sex) }}</app-person-cell-label>
                    </button>
                  } @else {
                    <app-person-picker
                      [name]="row.nameAsWritten"
                      [linked]="row.link === 'person' ? row.personName : null"
                      (picked)="picked(row, $event)"
                      (added)="addToTree(row)"
                    />
                  }
                }
              </td>
              <td class="px-1 py-2 text-right">
                @if (!last && !row.removed && session.canEdit()) {
                  <app-row-menu [label]="'Actions for ' + (row.nameAsWritten || 'this row')" [menu]="rowMenu" [data]="{ $implicit: row }" />
                }
              </td>
            </tr>
            @if (hasExtra(row, last)) {
              <tr data-name-extra class="border-t-0!">
                <td colspan="4" class="px-2 pb-2.5 pt-0">
                  <div class="grid gap-1.5">
                    @if (!last && row.removed) {
                      <app-removed-marker (undo)="undoRemove(row)" />
                    } @else if (!last && row.link === 'none' && session.canEdit()) {
                      @if (row.match; as match) {
                        <div hlmItem variant="muted" size="xs">
                          <div hlmItemContent>
                            @if (match.count === 1) {
                              <p hlmItemDescription>
                                Same person?&nbsp;<a [routerLink]="['/persons', match.personId]" target="_blank">{{ match.personName }}</a>
                              </p>
                            } @else {
                              <p hlmItemDescription>{{ match.count }} people in the tree have this name</p>
                            }
                          </div>
                          @if (match.count === 1) {
                            <div hlmItemActions>
                              <button hlmBtn variant="outline" size="xs" type="button" (click)="link(row, match)">Yes, link</button>
                              <button hlmBtn variant="ghost" size="xs" type="button" (click)="decline(row)">No</button>
                            </div>
                          }
                        </div>
                      }
                    }
                    @if (shown()[nameKey(row)]; as text) {
                      <hlm-field-error forceShow>{{ text }}</hlm-field-error>
                    }
                  </div>
                </td>
              </tr>
            }
            }
          }
        </tbody>
      </table>
    </div>

    <ng-template #sexMenu let-row>
      <hlm-dropdown-menu class="min-w-40">
        <div hlmDropdownMenuLabel>Sex</div>
        <hlm-dropdown-menu-group>
          @for (sex of sexes; track sex) {
            <button hlmDropdownMenuRadio type="button" [checked]="row.sex === sex" [keepOpen]="false" (triggered)="setSex(row, sex)">
              {{ sex === 'unknown' ? 'Unknown' : sexLabel(sex) }}
              <hlm-dropdown-menu-radio-indicator />
            </button>
          }
        </hlm-dropdown-menu-group>
      </hlm-dropdown-menu>
    </ng-template>

    <ng-template #rowMenu let-row>
      <hlm-dropdown-menu class="min-w-40">
        @if (row.link === 'person') {
          <a hlmDropdownMenuItem [routerLink]="['/persons', row.personId]" target="_blank">Open person page</a>
        }
        @if (row.link !== 'none') {
          <button hlmDropdownMenuItem type="button" (triggered)="change(row)">Unlink</button>
        }
        <button hlmDropdownMenuItem type="button" variant="destructive" (triggered)="remove(row)">Remove from this citation</button>
      </hlm-dropdown-menu>
    </ng-template>
  `,
})
export class NameRows implements OnDestroy {
  protected readonly session = inject(SessionService);
  private readonly api = inject(ApiService);
  private readonly injector = inject(Injector);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);

  /** The form's name rows, always ending in an empty one. */
  readonly names = input.required<NameRow[]>();
  /** The messages to show, keyed as `problems` keys them. */
  readonly shown = input<Problems>({});
  readonly changed = output<NameRow[]>();

  protected readonly sexLabel = sexLabel;
  protected readonly label = label;
  protected readonly roles = citationNameRoles;
  protected readonly sexes = sexChoices;
  protected readonly nameKey = nameKey;

  /** Whether the row has something to say under it: a question, a search, a removed marker or a message. */
  protected hasExtra(row: NameRow, last: boolean): boolean {
    if (this.shown()[nameKey(row)]) {
      return true;
    }
    return !last && (row.removed || (row.link === 'none' && row.match !== null));
  }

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

  protected typeNotes(row: NameRow, event: Event): void {
    this.update(row, { notes: (event.target as HTMLInputElement).value });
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

  protected setRole(row: NameRow, role: string): void {
    this.update(row, { role });
  }

  protected setSex(row: NameRow, sex: string): void {
    this.update(row, { sex });
  }

  protected change(row: NameRow): void {
    this.update(row, { link: 'none', personId: null, personName: '', sex: 'unknown', match: null });
  }

  protected picked(row: NameRow, hit: SearchHit): void {
    this.dropSearch(row.key);
    this.update(row, { link: 'person', personId: hit.id, personName: hit.untrusted.nameAsWritten ?? row.nameAsWritten, match: null });
  }

  /** Drops a row written in this form; a stored row is marked, and goes when the citation is saved. */
  protected remove(row: NameRow): void {
    this.dropSearch(row.key);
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
