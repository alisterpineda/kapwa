import { Component, computed, input, output, signal } from '@angular/core';
import { NgTemplateOutlet } from '@angular/common';
import { RouterLink } from '@angular/router';
import { HlmBadge } from '@spartan-ng/helm/badge';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmCardImports } from '@spartan-ng/helm/card';
import { HlmDropdownMenuImports } from '@spartan-ng/helm/dropdown-menu';
import { formatDate } from '../core/dates';
import { kinWord, label } from '../core/labels';
import { CitationLinkView, NewRelative, PersonView, RelationshipView } from '../core/models';
import { RecordRef } from '../core/record-ref';
import { QuotedLinks } from './quoted-links';
import { childGroups, conclusionsCiting, ChildGroup, distinctCitations, hasParent, lifeYears, relatedName, siblingRows, spouses } from './person-lines';

/**
 * The person's family: parents, siblings, spouses and children, each with their life years. A tie row has its Edit
 * button and opens to the quotes of its citations and its notes; a spouse row opens to the marriage's.
 */
@Component({
  selector: 'app-family-rail',
  imports: [NgTemplateOutlet, RouterLink, HlmBadge, HlmButton, HlmCardImports, HlmDropdownMenuImports, RecordRef, QuotedLinks],
  host: { class: 'block' },
  template: `
    <section hlmCard class="family mb-4">
      <header hlmCardHeader class="flex flex-wrap items-center justify-between gap-2">
        <h2 hlmCardTitle class="text-xl">Family</h2>
        <button hlmBtn type="button" variant="outline" size="sm" class="add-relative" [hlmDropdownMenuTrigger]="addMenu" align="end">Add relative</button>
      </header>
      <div hlmCardContent>
        @if (parents().length > 0) {
          <section class="mb-2">
            <h3 class="text-sm font-medium text-muted-foreground">Parents</h3>
            @for (rel of parents(); track rel.id) {
              <ng-container *ngTemplateOutlet="tieRow; context: { $implicit: rel, kin: kinWord('parent', rel.otherPerson.sex) }" />
            }
          </section>
        }
        @if (showSiblings()) {
          <section class="mb-2">
            <h3 class="text-sm font-medium text-muted-foreground">Siblings</h3>
            @for (row of siblings(); track row.sibling.personId) {
              <article class="sibling-row border-t border-border py-1.5">
                {{ kinWord('sibling', row.sibling.sex) }}:
                <a [routerLink]="['/persons', row.sibling.personId]">{{ name(row.sibling) }}</a>
                @if (years(row.sibling.life); as text) {
                  {{ ' ' }}<span class="years text-muted-foreground">{{ text }}</span>
                }
                @if (row.through; as through) {
                  {{ ' through ' + through }}
                }
                @if (row.types.length > 0) {
                  {{ ' (' + row.types.join(', ') + ')' }}
                }
                @if (row.challenged) {
                  {{ ' ' }}<span hlmBadge variant="outline">{{ label('challenged') }}</span>
                }
              </article>
            } @empty {
              <p class="border-t border-border py-1.5 text-muted-foreground">None recorded</p>
            }
          </section>
        }
        @if (marriages().length > 0) {
          <section class="mb-2">
            <h3 class="text-sm font-medium text-muted-foreground">Spouses</h3>
            @for (row of marriages(); track $index) {
              <article class="spouse-row border-t border-border py-1.5">
                {{ kinWord('spouse', row.spouse.sex) }}:
                <a [routerLink]="['/persons', row.spouse.personId]">{{ row.spouse.untrusted.nameAsWritten ?? row.spouse.personId }}</a>
                @if (row.marriage.date; as date) {
                  {{ ' · m. ' + formatDate(date.normalized) }}
                }
                @if (years(row.spouse.life); as text) {
                  {{ ' ' }}<span class="years text-muted-foreground">{{ text }}</span>
                }
                @if (evidenceOf(row.marriage.citations, row.marriage.untrusted.notes); as evidence) {
                  {{ ' ' }}
                  <ng-container *ngTemplateOutlet="toggle; context: { key: 'fact-' + row.marriage.id + '-' + row.spouse.personId, text: evidence }" />
                  @if (isOpen('fact-' + row.marriage.id + '-' + row.spouse.personId)) {
                    <ng-container *ngTemplateOutlet="panel; context: { links: row.marriage.citations, notes: row.marriage.untrusted.notes }" />
                  }
                }
              </article>
            }
          </section>
        }
        @if (children().length > 0) {
          <section class="mb-2">
            <h3 class="text-sm font-medium text-muted-foreground">Children</h3>
            @for (group of childLines(); track $index) {
              @if (group.heading === 'with') {
                <p class="with border-t border-border pt-1.5 text-sm font-medium">
                  @for (coParent of group.coParents; track coParent.personId; let first = $first) {
                    {{ first ? 'With ' : ' and ' }}<a [routerLink]="['/persons', coParent.personId]">{{ name(coParent) }}</a>
                  }
                  @if (group.noMarriage) {
                    {{ ' · no marriage recorded' }}
                  }
                </p>
              } @else if (group.heading === 'unrecorded') {
                <p class="with border-t border-border pt-1.5 text-sm font-medium">Other parent not recorded</p>
              }
              @for (rel of group.rows; track rel.id) {
                <ng-container *ngTemplateOutlet="tieRow; context: { $implicit: rel, kin: kinWord('child', rel.otherPerson.sex) }" />
              }
            }
          </section>
        }
        @if (parents().length === 0 && children().length === 0 && marriages().length === 0) {
          <p class="text-muted-foreground">none yet</p>
        }
      </div>
    </section>

    <ng-template #tieRow let-rel let-kin="kin">
      <article class="relationship-row border-t border-border py-1.5" [id]="'relationship-' + rel.id">
        <div class="flex items-start gap-2">
          <div class="min-w-0 flex-1">
            {{ kin }}:
            <a [routerLink]="['/persons', rel.otherPerson.personId]">@if (rel.status === 'disproven') {<s>{{ name(rel.otherPerson) }}</s>} @else {{{ name(rel.otherPerson) }}}</a>
            @if (years(rel.otherPerson.life); as text) {
              {{ ' ' }}<span class="years text-muted-foreground">{{ text }}</span>
            }
            @if (rel.relationshipType !== 'birth') {
              {{ ' (' + label(rel.relationshipType) + ')' }}
            }
            @if (rel.status === 'disproven') {
              {{ ' disproven' }}
            } @else if (rel.status === 'challenged') {
              {{ ' ' }}<span hlmBadge variant="outline">{{ label(rel.status) }}</span>
            }
            @if (rel.unsourced) {
              {{ ' ' }}<span hlmBadge variant="destructive">unsourced</span>
            }
            @if (evidenceOf(rel.citations, rel.untrusted.notes); as evidence) {
              {{ ' ' }}
              <ng-container *ngTemplateOutlet="toggle; context: { key: rel.id, text: evidence }" />
            }
            <app-record-ref class="block" recordType="relationship" [recordId]="rel.id" />
          </div>
          <button hlmBtn type="button" variant="ghost" size="sm" class="row-action" [attr.aria-label]="'Edit relationship with ' + name(rel.otherPerson)" (click)="edit.emit(rel)">Edit</button>
        </div>
        @if (isOpen(rel.id)) {
          <ng-container *ngTemplateOutlet="panel; context: { links: rel.citations, notes: rel.untrusted.notes }" />
        }
      </article>
    </ng-template>

    <ng-template #toggle let-key="key" let-text="text">
      <button type="button" class="evidence-toggle text-sm text-muted-foreground hover:underline" [attr.aria-expanded]="isOpen(key)" (click)="flip(key)">{{ text }}</button>
    </ng-template>

    <ng-template #panel let-links="links" let-notes="notes">
      <div class="evidence mt-1 text-sm">
        @if (links.length > 0) {
          <app-quoted-links [links]="links" [backing]="backing()" />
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
  protected readonly children = computed(() => this.person().relationships.filter((r) => r.role === 'parent'));
  protected readonly childLines = computed((): ChildGroup[] => childGroups(this.person(), this.children()));
  protected readonly showSiblings = computed(() => hasParent(this.person()));
  protected readonly siblings = computed(() => siblingRows(this.person()));
  protected readonly marriages = computed(() => spouses(this.person()));

  protected readonly kinWord = kinWord;
  protected readonly label = label;
  protected readonly formatDate = formatDate;
  protected readonly years = lifeYears;
  protected readonly name = relatedName;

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
