import { Component, computed, inject, input, output, signal } from '@angular/core';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucidePlus } from '@ng-icons/lucide';
import { BrnDialogState } from '@spartan-ng/brain/dialog';
import { HlmAlertImports } from '@spartan-ng/helm/alert';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmCommandImports } from '@spartan-ng/helm/command';
import { HlmPopoverImports } from '@spartan-ng/helm/popover';
import { HlmSkeletonImports } from '@spartan-ng/helm/skeleton';
import { label } from '../core/labels';
import { FactView, PersonView, RelationshipView } from '../core/models';
import { factTypes } from '../core/vocabulary';
import { personFactText, relatedName, relationshipText } from '../persons/person-lines';
import { CitationForm, FactLine, FamilyLine, NameRow, citesOf, linkedFact, linkedName, namedPeople, nextKey } from './citation-form';
import { CitationPersons } from './citation-persons';

/** A fact or relationship the tree holds for the person, as one line that may be linked. */
type Linkable =
  | { id: string; words: string; fact: FactView }
  | { id: string; words: string; relationship: RelationshipView; rows: { child: number; parent: number } | null; other: string };

/**
 * What can be added to what the citation supports about a row's person. For someone in the tree it lists what the tree
 * already holds and the citation does not cite, each with Link, which adds it to the form for the page's save to cite. A
 * relationship needs its other person on the citation too, since its line in the form is about both their rows. Under
 * it, a new fact, parent or child can be started, which is all there is for a new person.
 */
@Component({
  selector: 'app-link-panel',
  imports: [NgIcon, HlmAlertImports, HlmButton, HlmCommandImports, HlmPopoverImports, HlmSkeletonImports],
  providers: [provideIcons({ lucidePlus })],
  host: { class: 'bg-muted/30 grid gap-2 rounded-md p-3 text-sm wrap-anywhere', 'data-link-panel': '' },
  template: `
    @if (row().link === 'person') {
      @let read = person();
      @switch (read.status) {
        @case ('loading') {
          <div class="grid gap-1.5" role="status">
            <hlm-skeleton class="h-4 w-48" />
            <hlm-skeleton class="h-4 w-36" />
            <span class="sr-only">Loading…</span>
          </div>
        }
        @case ('ready') {
          @let found = linkable(read.value);
          @if (found.length === 0) {
            <p class="text-muted-foreground">Everything in the tree for {{ name() }} is linked here</p>
          } @else {
            <h3 class="text-muted-foreground text-xs font-medium">Already in the tree for {{ name() }}</h3>
            <ul class="grid gap-1.5">
              @for (item of found; track item.id) {
                <li class="flex items-start gap-2" data-linkable>
                  <div class="min-w-0 flex-1">
                    <p>{{ item.words }}</p>
                    @if (!canLink(item)) {
                      <p class="text-muted-foreground text-xs">Add {{ otherName(item) }} to this citation to link it.</p>
                    }
                  </div>
                  @if (canLink(item)) {
                    <button hlmBtn variant="outline" size="xs" type="button" [attr.aria-label]="'Link ' + item.words" (click)="link(item)">Link</button>
                  }
                </li>
              }
            </ul>
          }
        }
        @default {
          <div hlmAlert variant="destructive">
            <p hlmAlertDescription>Could not load what the tree holds.</p>
            <div hlmAlertAction>
              <button hlmBtn variant="outline" size="xs" type="button" (click)="retry()">Try again</button>
            </div>
          </div>
        }
      }
    }
    <div>
      <hlm-popover align="start" sideOffset="4" [state]="choosing()" (stateChanged)="choosing.set($event)">
        <button hlmBtn hlmPopoverTrigger variant="ghost" size="xs" type="button" class="-ms-2" data-create-new>
          <ng-icon name="lucidePlus" aria-hidden="true" />
          Create a new one
        </button>
        <hlm-popover-content class="w-56 p-0" *hlmPopoverPortal="let ctx">
          <hlm-command>
            <hlm-command-input placeholder="Family or type of fact" />
            <hlm-command-list aria-label="Family and types of fact">
              <hlm-command-group>
                <hlm-command-group-label>Family</hlm-command-group-label>
                <button hlmCommandItem data-family value="Parent" (selected)="createRelative('parent')">Parent</button>
                <button hlmCommandItem data-family value="Child" (selected)="createRelative('child')">Child</button>
              </hlm-command-group>
              <hlm-command-separator />
              <hlm-command-group>
                @for (type of types; track type) {
                  <button hlmCommandItem data-fact-type [value]="label(type)" (selected)="create(type)">{{ label(type) }}</button>
                }
              </hlm-command-group>
              <div *hlmCommandEmptyState hlmCommandEmpty>Nothing by that name.</div>
            </hlm-command-list>
          </hlm-command>
        </hlm-popover-content>
      </hlm-popover>
    </div>
  `,
})
export class LinkPanel {
  private readonly persons = inject(CitationPersons);

