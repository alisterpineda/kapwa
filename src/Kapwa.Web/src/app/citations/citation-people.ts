import { NgTemplateOutlet } from '@angular/common';
import { Component, ElementRef, Injector, afterNextRender, computed, effect, inject, input, output, signal, untracked } from '@angular/core';
import { RouterLink } from '@angular/router';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucidePlus } from '@ng-icons/lucide';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmDropdownMenuImports } from '@spartan-ng/helm/dropdown-menu';
import { sameText } from '../core/dates';
import { label, sexLabel } from '../core/labels';
import { SearchHit } from '../core/models';
import { SessionService } from '../core/session.service';
import { citationNameRoles, factPeople, sexes } from '../core/vocabulary';
import { RowMenu } from '../edit/row-menu';
import {
  CitationForm,
  FactLine,
  FamilyLine,
  NameMatch,
  NameRow,
  Problems,
  emptyFact,
  emptyFamily,
  isStored,
  linkedName,
  nameKey,
  namedPeople,
  nextKey,
  rowName,
  withTrailingEmptyName,
} from './citation-form';
import { focusNewLine } from './scroll-to-drawn';
import { HeldTies } from './held-ties';
import { LinkPanel } from './link-panel';
import { NameSearches, nameMatch } from './name-searches';
import { NewFactEditor } from './new-fact-editor';
import { NewRelationshipEditor } from './new-relationship-editor';
import { PersonCellButton, PersonCellLabel } from './person-cell-button';
import { CitationPersonPicker } from './citation-person-picker';
import { RemovedMarker } from './removed-marker';
import { HlmFieldImports } from '@spartan-ng/helm/field';
import { HlmInput } from '@spartan-ng/helm/input';
import { HlmItemImports } from '@spartan-ng/helm/item';
import { HlmNativeSelectImports } from '@spartan-ng/helm/native-select';
import { SupportLineItem } from './support-line-item';
import { SupportLine, supportProblem, supportsOf } from './supports';

/** Unknown first, so a new person's sex is not guessed. */
const sexChoices = ['unknown', ...sexes.filter((sex) => sex !== 'unknown')];

/** The line written here whose boxes are open, and the name row they were opened under, or null when under no row. */
interface OpenEditor {
  kind: SupportLine['kind'];
  lineKey: number;
  rowKey: number | null;
}

/**
 * The people the citation names, one row each, with what the citation says of them and what it supports about them. A
 * row is read until its Edit opens its boxes; on a new citation every row's boxes are open. A row is a name only until
 * the user links it to a person or adds it to the tree as a new person, both from the one Link person control. The last
 * row is always empty, and where rows are read it is drawn once Add person opens it. Typing a name searches the tree
 * for people written the same way and asks whether the row is that person. A linked row can be given what the tree
 * already holds for its person, and a linked or new person a new fact, parent or child, whose boxes open under the row.
 */
