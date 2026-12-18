import { Component, computed, inject, input, output, signal } from '@angular/core';
import { NgTemplateOutlet } from '@angular/common';
import { RouterLink } from '@angular/router';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucidePlus } from '@ng-icons/lucide';
import { HlmBadge } from '@spartan-ng/helm/badge';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmDropdownMenuImports } from '@spartan-ng/helm/dropdown-menu';
import { coupleMarks } from '../core/couples';
import { kinWord, label } from '../core/labels';
import { CitationLinkView, CoupleView, NewRelative, PersonView, RelationshipView } from '../core/models';
import { SessionService } from '../core/session.service';
import { RowMenu } from '../edit/row-menu';
import { coupleFactTypes } from './couple-fact-dialog';
import { LinkChips } from './link-chips';
import { backingOf, distinctCitations, families, firstLinkPerCitation, Family, hasParent, lifeYears, relatedName, SiblingRow, siblingRows } from './person-lines';

/**
 * The person's family: parents, siblings, then each couple with the children they share. Every row gives the name and
 * life years, and under them the kin word and what else is known. A tie row has its Edit button and opens to the chips
 * of its citations and its notes; a couple row opens to the citations and notes of its facts.
 */
@Component({
  selector: 'app-family-rail',
  imports: [NgTemplateOutlet, RouterLink, NgIcon, HlmBadge, HlmButton, HlmDropdownMenuImports, LinkChips, RowMenu],
  providers: [provideIcons({ lucidePlus })],
  host: { class: 'block' },
  template: `
    <section class="family space-y-4">
      <header class="flex flex-wrap items-center justify-between gap-2">
        <h2 class="text-sm font-semibold">Family</h2>
        @if (session.canEdit()) {
          <button hlmBtn type="button" variant="ghost" size="xs" class="add-relative text-muted-foreground hover:text-foreground" [hlmDropdownMenuTrigger]="addMenu" align="end">
            <ng-icon name="lucidePlus" class="text-xs" aria-hidden="true" />
            <span>Add relative</span>
          </button>
        }
      </header>
      <div class="divide-y divide-border/70">
        @if (parents().length > 0) {
          <section class="py-3 first:pt-0 last:pb-0">
            <h3 class="mb-1 text-xs font-medium text-muted-foreground">Parents</h3>
            <div>
              @for (rel of parents(); track rel.id) {
                <ng-container *ngTemplateOutlet="tieRow; context: { $implicit: rel, kin: kinWord('parent', rel.otherPerson.sex) }" />
              }
            </div>
          </section>
        }
        @if (showSiblings()) {
          <section class="py-3 first:pt-0 last:pb-0">
            <h3 class="mb-1 text-xs font-medium text-muted-foreground">Siblings</h3>
            <div>
              @for (row of siblings(); track row.sibling.personId) {
                <article class="sibling-row py-1.5">
                  <div class="text-sm leading-snug">
                    <a class="font-medium no-underline hover:underline" [routerLink]="['/persons', row.sibling.personId]">{{ name(row.sibling) }}</a>
                    <ng-container *ngTemplateOutlet="years; context: { $implicit: row.sibling.life }" />
                  </div>
                  <div class="meta text-xs text-muted-foreground">
                    {{ siblingMeta(row) }}
                    @if (row.challenged) {
                      {{ ' ' }}<span hlmBadge variant="outline">{{ label('challenged') }}</span>
                    }
                  </div>
                </article>
              } @empty {
                <p class="py-1 text-xs text-muted-foreground">None recorded</p>
              }
            </div>
          </section>
        }
        @if (familyList().length > 0) {
          <section class="py-3 first:pt-0 last:pb-0">
            <h3 class="mb-1 text-xs font-medium text-muted-foreground">{{ familiesHeading() }}</h3>
            <div class="space-y-2">
              @if (plainChildren()) {
                @for (rel of familyList()[0].children; track rel.id) {
                  <ng-container *ngTemplateOutlet="tieRow; context: { $implicit: rel, kin: kinWord('child', rel.otherPerson.sex) }" />
                }
              } @else {
                @for (family of familyList(); track $index) {
                  <div class="family-unit py-1">
                    @switch (family.kind) {
                      @case ('couple') {
                        <ng-container *ngTemplateOutlet="spouseRow; context: { $implicit: family }" />
                      }
                      @case ('coParents') {
                        <ng-container *ngTemplateOutlet="coParentsRow; context: { $implicit: family }" />
                      }
                      @case ('unrecorded') {
                        <p class="unrecorded text-xs text-muted-foreground">Other parent not recorded</p>
                      }
                    }
                    @if (family.children.length > 0) {
                      <div class="children mt-1 ml-1 border-l-2 border-border pl-3">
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
          <p class="text-xs text-muted-foreground">none yet</p>
        }
      </div>
    </section>

    <ng-template #tieRow let-rel let-kin="kin">
      <article class="relationship-row py-1.5" [id]="'relationship-' + rel.id">
        <div class="flex items-start gap-2">
          <div class="min-w-0 flex-1">
            <div class="text-sm leading-snug">
              <a class="font-medium no-underline hover:underline" [routerLink]="['/persons', rel.otherPerson.personId]">@if (rel.status === 'disproven') {<s>{{ name(rel.otherPerson) }}</s>} @else {{{ name(rel.otherPerson) }}}</a>
              <ng-container *ngTemplateOutlet="years; context: { $implicit: rel.otherPerson.life }" />
            </div>
            <div class="meta text-xs text-muted-foreground">
              {{ tieMeta(rel, kin) }}
              @if (evidenceOf(rel.citations, rel.untrusted.notes); as evidence) {
                {{ ' · ' }}<ng-container *ngTemplateOutlet="toggle; context: { key: rel.id, text: evidence }" />
              }
              @if (rel.unsourced) {
                {{ ' · ' }}<span class="uncited">no citation</span>
              }
              @if (rel.status === 'challenged') {
                {{ ' ' }}<span hlmBadge variant="outline">{{ label(rel.status) }}</span>
              }
            </div>
          </div>
          @if (session.canEdit()) {
            <button hlmBtn type="button" variant="ghost" size="xs" class="row-action text-muted-foreground hover:text-foreground" [attr.aria-label]="'Edit relationship with ' + name(rel.otherPerson)" (click)="edit.emit(rel)">Edit</button>
          }
        </div>
        @if (isOpen(rel.id)) {
          <ng-container *ngTemplateOutlet="panel; context: { links: rel.citations, notes: rel.untrusted.notes }" />
        }
      </article>
    </ng-template>

    <ng-template #spouseRow let-family>
      <article class="spouse-row py-1">
        <div class="flex items-start gap-2">
          <div class="min-w-0 flex-1">
            <div class="text-sm leading-snug">
              <a class="font-medium no-underline hover:underline" [routerLink]="['/persons', family.couple.person.personId]">{{ name(family.couple.person) }}</a>
              <ng-container *ngTemplateOutlet="years; context: { $implicit: family.couple.person.life }" />
            </div>
            <div class="meta text-xs text-muted-foreground">
              {{ spouseMeta(family.couple) }}
              @if (coupleEvidence(family.couple); as evidence) {
                @if (evidenceOf(evidence.links, evidence.notes); as text) {
                  {{ ' · ' }}<ng-container *ngTemplateOutlet="toggle; context: { key: coupleKey(family.couple), text: text }" />
                }
              }
            </div>
          </div>
          @if (session.canEdit()) {
            <app-row-menu [label]="'Actions for ' + name(family.couple.person)" [menu]="coupleMenu" [data]="{ $implicit: family.couple }" />
          }
        </div>
        @if (isOpen(coupleKey(family.couple))) {
          <ng-container *ngTemplateOutlet="panel; context: { links: coupleEvidence(family.couple).links, notes: coupleEvidence(family.couple).notes }" />
        }
      </article>
    </ng-template>

    <ng-template #coParentsRow let-family>
      <div class="co-parents py-1 text-sm">
        <span class="text-muted-foreground">With </span>
        @for (coParent of family.coParents; track coParent.personId; let first = $first) {
          {{ first ? '' : ' and ' }}<a class="font-medium no-underline hover:underline" [routerLink]="['/persons', coParent.personId]">{{ name(coParent) }}</a>
        }
        @if (family.coParents.length === 1) {
          <ng-container *ngTemplateOutlet="years; context: { $implicit: family.coParents[0].life }" />
        }
        @if (family.noMarriage) {
          <div class="meta text-xs text-muted-foreground">No marriage recorded</div>
        }
      </div>
    </ng-template>

    <ng-template #years let-life>
      @if (lifeYears(life); as text) {
        {{ ' ' }}<span class="years text-xs tabular-nums text-muted-foreground">{{ text }}</span>
      }
    </ng-template>

    <ng-template #toggle let-key="key" let-text="text">
      <button type="button" class="evidence-toggle text-xs text-muted-foreground hover:text-foreground hover:underline" [attr.aria-expanded]="isOpen(key)" (click)="flip(key)">{{ text }}</button>
    </ng-template>

    <ng-template #panel let-links="links" let-notes="notes">
      <div class="evidence mt-1.5 text-xs">
        @if (links.length > 0) {
          <app-link-chips [links]="links" [backing]="backing()" />
        }
        @if (notes) {
          <p class="notes mt-1 whitespace-pre-line text-muted-foreground">{{ notes }}</p>
        }
      </div>
    </ng-template>

    <ng-template #coupleMenu let-couple>
      <hlm-dropdown-menu class="min-w-40">
        @for (type of coupleFactTypes; track type) {
          <button hlmDropdownMenuItem type="button" (triggered)="addCoupleFact.emit({ couple, type })">{{ label(type) }}</button>
        }
      </hlm-dropdown-menu>
    </ng-template>

    <ng-template #addMenu>
      <hlm-dropdown-menu class="min-w-40">
        <button hlmDropdownMenuItem type="button" (triggered)="add.emit('parent')">Add parent</button>
        <button hlmDropdownMenuItem type="button" (triggered)="add.emit('spouse')">Add spouse or partner</button>
        <button hlmDropdownMenuItem type="button" (triggered)="add.emit('child')">Add child</button>
      </hlm-dropdown-menu>
    </ng-template>
  `,
})
export class FamilyRail {
  protected readonly session = inject(SessionService);
  readonly person = input.required<PersonView>();
  protected readonly backing = computed(() => backingOf(this.person()));
  /** A relationship's Edit button was pressed. */
  readonly edit = output<RelationshipView>();
  /** A kind of relative was chosen from Add relative. */
  readonly add = output<NewRelative['relation']>();
  /** A fact type was chosen from a couple line's menu. */
  readonly addCoupleFact = output<{ couple: CoupleView; type: string }>();
  protected readonly coupleFactTypes = coupleFactTypes;