  /** The name row the panel is under, which is linked to a person or makes a new one. */
  readonly row = input.required<NameRow>();
  readonly form = input.required<CitationForm>();
  readonly factLinked = output<FactLine>();
  readonly relationshipLinked = output<FamilyLine>();
  /** A new fact of this type was asked for. */
  readonly factCreated = output<string>();
  /** A new parent or child of the row's person was asked for. */
  readonly relativeCreated = output<'parent' | 'child'>();

  protected readonly label = label;
  protected readonly types = factTypes;
  /** Whether the list of fact types is open. */
  protected readonly choosing = signal<BrnDialogState>('closed');

  protected create(type: string): void {
    this.choosing.set('closed');
    this.factCreated.emit(type);
  }

  protected createRelative(relative: 'parent' | 'child'): void {
    this.choosing.set('closed');
    this.relativeCreated.emit(relative);
  }

  protected readonly name = computed(() => linkedName(this.row()));

  protected person() {
    return this.persons.read(this.row().personId!)();
  }

  protected retry(): void {
    this.persons.retry(this.row().personId!);
  }

  /** The person's facts and relationships the form does not hold yet, the unlinked ones counting as held. */
  protected linkable(person: PersonView): Linkable[] {
    const held = new Set(citesOf(this.form()).map((cite) => cite.targetId));
    return [
      ...person.facts.map((fact): Linkable => ({ id: fact.id, words: personFactText(person, fact), fact })),
      ...person.relationships.map((relationship): Linkable => ({
        id: relationship.id,
        words: relationshipText(person, relationship),
        relationship,
        rows: this.rowsOf(relationship),
        other: relatedName(relationship.otherPerson),
      })),
    ].filter((item) => !held.has(item.id));
  }

  /** The keys of the rows of the child and the parent, or null when no row is linked to the other person. */
  private rowsOf(relationship: RelationshipView): { child: number; parent: number } | null {
    const other = namedPeople(this.form().names).find(
      (row) => !row.removed && row.link === 'person' && row.personId === relationship.otherPerson.personId,
    );
    if (!other) {
      return null;
    }
    const own = this.row().key;
    return relationship.role === 'parent' ? { child: other.key, parent: own } : { child: own, parent: other.key };
  }

  protected canLink(item: Linkable): boolean {
    return 'fact' in item || item.rows !== null;
  }

  protected otherName(item: Linkable): string {
    return 'other' in item ? item.other : '';
  }

  protected link(item: Linkable): void {
    if ('fact' in item) {
      this.factLinked.emit(linkedFact(item.fact, nextKey(this.form().facts), this.row().key));
    } else if (item.rows !== null) {
      this.relationshipLinked.emit({
        key: nextKey(this.form().families),
        child: item.rows.child,
        parents: [item.rows.parent, -1],
        type: item.relationship.relationshipType,
        existingRelationshipId: item.relationship.id,
        status: item.relationship.status,
      });
    }
  }
}
