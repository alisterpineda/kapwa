import { Component, computed, input, output, signal } from '@angular/core';
import { NgTemplateOutlet } from '@angular/common';
import { RouterLink } from '@angular/router';
import { HlmBadge } from '@spartan-ng/helm/badge';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmCardImports } from '@spartan-ng/helm/card';
import { HlmDropdownMenuImports } from '@spartan-ng/helm/dropdown-menu';
import { formatDate } from '../core/dates';
import { kinWord, label } from '../core/labels';
import { CitationLinkView, FactView, NewRelative, PersonView, RelatedPersonView, RelationshipView } from '../core/models';
import { RecordRef } from '../core/record-ref';
import { LinkChips } from './link-chips';
import { conclusionsCiting, distinctCitations, families, Family, hasParent, lifeYears, relatedName, SiblingRow, siblingRows } from './person-lines';

/**
 * The person's family: parents, siblings, then each spouse with the children they share. Every row gives the name and
 * life years, and under them the kin word and what else is known. A tie row has its Edit button and opens to the chips
 * of its citations and its notes; a spouse row opens to the marriage's.
 */
@Component({
  selector: 'app-family-rail',
  imports: [NgTemplateOutlet, RouterLink, HlmBadge, HlmButton, HlmCardImports, HlmDropdownMenuImports, RecordRef, LinkChips],
  host: { class: 'block' },
  template: `
    <section hlmCard size="sm" class="family mb-4">
      <header hlmCardHeader class="flex flex-wrap items-center justify-between gap-2">
        <h2 hlmCardTitle class="group-data-[size=sm]/card:text-base">Family</h2>
        <button hlmBtn type="button" variant="outline" size="sm" class="add-relative" [hlmDropdownMenuTrigger]="addMenu" align="end">Add relative</button>
      </header>
      <div hlmCardContent class="space-y-4">
        @if (parents().length > 0) {
          <section>
            <h3 class="text-sm font-medium text-muted-foreground">Parents</h3>
            <div>
              @for (rel of parents(); track rel.id) {
                <ng-container *ngTemplateOutlet="tieRow; context: { $implicit: rel, kin: kinWord('parent', rel.otherPerson.sex) }" />
              }
            </div>
          </section>
        }
        @if (showSiblings()) {
          <section>
            <h3 class="text-sm font-medium text-muted-foreground">Siblings</h3>
            <div>
              @for (row of siblings(); track row.sibling.personId) {
                <article class="sibling-row py-1">
                  <a class="no-underline hover:underline" [routerLink]="['/persons', row.sibling.personId]">{{ name(row.sibling) }}</a>
                  <ng-container *ngTemplateOutlet="years; context: { $implicit: row.sibling.life }" />
                  <div class="meta text-sm text-muted-foreground">
                    {{ siblingMeta(row) }}
                    @if (row.challenged) {
                      {{ ' ' }}<span hlmBadge variant="outline">{{ label('challenged') }}</span>
                    }
                  </div>
                </article>
              } @empty {
                <p class="py-1 text-muted-foreground">None recorded</p>
              }
            </div>
          </section>
        }
        @if (familyList().length > 0) {
          <section>
            <h3 class="text-sm font-medium text-muted-foreground">{{ familiesHeading() }}</h3>
            <div class="space-y-2">
              @if (plainChildren()) {
                @for (rel of familyList()[0].children; track rel.id) {
                  <ng-container *ngTemplateOutlet="tieRow; context: { $implicit: rel, kin: kinWord('child', rel.otherPerson.sex) }" />
                }
              } @else {
                @for (family of familyList(); track $index) {
                  <div class="family-unit py-1">
                    @switch (family.kind) {
                      @case ('marriage') {
                        <ng-container *ngTemplateOutlet="spouseRow; context: { $implicit: family }" />
                      }
                      @case ('coParents') {
                        <ng-container *ngTemplateOutlet="coParentsRow; context: { $implicit: family }" />
                      }
                      @case ('unrecorded') {
                        <p class="unrecorded text-sm text-muted-foreground">Other parent not recorded</p>
                      }
                    }
                    @if (family.children.length > 0) {
                      <div class="children mt-1 border-l-2 border-border pl-3">
                        @for (rel of family.children; track rel.id) {
                          <ng-container *ngTemplateOutlet="tieRow; context: { $implicit: rel, kin: kinWord('child', rel.otherPerson.sex) }" />
                        }
                      </div>
                    }
                  </div>
                }
              }
            </div>
          </section>
        }
        @if (parents().length === 0 && familyList().length === 0) {
          <p class="text-muted-foreground">none yet</p>
        }
      </div>
    </section>

    <ng-template #tieRow let-rel let-kin="kin">
      <article class="relationship-row py-1" [id]="'relationship-' + rel.id">
        <div class="flex items-start gap-2">
          <div class="min-w-0 flex-1">
            <a class="no-underline hover:underline" [routerLink]="['/persons', rel.otherPerson.personId]">@if (rel.status === 'disproven') {<s>{{ name(rel.otherPerson) }}</s>} @else {{{ name(rel.otherPerson) }}}</a>
            <ng-container *ngTemplateOutlet="years; context: { $implicit: rel.otherPerson.life }" />
            <div class="meta text-sm text-muted-foreground">
              {{ tieMeta(rel, kin) }}
              @if (evidenceOf(rel.citations, rel.untrusted.notes); as evidence) {
                {{ ' · ' }}<ng-container *ngTemplateOutlet="toggle; context: { key: rel.id, text: evidence }" />
              }
              @if (rel.status === 'challenged') {
                {{ ' ' }}<span hlmBadge variant="outline">{{ label(rel.status) }}</span>
              }
              @if (rel.unsourced) {
                {{ ' ' }}<span hlmBadge variant="outline">No citation</span>
              }
            </div>
            <app-record-ref class="block" recordType="relationship" [recordId]="rel.id" />
          </div>
          <button hlmBtn type="button" variant="ghost" size="sm" class="row-action" [attr.aria-label]="'Edit relationship with ' + name(rel.otherPerson)" (click)="edit.emit(rel)">Edit</button>
        </div>
        @if (isOpen(rel.id)) {
          <ng-container *ngTemplateOutlet="panel; context: { links: rel.citations, notes: rel.untrusted.notes }" />
        }
      </article>
    </ng-template>

    <ng-template #spouseRow let-family>
      <article class="spouse-row">
        <a class="no-underline hover:underline" [routerLink]="['/persons', family.spouse.personId]">{{ name(family.spouse) }}</a>
        <ng-container *ngTemplateOutlet="years; context: { $implicit: family.spouse.life }" />
        <div class="meta text-sm text-muted-foreground">
          {{ spouseMeta(family.marriage, family.spouse.sex) }}
          @if (evidenceOf(family.marriage.citations, family.marriage.untrusted.notes); as evidence) {
            {{ ' · ' }}<ng-container *ngTemplateOutlet="toggle; context: { key: 'fact-' + family.marriage.id + '-' + family.spouse.personId, text: evidence }" />
          }
        </div>
        @if (isOpen('fact-' + family.marriage.id + '-' + family.spouse.personId)) {
          <ng-container *ngTemplateOutlet="panel; context: { links: family.marriage.citations, notes: family.marriage.untrusted.notes }" />
        }
      </article>
    </ng-template>

    <ng-template #coParentsRow let-family>
      <div class="co-parents">
        @for (coParent of family.coParents; track coParent.personId; let first = $first) {
          {{ first ? '' : ' and ' }}<a class="no-underline hover:underline" [routerLink]="['/persons', coParent.personId]">{{ name(coParent) }}</a>
        }
        @if (family.coParents.length === 1) {
          <ng-container *ngTemplateOutlet="years; context: { $implicit: family.coParents[0].life }" />
        }
        <div class="meta text-sm text-muted-foreground">{{ coParentsMeta(family.coParents, family.noMarriage) }}</div>
      </div>
    </ng-template>

    <ng-template #years let-life>
      @if (lifeYears(life); as text) {
        {{ ' ' }}<span class="years text-muted-foreground">{{ text }}</span>
      }
    </ng-template>

    <ng-template #toggle let-key="key" let-text="text">
      <button type="button" class="evidence-toggle text-sm text-muted-foreground hover:underline" [attr.aria-expanded]="isOpen(key)" (click)="flip(key)">{{ text }}</button>
    </ng-template>

    <ng-template #panel let-links="links" let-notes="notes">
      <div class="evidence mt-1 text-sm">
        @if (links.length > 0) {
          <app-link-chips [links]="links" [backing]="backing()" />
        }
        @if (notes) {
          <p class="notes whitespace-pre-line text-muted-foreground">{{ notes }}</p>
        }
      </div>
    </ng-template>

    <ng-template #addMenu>
      <hlm-dropdown-menu class="min-w-40">
        <button hlmDropdownMenuItem type="button" (triggered)="add.emit('parent')">Add parent</button>
        <button hlmDropdownMenuItem type="button" (triggered)="add.emit('spouse')">Add spouse</button>
        <button hlmDropdownMenuItem type="button" (triggered)="add.emit('child')">Add child</button>
      </hlm-dropdown-menu>
    </ng-template>
  `,
})
export class FamilyRail {
  readonly person = input.required<PersonView>();
  protected readonly backing = computed(() => conclusionsCiting(this.person()));
  /** A relationship's Edit button was pressed. */
  readonly edit = output<RelationshipView>();
  /** A kind of relative was chosen from Add relative. */
  readonly add = output<NewRelative['relation']>();