  /** The ties whose evidence is open, by relationship, or by couple. */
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
    const spouses = list.some((f) => f.kind === 'couple' && f.couple.relation === 'spouse');
    const partners = list.some((f) => f.kind === 'couple' && f.couple.relation === 'partner');
    const children = list.some((f) => f.children.length > 0);
    const couples = spouses && partners ? 'Spouses and partners' : spouses ? 'Spouses' : partners ? 'Partners' : null;
    return couples ? (children ? `${couples} and children` : couples) : 'Children';
  });

  protected readonly kinWord = kinWord;
  protected readonly label = label;
  protected readonly lifeYears = lifeYears;
  protected readonly name = relatedName;

  /** A tie's second line before its evidence: the kin word, the type when not birth, and whether it is disproven. */
  protected tieMeta(rel: RelationshipView, kin: string): string {
    return joinMeta([kin, rel.relationshipType !== 'birth' ? label(rel.relationshipType) : null, rel.status === 'disproven' ? 'disproven' : null]);
  }

  /** A couple's second line before its evidence: the kin word, then how the couple began and ended. */
  protected spouseMeta(couple: CoupleView): string {
    return joinMeta([kinWord(couple.relation, couple.person.sex), ...coupleMarks(couple.marks, 'full')]);
  }

  /** What opens a couple's evidence: its facts' citations once each, and their notes apart by a blank line. */
  protected coupleEvidence(couple: CoupleView): { links: CitationLinkView[]; notes: string | null } {
    const facts = this.person().facts.filter((f) => couple.factIds.includes(f.id));
    const notes = facts.map((f) => f.untrusted.notes).filter((n): n is string => !!n);
    return { links: firstLinkPerCitation(facts.flatMap((f) => f.citations)), notes: notes.length > 0 ? notes.join('\n\n') : null };
  }

  protected coupleKey(couple: CoupleView): string {
    return `couple-${couple.factIds.join('-')}-${couple.person.personId}`;
  }

  /** A sibling's second line: the kin word, the parents shared when not all, and the ties' types. */
  protected siblingMeta(row: SiblingRow): string {
    return joinMeta([kinWord('sibling', row.sibling.sex), row.through ? `through ${row.through}` : null, ...row.types]);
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
