import { Component, computed, inject, input, output } from '@angular/core';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmInput } from '@spartan-ng/helm/input';
import { HlmDialogService } from '@spartan-ng/helm/dialog';
import { HlmLabel } from '@spartan-ng/helm/label';
import { HlmNativeSelectImports } from '@spartan-ng/helm/native-select';
import { relationshipTypeLabel } from '../core/labels';
import { parentChildTypes } from '../core/vocabulary';
import { openEditDialog } from '../edit/open-dialog';
import { RelationshipDialog } from '../edit/relationship-dialog';
import {
  CoupleLine,
  FamilyLine,
  NameRow,
  Problems,
  RemovalChange,
  StoredFamilyLine,
  StoredRelationship,
  coupleKey,
  couplePeople,
  emptyCouple,
  emptyFamily,
  familyChild,
  familyKey,
  familyParents,
  linkedPersonId,
  namedPeople,
  nextKey,
  storedCoupleLines,
  storedFamilyLines,
} from './citation-form';
import { CitationPersons } from './citation-persons';
import { RemovalAnswer, RemovalPrompt } from './removal-prompt';
import { RemovedMarker } from './removed-marker';

/** The family and couple lines the citation states, one line each. */
@Component({
  selector: 'app-family-lines',
  imports: [RemovalPrompt, RemovedMarker, HlmButton, HlmInput, HlmLabel, HlmNativeSelectImports],
  template: `
    <div class="grid gap-4">
      <div class="flex flex-wrap items-center gap-2">
        <span class="text-sm font-medium">Add:</span>
        <button hlmBtn variant="outline" size="sm" type="button" (click)="addFamily()">Parents of …</button>
        <button hlmBtn variant="outline" size="sm" type="button" (click)="addCouple()">Married couple</button>
      </div>

      @for (line of storedFamilies(); track line.key) {
        @let gone = removed(line.parents);
        <div class="grid gap-3 border-l-2 pl-3" data-family-line data-stored>
          <div class="flex items-center justify-between gap-2">
            <h3 class="font-medium">Parents of {{ line.child.name }}</h3>
            @if (gone) {
              <app-removed-marker (undo)="requestRemoval(line.parents, 'undo')" />
            } @else {
              <button hlmBtn variant="ghost" size="sm" type="button" (click)="requestRemoval(line.parents, 'mark')">Remove</button>
            }
          </div>
          <div class="grid gap-1" [class.line-through]="gone">
            @for (parent of line.parents; track parent.citationLinkId) {
              <div class="flex items-center gap-2 text-sm" [attr.id]="'link-' + parent.citationLinkId">
                <span>{{ parent.from.name }}</span>
                @if (!gone) {
                  <button hlmBtn variant="ghost" size="sm" type="button" (click)="editRelationship(parent)">Edit relationship</button>
                }
              </div>
            }
          </div>
          <p class="text-muted-foreground text-sm">{{ summary(line.parents) }}</p>
          @if (asking(line.parents); as count) {
            <app-removal-prompt [text]="promptText(count)" (answered)="answer(line.parents, $event)" />
          }
          @if (!gone) {
            @for (box of quoteBoxes(line.parents); track box.label) {
              <div class="grid gap-2">
                <label hlmLabel [for]="'quote-' + box.rels[0].citationLinkId">{{ box.label }}</label>
                <input hlmInput type="text" [id]="'quote-' + box.rels[0].citationLinkId" [value]="box.rels[0].quote" (input)="setQuote(box.rels, typed($event))" />
              </div>
            }
          }
        </div>
      }

      @for (rel of storedCouples(); track rel.citationLinkId) {
        @let gone = removed([rel]);
        <div class="grid gap-3 border-l-2 pl-3" data-couple-line data-stored [attr.id]="'link-' + rel.citationLinkId">
          <div class="flex items-center justify-between gap-2">
            <h3 class="font-medium">Married couple</h3>
            @if (gone) {
              <app-removed-marker (undo)="requestRemoval([rel], 'undo')" />
            } @else {
              <div class="flex items-center gap-1">
                <button hlmBtn variant="ghost" size="sm" type="button" (click)="editRelationship(rel)">Edit relationship</button>
                <button hlmBtn variant="ghost" size="sm" type="button" (click)="requestRemoval([rel], 'mark')">Remove</button>
              </div>
            }
          </div>
          <p class="text-sm" [class.line-through]="gone">{{ rel.from.name }} and {{ rel.to.name }}</p>
          <p class="text-muted-foreground text-sm">{{ summary([rel]) }}</p>
          @if (asking([rel]); as count) {
            <app-removal-prompt [text]="promptText(count)" (answered)="answer([rel], $event)" />
          }
          @if (!gone) {
            <div class="grid gap-2">
              <label hlmLabel [for]="'quote-' + rel.citationLinkId">Quote</label>
              <input hlmInput type="text" [id]="'quote-' + rel.citationLinkId" [value]="rel.quote" (input)="setQuote([rel], typed($event))" />
            </div>
          }
        </div>
      }

      @for (line of families(); track line.key) {
        <div class="grid gap-3 border-l-2 pl-3" data-family-line>
          <div class="flex items-center justify-between gap-2">
            <h3 class="font-medium">Parents of …</h3>
            <button hlmBtn variant="ghost" size="sm" type="button" aria-label="Remove this family line" (click)="removeFamily(line)">
              Remove
            </button>
          </div>

          <div class="grid gap-3 sm:grid-cols-3">
            <div class="grid gap-2">
              <label hlmLabel [for]="id('family', line.key, 'child')">Child</label>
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
            </div>
            @for (slot of [0, 1]; track slot) {
              <div class="grid gap-2">
                <label hlmLabel [for]="id('family', line.key, 'parent-' + slot)">Parent</label>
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
              </div>
            }
          </div>
          @if (shown()[familyKey(line)]; as text) {
            <p class="text-destructive text-sm" role="alert">{{ text }}</p>
          }

          @let stored = storedFamilyType(line);
          <div class="grid gap-2 sm:max-w-xs">
            <label hlmLabel [for]="id('family', line.key, 'type')">Type</label>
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
          </div>
          @if (stored !== null) {
            <p class="text-muted-foreground text-sm">Already in the tree. This citation is added as evidence; nothing is duplicated.</p>
          } @else {
            <p class="text-muted-foreground text-sm">New</p>
          }

          <div class="grid gap-2">
            <label hlmLabel [for]="id('family', line.key, 'quote')">Quote</label>
            <input
              hlmInput
              type="text"
              [id]="id('family', line.key, 'quote')"
              [value]="line.quote"
              (input)="setFamily(line, { quote: typed($event) })"
            />
          </div>
        </div>
      }

      @for (line of couples(); track line.key) {
        <div class="grid gap-3 border-l-2 pl-3" data-couple-line>
          <div class="flex items-center justify-between gap-2">
            <h3 class="font-medium">Married couple</h3>
            <button hlmBtn variant="ghost" size="sm" type="button" aria-label="Remove this couple" (click)="removeCouple(line)">
              Remove
            </button>
          </div>

          <div class="grid gap-3 sm:grid-cols-2">
            @for (slot of [0, 1]; track slot) {
              <div class="grid gap-2">
                <label hlmLabel [for]="id('couple', line.key, 'person-' + slot)">{{ slot === 0 ? 'First person' : 'Second person' }}</label>
                <hlm-native-select
                  data-spouse
                  [selectId]="id('couple', line.key, 'person-' + slot)"
                  [value]="'' + line.people[slot]"
                  (valueChange)="setSpouse(line, slot, $event)"
                >
                  <option hlmNativeSelectOption value="-1"></option>
                  @for (row of people(); track row.key) {
                    <option hlmNativeSelectOption [value]="'' + row.key">{{ row.nameAsWritten }}</option>
                  }
                </hlm-native-select>
              </div>
            }
          </div>
          @if (shown()[coupleKey(line)]; as text) {
            <p class="text-destructive text-sm" role="alert">{{ text }}</p>
          }

          @let storedCouple = storedCoupleType(line);
          @if (storedCouple !== null) {
            <p class="text-muted-foreground text-sm">
              Already in the tree as {{ typeLabel(storedCouple).toLowerCase() }}. This citation is added as evidence; nothing is duplicated.
            </p>
          } @else {
            <p class="text-muted-foreground text-sm">New</p>
          }

          <div class="grid gap-2">
            <label hlmLabel [for]="id('couple', line.key, 'quote')">Quote</label>
            <input
              hlmInput
              type="text"
              [id]="id('couple', line.key, 'quote')"
              [value]="line.quote"
              (input)="setCouple(line, { quote: typed($event) })"
            />
          </div>
        </div>
      }
    </div>
  `,
})
export class FamilyLines {
  /** The form's family lines. */
  readonly families = input.required<FamilyLine[]>();
  /** The form's couple lines. */
  readonly couples = input.required<CoupleLine[]>();
  /** The form's name rows, which a line can name once they are linked or new. */
  readonly names = input.required<NameRow[]>();
  /** The messages to show, keyed as `problems` keys them. */
  readonly shown = input<Problems>({});
  /** The relationships the stored citation states, shown as lines that have no type to choose. */
  readonly stored = input<StoredRelationship[]>([]);
  /** The stored relationships with a quote typed. */
  readonly storedChanged = output<StoredRelationship[]>();
  /** The user removing stored lines, answering what to do with what only this citation supports, or bringing them back. */
  readonly removal = output<RemovalChange>();
  /** A stored relationship's type or status was saved, so the citation's read has changed. */
  readonly relationshipEdited = output<void>();
  readonly familiesChanged = output<FamilyLine[]>();
  readonly couplesChanged = output<CoupleLine[]>();