  /** The ties whose evidence is open, by relationship, or by marriage and spouse. */
  private readonly open = signal<ReadonlySet<string>>(new Set());

  protected readonly parents = computed(() => this.person().relationships.filter((r) => r.role === 'child'));
  protected readonly showSiblings = computed(() => hasParent(this.person()));
  protected readonly siblings = computed(() => siblingRows(this.person()));
  protected readonly familyList = computed((): Family[] =>
    families(
      this.person(),
      this.person().relationships.filter((r) => r.role === 'parent'),
    ),
  );
  /** True when the only family is children with no other parent recorded: they are listed as plain rows. */
  protected readonly plainChildren = computed(() => this.familyList().length === 1 && this.familyList()[0].kind === 'unrecorded');
  protected readonly familiesHeading = computed(() => {
    const list = this.familyList();
    const married = list.some((f) => f.kind === 'marriage');
    const children = list.some((f) => f.children.length > 0);
    return married && children ? 'Spouses and children' : married ? 'Spouses' : 'Children';
  });

  protected readonly kinWord = kinWord;
  protected readonly label = label;
  protected readonly lifeYears = lifeYears;
  protected readonly name = relatedName;

  /** A tie's second line before its evidence: the kin word, the type when not birth, and whether it is disproven. */
  protected tieMeta(rel: RelationshipView, kin: string): string {
    return joinMeta([kin, rel.relationshipType !== 'birth' ? label(rel.relationshipType) : null, rel.status === 'disproven' ? 'disproven' : null]);
  }

