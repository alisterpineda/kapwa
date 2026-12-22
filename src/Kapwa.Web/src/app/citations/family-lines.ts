import { Component, ElementRef, Injector, computed, inject, input, output } from '@angular/core';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucidePencil, lucidePlus } from '@ng-icons/lucide';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmDialogService } from '@spartan-ng/helm/dialog';
import { HlmFieldImports } from '@spartan-ng/helm/field';
import { HlmNativeSelectImports } from '@spartan-ng/helm/native-select';
import { relationshipTypeLabel } from '../core/labels';
import { SessionService } from '../core/session.service';
import { parentChildTypes } from '../core/vocabulary';
import { openEditDialog } from '../edit/open-dialog';
import { RelationshipDialog } from '../edit/relationship-dialog';
import {
  FamilyLine,
  NameRow,
  Problems,
  RemovalChange,
  StoredFamilyLine,
  StoredRelationship,
  emptyFamily,
  familyChild,
  familyKey,
  familyParents,
  linkedPersonId,
  namedPeople,
  nextKey,
  storedFamilyLines,
} from './citation-form';
import { CitationPersons } from './citation-persons';
import { focusNewLine } from './focus-new-line';
import { RemovalAnswer, RemovalPrompt } from './removal-prompt';
import { RemovedMarker } from './removed-marker';