  private readonly persons = inject(CitationPersons);
  private readonly dialogs = inject(HlmDialogService);

  protected readonly storedFamilies = computed<StoredFamilyLine[]>(() => storedFamilyLines(this.stored()));
  protected readonly storedCouples = computed(() => storedCoupleLines(this.stored()));

  protected readonly familyKey = familyKey;
  protected readonly coupleKey = coupleKey;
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

  /** One quote box for a line whose relationships agree on their quote, else one box for each. */
  protected quoteBoxes(relationships: StoredRelationship[]): { label: string; rels: StoredRelationship[] }[] {
    return relationships.every((r) => r.quote === relationships[0].quote)
      ? [{ label: 'Quote', rels: relationships }]
      : relationships.map((r) => ({ label: `Quote, ${r.from.name}`, rels: [r] }));
  }

  protected setQuote(relationships: StoredRelationship[], quote: string): void {
    const links = new Set(relationships.map((r) => r.citationLinkId));
    this.storedChanged.emit(this.stored().map((r) => (links.has(r.citationLinkId) ? { ...r, quote } : r)));
  }

  protected editRelationship(relationship: StoredRelationship): void {
    openEditDialog(
      this.dialogs,
      RelationshipDialog,
      {
        relationshipId: relationship.relationshipId,
        kind: relationship.kind,
        relationshipType: relationship.relationshipType,
        status: relationship.status,
        notes: relationship.notes === '' ? null : relationship.notes,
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

  protected typed(event: Event): string {
    return (event.target as HTMLInputElement).value;
  }

  protected pick(value: string | null | undefined): number {
    return Number(value ?? -1);
  }

  /** The relationships of this kind the person already has with another, from the person's read. */
  private storedBetween(ownKey: number, otherKey: number, kind: string, role: string): string | null {
    const own = linkedPersonId(this.names(), ownKey);
    const other = linkedPersonId(this.names(), otherKey);
    if (own === null || other === null) {
      return null;
    }
    const person = this.persons.read(own)();
    const found = person?.relationships.find((r) => r.kind === kind && r.role === role && r.otherPerson.personId === other);
    return found ? found.relationshipType : null;
  }

  /** The stored type when every parent the line names is already the child's parent, else null. */
  protected storedFamilyType(line: FamilyLine): string | null {
    const child = familyChild(line, this.names());
    const parents = familyParents(line, this.names());
    if (child === -1 || parents.length === 0) {
      return null;
    }
    const stored = parents.map((parent) => this.storedBetween(child, parent, 'parent_child', 'child'));
    return stored.every((type) => type !== null) ? stored[0] : null;
  }

  /** The stored type when the two people are already a couple, else null. */
  protected storedCoupleType(line: CoupleLine): string | null {
    const [first, second] = couplePeople(line, this.names());
    if (first === -1 || second === -1 || first === second) {
      return null;
    }
    return this.storedBetween(first, second, 'couple', 'spouse');
  }

  protected addFamily(): void {
    this.familiesChanged.emit([...this.families(), emptyFamily(nextKey(this.families()))]);
  }

  protected addCouple(): void {
    this.couplesChanged.emit([...this.couples(), emptyCouple(nextKey(this.couples()))]);
  }

  protected removeFamily(line: FamilyLine): void {
    this.familiesChanged.emit(this.families().filter((l) => l.key !== line.key));
  }

  protected removeCouple(line: CoupleLine): void {
    this.couplesChanged.emit(this.couples().filter((l) => l.key !== line.key));
  }

  protected setFamily(line: FamilyLine, patch: Partial<FamilyLine>): void {
    this.familiesChanged.emit(this.families().map((l) => (l.key === line.key ? { ...l, ...patch } : l)));
  }

  protected setCouple(line: CoupleLine, patch: Partial<CoupleLine>): void {
    this.couplesChanged.emit(this.couples().map((l) => (l.key === line.key ? { ...l, ...patch } : l)));
  }

  protected setParent(line: FamilyLine, slot: number, value: string | null | undefined): void {
    const parents: [number, number] = [line.parents[0], line.parents[1]];
    parents[slot] = this.pick(value);
    this.setFamily(line, { parents });
  }

  protected setSpouse(line: CoupleLine, slot: number, value: string | null | undefined): void {
    const people: [number, number] = [line.people[0], line.people[1]];
    people[slot] = this.pick(value);
    this.setCouple(line, { people });
  }
}