  /** A spouse's second line before its evidence: the kin word and the marriage's date. */
  protected spouseMeta(marriage: FactView, sex: string | null): string {
    return joinMeta([kinWord('spouse', sex), marriage.date ? `m. ${formatDate(marriage.date.normalized)}` : null]);
  }

  /** A sibling's second line: the kin word, the parents shared when not all, and the ties' types. */
  protected siblingMeta(row: SiblingRow): string {
    return joinMeta([kinWord('sibling', row.sibling.sex), row.through ? `through ${row.through}` : null, ...row.types]);
  }

  /** The second line of other parents the person has children with. */
  protected coParentsMeta(coParents: RelatedPersonView[], noMarriage: boolean): string {
    return joinMeta([coParents.length === 1 ? 'Other parent' : 'Other parents', noMarriage ? 'no marriage recorded' : null]);
  }

  /** What the evidence toggle says, or null when there are no citations and no notes to open. */
  protected evidenceOf(links: CitationLinkView[], notes: string | null): string | null {
    const count = distinctCitations(links);
    if (count > 0) {
      return `${count} ${count === 1 ? 'citation' : 'citations'}`;
    }
    return notes ? 'Notes' : null;
  }

  protected isOpen(key: string): boolean {
    return this.open().has(key);
  }

  protected flip(key: string): void {
    this.open.update((keys) => {
      const next = new Set(keys);
      if (!next.delete(key)) {
        next.add(key);
      }
      return next;
    });
  }
}

/** The parts of a row's second line that are known, joined by middle dots. */
function joinMeta(parts: (string | null)[]): string {
  return parts.filter((p): p is string => p !== null && p !== '').join(' · ');
}