/** The family lines the citation states, one line each. */
@Component({
  selector: 'app-family-lines',
  imports: [NgIcon, RemovalPrompt, RemovedMarker, HlmButton, HlmFieldImports, HlmNativeSelectImports],
  providers: [provideIcons({ lucidePencil, lucidePlus })],
  template: `
    <div class="grid gap-4">
      @if (session.canEdit()) {
        <div>
          <button hlmBtn variant="outline" size="sm" type="button" (click)="addFamily()">
            <ng-icon name="lucidePlus" />
            Add parents
          </button>
        </div>
      }

      @for (line of newFamilies(); track line.key) {
        <div class="bg-muted/30 grid gap-3 rounded-md p-3" data-family-line data-new>
          <div class="flex items-center justify-between gap-2">
            <h3 class="text-sm font-medium">Parents of …</h3>
            <button hlmBtn variant="ghost" size="sm" type="button" aria-label="Remove this family line" (click)="removeFamily(line)">
              Remove
            </button>
          </div>

          <div class="grid gap-3 sm:grid-cols-3">
            <hlm-field>
              <label hlmFieldLabel [for]="id('family', line.key, 'child')">Child</label>
              <hlm-native-select
                data-child
                [selectId]="id('family', line.key, 'child')"
                [value]="'' + line.child"
                (valueChange)="setFamily(line, { child: pick($event) })"
              >
                <option hlmNativeSelectOption value="-1"></option>
                @for (row of people(); track row.key) {
                  <option hlmNativeSelectOption [value]="'' + row.key">{{ row.nameAsWritten }}</option>
                }
              </hlm-native-select>
            </hlm-field>
            @for (slot of [0, 1]; track slot) {
              <hlm-field>
                <label hlmFieldLabel [for]="id('family', line.key, 'parent-' + slot)">Parent</label>
                <hlm-native-select
                  data-parent
                  [selectId]="id('family', line.key, 'parent-' + slot)"
                  [value]="'' + line.parents[slot]"
                  (valueChange)="setParent(line, slot, $event)"
                >
                  <option hlmNativeSelectOption value="-1"></option>
                  @for (row of people(); track row.key) {
                    <option hlmNativeSelectOption [value]="'' + row.key">{{ row.nameAsWritten }}</option>
                  }
                </hlm-native-select>
              </hlm-field>
            }
          </div>
          @if (shown()[familyKey(line)]; as text) {
            <hlm-field-error forceShow>{{ text }}</hlm-field-error>
          }

          @let stored = storedFamilyType(line);
          <hlm-field class="sm:max-w-xs">
            <label hlmFieldLabel [for]="id('family', line.key, 'type')">Type</label>
            <hlm-native-select
              data-type
              [selectId]="id('family', line.key, 'type')"
              [disabled]="stored !== null"
              [value]="stored ?? line.type"
              (valueChange)="setFamily(line, { type: $event ?? 'birth' })"
            >
              @for (type of types; track type) {
                <option hlmNativeSelectOption [value]="type">{{ typeLabel(type) }}</option>
              }
            </hlm-native-select>
            @if (stored !== null) {
              <hlm-field-description>Already in the tree. This citation is added as evidence; nothing is duplicated.</hlm-field-description>
            } @else {
              <hlm-field-description>New</hlm-field-description>
            }
          </hlm-field>
        </div>
      }

      @if (storedFamilies().length > 0) {
        <div class="divide-y divide-border/70">
          @for (line of storedFamilies(); track line.key) {
            @let gone = removed(line.parents);
            <div class="grid gap-1.5 py-2.5 first:pt-0" data-family-line data-stored>
              <div class="flex items-center justify-between gap-2">
                <h3 class="text-sm font-medium">Parents of {{ line.child.name }}</h3>
                @if (gone) {
                  <app-removed-marker (undo)="requestRemoval(line.parents, 'undo')" />
                } @else if (session.canEdit()) {
                  <button hlmBtn variant="ghost" size="xs" type="button" class="text-muted-foreground hover:text-foreground" (click)="requestRemoval(line.parents, 'mark')">Remove</button>
                }
              </div>
              <div class="grid gap-0.5" [class.line-through]="gone">
                @for (parent of line.parents; track parent.citationLinkId) {
                  <div class="flex items-center gap-1.5 text-sm" [attr.id]="'link-' + parent.citationLinkId">
                    <span>{{ parent.from.name }}</span>
                    @if (!gone && session.canEdit()) {
                      <button
                        hlmBtn
                        variant="ghost"
                        size="icon-sm"
                        type="button"
                        class="text-muted-foreground hover:text-foreground size-7"
                        data-edit-relationship
                        [attr.aria-label]="'Edit relationship of ' + parent.from.name + ' to ' + line.child.name"
                        (click)="editRelationship(parent)"
                      >
                        <ng-icon name="lucidePencil" class="text-xs" />
                      </button>
                    }
                  </div>
                }
              </div>
              <p class="text-muted-foreground text-xs">{{ summary(line.parents) }}</p>
              @if (asking(line.parents); as count) {
                <app-removal-prompt [text]="promptText(count)" (answered)="answer(line.parents, $event)" />
              }
            </div>
          }
        </div>
      }

    </div>
  `,
})
export class FamilyLines {
  protected readonly session = inject(SessionService);
  /** The form's family lines. */
  readonly families = input.required<FamilyLine[]>();
  /** The form's name rows, which a line can name once they are linked or new. */
  readonly names = input.required<NameRow[]>();
  /** The messages to show, keyed as `problems` keys them. */
  readonly shown = input<Problems>({});
  /** The relationships the stored citation states, shown as lines that have no type to choose. */
  readonly stored = input<StoredRelationship[]>([]);
  /** The user removing stored lines, answering what to do with what only this citation supports, or bringing them back. */
  readonly removal = output<RemovalChange>();
  /** A stored relationship's type or status was saved, so the citation's read has changed. */
  readonly relationshipEdited = output<void>();
  readonly familiesChanged = output<FamilyLine[]>();

  private readonly persons = inject(CitationPersons);
  private readonly dialogs = inject(HlmDialogService);

  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly injector = inject(Injector);

  /** The lines written in this form, the last added first. */
  protected readonly newFamilies = computed(() => [...this.families()].reverse());
  protected readonly storedFamilies = computed<StoredFamilyLine[]>(() => storedFamilyLines(this.stored()));

  protected readonly familyKey = familyKey;
  protected readonly typeLabel = relationshipTypeLabel;
  protected readonly types = parentChildTypes;

  protected removed(relationships: StoredRelationship[]): boolean {
    return relationships.every((r) => r.removal !== null);
  }

  /** How many of the line's relationships wait for the answer to the question about what only this citation supports. */
  protected asking(relationships: StoredRelationship[]): number {
    return relationships.filter((r) => r.removal === 'asking').length;
  }