@Component({
  selector: 'app-citation-people',
  imports: [LinkPanel, NewFactEditor, NewRelationshipEditor, NgIcon, NgTemplateOutlet, HlmItemImports, HlmFieldImports, RouterLink, PersonCellButton, PersonCellLabel, CitationPersonPicker, RemovedMarker, RowMenu, SupportLineItem, HlmButton, HlmDropdownMenuImports, HlmInput, HlmNativeSelectImports],
  providers: [provideIcons({ lucidePlus }), HeldTies, NameSearches],
  host: { class: 'block min-w-0' },
  template: `
    <h2 class="flex items-baseline gap-2 text-sm font-semibold">
      People <span class="text-muted-foreground text-xs font-normal">{{ count() }}</span>
    </h2>

    <div class="divide-y divide-border/70">
      @for (row of drawn(); track row.key; let index = $index) {
        @let tail = row.key === names()[names().length - 1].key;
        <div class="grid gap-2 py-3" data-name-row>
          @if ((!alwaysOpen() && !tail) || row.removed) {
            <div class="flex items-start gap-2">
              <div class="flex min-w-0 flex-1 flex-wrap items-baseline gap-x-2 gap-y-0.5 wrap-anywhere" [class.line-through]="row.removed">
                @if (row.link === 'person') {
                  <a class="text-sm font-medium hover:underline" [routerLink]="['/persons', row.personId]">{{ linkedName(row) }}</a>
                  @if (writtenOtherwise(row)) {
                    <span class="text-muted-foreground text-xs">written "{{ row.nameAsWritten }}"</span>
                  }
                } @else {
                  <span class="text-sm font-medium">{{ row.nameAsWritten }}</span>
                  @if (row.link === 'new') {
                    <span class="text-muted-foreground text-xs">New person</span>
                  }
                }
                @if (row.role !== '') {
                  <span class="text-muted-foreground text-xs" data-role-text>{{ label(row.role) }}</span>
                }
              </div>
              @if (session.canEdit() && !row.removed && !tail) {
                @if (!editing(row)) {
                  <button hlmBtn variant="ghost" size="xs" type="button" [attr.aria-label]="'Edit ' + (rowName(row) || 'this row')" (click)="setOpen(row.key, true)">Edit</button>
                }
                <ng-container [ngTemplateOutlet]="actions" [ngTemplateOutletContext]="{ $implicit: row }" />
              }
            </div>
          }

          @if (editing(row)) {
            <div class="grid gap-3" [class]="alwaysOpen() ? '' : 'bg-muted/30 rounded-md p-3'">
              <div class="grid gap-3 sm:grid-cols-2">
                <hlm-field>
                  <label hlmFieldLabel [for]="'name-' + row.key">Name as written</label>
                  <input
                    hlmInput
                    data-name-box
                    type="text"
                    autocomplete="off"
                    [id]="'name-' + row.key"
                    [attr.aria-label]="'Name as written, row ' + (index + 1)"
                    [attr.placeholder]="alwaysOpen() && tail ? 'Add another name…' : null"
                    [value]="row.nameAsWritten"
                    (input)="typeName(row, $event)"
                    (keydown.enter)="nextRow($event, row)"
                  />
                </hlm-field>
                <hlm-field>
                  <label hlmFieldLabel [for]="'name-notes-' + row.key">In this citation</label>
                  <input
                    hlmInput
                    data-notes-box
                    type="text"
                    [id]="'name-notes-' + row.key"
                    [attr.aria-label]="'In this citation, row ' + (index + 1)"
                    [value]="row.notes"
                    (input)="typeNotes(row, $event)"
                    (keydown.enter)="nextRow($event, row)"
                  />
                </hlm-field>
              </div>
              <div class="flex flex-wrap items-center gap-2">
                <!-- The empty last row is only a place to type a name, until it holds something. -->
                @if (!tail) {
                  <div class="w-56 max-w-full">
                    @if (row.link === 'new') {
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
                      <app-citation-person-picker
                        [name]="row.nameAsWritten"
                        [linked]="row.link === 'person' ? linkedName(row) : null"
                        (picked)="picked(row, $event)"
                        (added)="addToTree(row)"
                      />
                    }
                  </div>
                  @if (row.role !== '' || roleShown().has(row.key)) {
                    <label class="sr-only" [for]="'name-role-' + row.key">Role, row {{ index + 1 }}</label>
                    <hlm-native-select data-role size="sm" [selectId]="'name-role-' + row.key" [value]="row.role" (valueChange)="setRole(row, $event ?? '')">
                      <option hlmNativeSelectOption value=""></option>
                      @for (role of roles; track role) {
                        <option hlmNativeSelectOption [value]="role">{{ label(role) }}</option>
                      }
                    </hlm-native-select>
                  } @else if (alwaysOpen()) {
                    <button hlmBtn variant="ghost" size="sm" type="button" aria-label="Add role" (click)="showRole(row.key)">
                      <ng-icon name="lucidePlus" aria-hidden="true" />
                      Role
                    </button>
                  } @else {
                    <button hlmBtn variant="ghost" size="sm" type="button" (click)="showRole(row.key)">Add role</button>
                  }
                }
                <div class="ml-auto">
                  @if (!alwaysOpen()) {
                    <button hlmBtn variant="outline" size="sm" type="button" (click)="setOpen(row.key, false)">Done</button>
                  } @else if (!tail) {
                    <ng-container [ngTemplateOutlet]="actions" [ngTemplateOutletContext]="{ $implicit: row }" />
                  }
                </div>
              </div>
            </div>
          }

          @if (row.removed) {
            <app-removed-marker (undo)="undoRemove(row)" />
          } @else if (session.canEdit() && row.link === 'none' && row.match) {
            @let match = row.match;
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
          @if (shown()[nameKey(row)]; as text) {
            <hlm-field-error forceShow>{{ text }}</hlm-field-error>
          }

          @let lines = supports().rows.get(row.key) ?? [];
          @let hint = session.canEdit() && !row.removed && row.link === 'none' && row.nameAsWritten.trim() !== '';
          @let note = !editing(row) && row.notes.trim() !== '';
          @let linkable = canLink(row);
          @if (note || lines.length > 0 || hint || linkable) {
            <dl class="grid gap-x-3 gap-y-1 text-sm sm:grid-cols-[7rem_minmax(0,1fr)]">
              @if (note) {
                <dt class="text-muted-foreground text-xs sm:py-0.5">In this citation</dt>
                <dd class="min-w-0 wrap-anywhere" [class.line-through]="row.removed">{{ row.notes }}</dd>
              }
              @if (lines.length > 0 || hint || linkable) {
                <dt class="text-muted-foreground text-xs sm:py-0.5">Supports</dt>
                <dd class="grid min-w-0 gap-1 wrap-anywhere">
                  @for (line of lines; track $index) {
                    <app-support-line
                      [line]="line"
                      [problem]="lineProblem(line)"
                      (opened)="supportOpened.emit(line)"
                      (edited)="editLine(line, row.key)"
                      (removed)="removeLine(line)"
                      (unlinkChanged)="setUnlinked(line, $event)"
                    />
                  }
                  @if (hint) {
                    <p class="text-muted-foreground">Link this name to a person to add what this citation supports.</p>
                  }
                  @if (linkable) {
                    <div>
                      <button hlmBtn variant="ghost" size="xs" type="button" class="-ms-2" [attr.aria-expanded]="linking() === row.key" (click)="toggleLinking(row.key)">
                        <ng-icon name="lucidePlus" aria-hidden="true" />
                        Link a fact or relationship
                      </button>
                    </div>
                  }
                </dd>
              }
            </dl>
          }
          @if (linkable && linking() === row.key) {
            <app-link-panel [row]="row" [form]="form()" (factLinked)="addFact($event)" (relationshipLinked)="addFamily($event)" (factCreated)="createFact(row.key, $event)" (relativeCreated)="createRelative(row.key, $event)" />
          }
          @if (editorAt()?.rowKey === row.key) {
            <ng-container [ngTemplateOutlet]="lineEditor" />
          }
        </div>
      }
    </div>

    @if (session.canEdit() && !alwaysOpen()) {
      <button hlmBtn variant="ghost" size="sm" type="button" (click)="addPerson()">
        <ng-icon name="lucidePlus" aria-hidden="true" />
        Add person
      </button>
    }

    @if (supports().others.length > 0) {
      <section class="mt-3 grid gap-1 text-sm wrap-anywhere" data-others>
        <h3 class="text-muted-foreground text-xs font-medium">Not about anyone named here</h3>
        @for (line of supports().others; track $index) {
          <app-support-line
            [line]="line"
            [problem]="lineProblem(line)"
            (opened)="supportOpened.emit(line)"
            (edited)="editLine(line, null)"
            (removed)="removeLine(line)"
            (unlinkChanged)="setUnlinked(line, $event)"
          />
        }
      </section>
    }
    @if (editorAt()?.rowKey === null) {
      <ng-container [ngTemplateOutlet]="lineEditor" />
    }

    <ng-template #lineEditor>
      @if (editorAt(); as at) {
        @if (at.kind === 'fact') {
          <app-new-fact-editor
            [line]="at.line"
            [names]="names()"
            [rowKey]="at.rowKey"
            [shown]="shown()"
            (changed)="changeFact($event)"
            (removed)="removeFact(at.line.key)"
            (done)="editor.set(null)"
          />
        } @else {
          <app-new-relationship-editor
            [line]="at.line"
            [names]="names()"
            [storedType]="ties.storedType(names(), at.line)"
            [shown]="shown()"
            (changed)="changeFamily($event)"
            (removed)="removeFamily(at.line.key)"
            (done)="finishFamily(at.line.key)"
          />
        }
      }
    </ng-template>

    <ng-template #actions let-row>
      <app-row-menu [label]="'Actions for ' + (rowName(row) || 'this row')" [menu]="rowMenu" [data]="{ $implicit: row }" />
    </ng-template>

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
        @if (row.link !== 'none') {
          <button hlmDropdownMenuItem type="button" (triggered)="change(row)">Unlink person</button>
        }
        <button hlmDropdownMenuItem type="button" variant="destructive" (triggered)="remove(row)">Remove from this citation</button>
      </hlm-dropdown-menu>
    </ng-template>
  `,
})
export class CitationPeople {
  protected readonly session = inject(SessionService);
  protected readonly ties = inject(HeldTies);
  private readonly searches = inject(NameSearches);
  private readonly injector = inject(Injector);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);

  /** The form's name rows, always ending in an empty one. */
  readonly names = input.required<NameRow[]>();
  /** The whole form, which says what the citation supports about the person of each row. */
  readonly form = input.required<CitationForm>();
  /** The messages to show, keyed as `problems` keys them. */
  readonly shown = input<Problems>({});
  /** Whether every row's boxes are open, as on a new citation. */
  readonly alwaysOpen = input(false);
  /** Counts the saves a problem has blocked. */
  readonly blocked = input(0);
  readonly changed = output<NameRow[]>();
  /** A supported line was clicked, to edit its fact or relationship. */
  readonly supportOpened = output<SupportLine>();
  /** A stored line was unlinked from the citation, or put back. */
  readonly unlinkChanged = output<{ citationLinkId: string; unlinked: boolean }>();
  /** The form's fact lines, after one was added, linked, changed or removed. */
  readonly factsChanged = output<FactLine[]>();
  /** The form's family lines, after one was added, linked, changed or removed. */
  readonly familiesChanged = output<FamilyLine[]>();

  protected readonly sexLabel = sexLabel;
  protected readonly label = label;
  protected readonly roles = citationNameRoles;
  protected readonly sexes = sexChoices;
  protected readonly nameKey = nameKey;

  protected readonly linkedName = linkedName;
  protected readonly rowName = rowName;

  /** The keys of the rows whose boxes are open. */
  private readonly open = signal<ReadonlySet<number>>(new Set());
  /** The keys of the rows whose role is asked for, set or not. */
  protected readonly roleShown = signal<ReadonlySet<number>>(new Set());

  /** The key of the row whose panel of things to link is open. */
  protected readonly linking = signal<number | null>(null);

  protected readonly supports = computed(() => supportsOf(this.form()));
  /** The line written here whose boxes are open, if any. */
  protected readonly editor = signal<OpenEditor | null>(null);
  /**
   * The open line and where its boxes are drawn: under the row they were opened from, else under the first row that shows
   * the line, else after the rows. A fact's boxes leave a row that stops showing the fact. A relationship's stay under
   * their row while it can be named, since the line moves to the child's row once one is chosen. Boxes opened under no
   * row stay there while people are chosen.
   */
  protected readonly editorAt = computed(() => {
    const open = this.editor();
    if (!open) {
      return null;
    }
    const shows = (key: number) => this.supports().rows.get(key)?.some((s) => this.isOpenLine(s, open)) ?? false;
    const rowKeyWhile = (stays: (key: number) => boolean) =>
      open.rowKey === null || stays(open.rowKey) ? open.rowKey : (this.names().find((row) => shows(row.key))?.key ?? null);
    if (open.kind === 'fact') {
      const line = this.form().facts.find((l) => l.key === open.lineKey && !isStored(l) && l.existingFactId === null);
      return line ? { kind: 'fact' as const, line, rowKey: rowKeyWhile(shows) } : null;
    }
    const line = this.form().families.find((l) => l.key === open.lineKey && l.existingRelationshipId === null);
    const named = (key: number) => namedPeople(this.names()).some((row) => row.key === key);
    return line ? { kind: 'relationship' as const, line, rowKey: rowKeyWhile(named) } : null;
  });
  /** The rows on the screen: all but the empty last one, unless it is open. */
  protected readonly drawn = computed(() => {
    const rows = this.names();
    return rows.filter((row, i) => i < rows.length - 1 || (this.session.canEdit() && (this.alwaysOpen() || this.open().has(row.key))));
  });
  /** How many people the citation names: the rows kept that write a name or are linked to someone. */
  protected readonly count = computed(
    () => this.names().filter((row) => !row.removed && (row.nameAsWritten.trim() !== '' || row.link === 'person')).length,
  );

  protected editing(row: NameRow): boolean {
    return this.session.canEdit() && !row.removed && (this.alwaysOpen() || this.open().has(row.key));
  }

  protected setOpen(key: number, open: boolean): void {
    this.open.update((keys) => new Set(open ? [...keys, key] : [...keys].filter((other) => other !== key)));
  }

  constructor() {
    effect(() => {
      if (this.blocked() > 0) {
        untracked(() => this.openProblem());
      }
    });
    // Runs again as the reads arrive. The component is made anew with each form started over, which drops what it awaits.
    effect(() => {
      if (this.ties.waiting()) {
        this.linkHeldTies();
      }
    });
  }

  private isOpenLine(line: SupportLine, open: Pick<OpenEditor, 'kind' | 'lineKey'>): boolean {
    return line.state === 'new' && line.kind === open.kind && line.lineKey === open.lineKey;
  }

  /** Whether something can be added through the row: it is one a line can name, linked to a person or a new one. */
  protected canLink(row: NameRow): boolean {
    return this.session.canEdit() && !row.removed && namedPeople([row]).length > 0;
  }

  /** Opens the first row, or line written here, that holds a problem a save was blocked by, in the order they are drawn. */
  private openProblem(): void {
    const openLine = (lines: SupportLine[] | undefined, rowKey: number | null): boolean => {
      const line = lines?.find((l) => l.state === 'new' && supportProblem(l, this.shown()) !== null);
      if (line) {
        this.openEditor(line, rowKey);
      }
      return line !== undefined;
    };
    for (const row of this.names()) {
      if (!row.removed && this.shown()[nameKey(row)]) {
        this.setOpen(row.key, true);
        return;
      }
      if (openLine(this.supports().rows.get(row.key), row.key)) {
        return;
      }
    }
    openLine(this.supports().others, null);
  }

  private openEditor(line: SupportLine, rowKey: number | null): void {
    const open = this.editorAt();
    // Boxes already open on the line stay where they are.
    if (line.lineKey === null || (open && this.isOpenLine(line, { kind: open.kind, lineKey: open.line.key }))) {
      return;
    }
    this.showEditor({ kind: line.kind, lineKey: line.lineKey, rowKey });
  }

  /** Opens a line's boxes. A family line opened is no longer done with, so nothing is moved off it until Done again. */
  private showEditor(editor: OpenEditor): void {
    if (editor.kind === 'relationship') {
      this.ties.stop([editor.lineKey]);
    }
    this.editor.set(editor);
  }

  /** Opens the boxes of a line written here from its menu, and puts the cursor in them. */
  protected editLine(line: SupportLine, rowKey: number | null): void {
    this.openEditor(line, rowKey);
    this.focusEditor(line.kind);
  }

  private focusEditor(kind: SupportLine['kind']): void {
    focusNewLine(this.host, this.injector, kind === 'fact' ? '[data-fact-editor]' : '[data-relationship-editor]', 'input, select, textarea');
  }

  /** Adds a new fact about the row's person, and opens its boxes under the row. */
  protected createFact(rowKey: number, type: string): void {
    const blank = emptyFact(nextKey(this.form().facts), type);
    const line = { ...blank, people: factPeople(type) === 'pair' ? [rowKey, -1] : [rowKey] };
    this.linking.set(null);
    this.factsChanged.emit([...this.form().facts, line]);
    this.showEditor({ kind: 'fact', lineKey: line.key, rowKey });
    this.focusEditor('fact');
  }

  /** Adds a new parent or child of the row's person, and opens its boxes under the row. */
  protected createRelative(rowKey: number, relative: 'parent' | 'child'): void {
    const blank = emptyFamily(nextKey(this.form().families));
    const line: FamilyLine = relative === 'parent' ? { ...blank, child: rowKey } : { ...blank, parents: [rowKey, -1] };
    this.linking.set(null);
    this.familiesChanged.emit([...this.form().families, line]);
    this.showEditor({ kind: 'relationship', lineKey: line.key, rowKey });
    this.focusEditor('relationship');
  }

  protected changeFamily(line: FamilyLine): void {
    this.familiesChanged.emit(this.form().families.map((l) => (l.key === line.key ? line : l)));
  }

  protected removeFamily(key: number): void {
    this.editor.set(null);
    this.ties.stop([key]);
    this.familiesChanged.emit(this.form().families.filter((l) => l.key !== key));
  }

  /** Closes the line's boxes and moves the parents the tree already holds off it, now or once the reads say which. */
  protected finishFamily(key: number): void {
    this.editor.set(null);
    this.ties.wait(key);
    this.linkHeldTies();
  }

  /** Moves the parents the tree already holds off the lines done with, as far as the reads have arrived. */
  private linkHeldTies(): void {
    const families = this.ties.settle(this.form());
    if (families) {
      untracked(() => this.familiesChanged.emit(families));
    }
  }

  protected changeFact(line: FactLine): void {
    this.factsChanged.emit(this.form().facts.map((l) => (l.key === line.key ? line : l)));
  }

  protected removeFact(key: number): void {
    this.editor.set(null);
    this.factsChanged.emit(this.form().facts.filter((l) => l.key !== key));
  }

  protected toggleLinking(key: number): void {
    this.linking.update((open) => (open === key ? null : key));
  }

  protected addFact(line: FactLine): void {
    this.linking.set(null);
    this.factsChanged.emit([...this.form().facts, line]);
  }

  protected addFamily(line: FamilyLine): void {
    this.linking.set(null);
    this.familiesChanged.emit([...this.form().families, line]);
  }

  protected removeLine(line: SupportLine): void {
    const open = this.editor();
    if (open && open.kind === line.kind && open.lineKey === line.lineKey) {
      this.editor.set(null);
    }
    if (line.kind === 'fact') {
      this.factsChanged.emit(this.form().facts.filter((l) => l.key !== line.lineKey));
    } else {
      this.ties.stop([line.lineKey!]);
      this.familiesChanged.emit(this.form().families.filter((l) => l.key !== line.lineKey));
    }
  }

  /** What blocks a save, shown under a line whose own boxes are not on the screen: a linked line, or a new one while closed. */
  protected lineProblem(line: SupportLine): string | null {
    const open = this.editorAt();
    return open && this.isOpenLine(line, { kind: open.kind, lineKey: open.line.key }) ? null : supportProblem(line, this.shown());
  }

  protected showRole(key: number): void {
    this.roleShown.update((keys) => new Set([...keys, key]));
  }

  /** Whether the citation writes the linked person's name differently, not only in its capitals, accents or spacing. */
  protected writtenOtherwise(row: NameRow): boolean {
    return row.nameAsWritten.trim() !== '' && !sameText(row.nameAsWritten, linkedName(row));
  }

  protected setUnlinked(line: SupportLine, unlinked: boolean): void {
    if (line.citationLinkId !== null) {
      this.unlinkChanged.emit({ citationLinkId: line.citationLinkId, unlinked });
    }
  }

  protected addPerson(): void {
    this.openAndFocus(this.names()[this.names().length - 1].key);
  }

  /** Opens the row and puts the cursor in its name box, once that is drawn. */
  private openAndFocus(key: number): void {
    this.setOpen(key, true);
    const focus = () => {
      const box = this.host.nativeElement.querySelector<HTMLInputElement>(`#name-${key}`);
      box?.focus();
      return box !== null;
    };
    if (!focus()) {
      afterNextRender(focus, { injector: this.injector });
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
      this.searches.run(row.key, text, (hits) => this.settle(row.key, hits));
    }
  }

  protected typeNotes(row: NameRow, event: Event): void {
    this.update(row, { notes: (event.target as HTMLInputElement).value });
  }

  protected nextRow(event: Event, row: NameRow): void {
    event.preventDefault();
    const rows = this.names();
    const next = rows.slice(rows.findIndex((r) => r.key === row.key) + 1).find((r) => !r.removed);
    if (next) {
      this.openAndFocus(next.key);
    }
  }

  protected link(row: NameRow, match: NameMatch): void {
    this.searches.drop(row.key);
    this.update(row, { link: 'person', personId: match.personId, personName: match.personName, match: null });
  }

  protected decline(row: NameRow): void {
    this.update(row, { declined: row.nameAsWritten, match: null });
  }

  protected addToTree(row: NameRow): void {
    this.searches.drop(row.key);
    this.update(row, { link: 'new', personId: null, sex: 'unknown', match: null });
  }

  protected setRole(row: NameRow, role: string): void {
    // The select stays where it is when the role is cleared.
    this.showRole(row.key);
    this.update(row, { role });
  }

  protected setSex(row: NameRow, sex: string): void {
    this.update(row, { sex });
  }

  protected change(row: NameRow): void {
    this.linking.set(null);
    this.update(row, { link: 'none', personId: null, personName: '', sex: 'unknown', match: null });
  }

  protected picked(row: NameRow, hit: SearchHit): void {
    this.searches.drop(row.key);
    this.update(row, { link: 'person', personId: hit.id, personName: hit.untrusted.nameAsWritten ?? row.nameAsWritten, match: null });
  }

  /** Drops a row written in this form; a stored row is marked, and goes when the citation is saved. */
  protected remove(row: NameRow): void {
    this.searches.drop(row.key);
    if (row.id !== null) {
      this.update(row, { removed: true });
      return;
    }
    this.emit(this.names().filter((r) => r.key !== row.key));
  }

  protected undoRemove(row: NameRow): void {
    this.update(row, { removed: false });
  }

  /** Asks or withdraws the row's question, from what the search for its name found. */
  private settle(key: number, hits: SearchHit[] | null): void {
    const row = this.names().find((r) => r.key === key);
    if (!row || row.link !== 'none') {
      return;
    }
    const match = nameMatch(row, hits);
    if (match !== null || row.match !== null) {
      this.update(row, { match });
    }
  }
}