  protected promptText(count: number): string {
    return count === 1
      ? 'This citation is the only evidence for this relationship.'
      : `This citation is the only evidence for these ${count} relationships.`;
  }

  protected requestRemoval(relationships: StoredRelationship[], action: RemovalChange['action']): void {
    this.removal.emit({ linkIds: relationships.map((r) => r.citationLinkId), action });
  }

  protected answer(relationships: StoredRelationship[], answer: RemovalAnswer): void {
    const asked = relationships.filter((r) => r.removal === 'asking');
    // Cancelling the question puts the whole line back.
    this.removal.emit(
      answer === 'cancel'
        ? { linkIds: relationships.map((r) => r.citationLinkId), action: 'undo' }
        : { linkIds: asked.map((r) => r.citationLinkId), action: answer },
    );
  }

  /** The type, status and count of a stored line, as grey text. */
  protected summary(relationships: StoredRelationship[]): string {
    const parts = [relationshipTypeLabel(relationships[0].relationshipType)];
    const statuses = [...new Set(relationships.map((r) => r.status).filter((status): status is string => status !== null))];
    if (statuses.length > 0) {
      parts.push(statuses.map((status) => status.toLowerCase()).join(' / '));
    }
    const most = Math.max(...relationships.map((r) => r.citedByCount));
    parts.push(most <= 1 ? 'cited by this citation only' : `cited by ${most} citations`);
    return parts.join(' · ');
  }

  protected editRelationship(relationship: StoredRelationship): void {
    openEditDialog(
      this.dialogs,
      RelationshipDialog,
      {
        relationshipId: relationship.relationshipId,
        relationshipType: relationship.relationshipType,
        status: relationship.status,
        notes: relationship.notes === '' ? null : relationship.notes,
        citedByCount: relationship.citedByCount,
      },
      () => this.relationshipEdited.emit(),
    );
  }

  protected people(): NameRow[] {
    return namedPeople(this.names());
  }

  protected id(kind: string, key: number, box: string): string {
    return `${kind}-${key}-${box}`;
  }

  protected pick(value: string | null | undefined): number {
    return Number(value ?? -1);
  }

  /** The relationship the person already has with another, by the person's role, from the person's read. */
  private storedBetween(ownKey: number, otherKey: number, role: string): string | null {
    const own = linkedPersonId(this.names(), ownKey);
    const other = linkedPersonId(this.names(), otherKey);
    if (own === null || other === null) {
      return null;
    }
    const person = this.persons.read(own)();
    const found = person?.relationships.find((r) => r.role === role && r.otherPerson.personId === other);
    return found ? found.relationshipType : null;
  }

  /** The stored type when every parent the line names is already the child's parent, else null. */
  protected storedFamilyType(line: FamilyLine): string | null {
    const child = familyChild(line, this.names());
    const parents = familyParents(line, this.names());
    if (child === -1 || parents.length === 0) {
      return null;
    }
    const stored = parents.map((parent) => this.storedBetween(child, parent, 'child'));
    return stored.every((type) => type !== null) ? stored[0] : null;
  }

  protected addFamily(): void {
    this.familiesChanged.emit([...this.families(), emptyFamily(nextKey(this.families()))]);
    // The new line is drawn first; once it is, it is scrolled to and its Child select takes the cursor.
    focusNewLine(this.host, this.injector, '[data-family-line][data-new]', 'select');
  }

  protected removeFamily(line: FamilyLine): void {
    this.familiesChanged.emit(this.families().filter((l) => l.key !== line.key));
  }

  protected setFamily(line: FamilyLine, patch: Partial<FamilyLine>): void {
    this.familiesChanged.emit(this.families().map((l) => (l.key === line.key ? { ...l, ...patch } : l)));
  }

  protected setParent(line: FamilyLine, slot: number, value: string | null | undefined): void {
    const parents: [number, number] = [line.parents[0], line.parents[1]];
    parents[slot] = this.pick(value);
    this.setFamily(line, { parents });
  }
}
