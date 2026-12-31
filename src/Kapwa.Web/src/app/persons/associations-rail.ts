import { Component, computed, inject, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucidePlus } from '@ng-icons/lucide';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmCollapsibleImports } from '@spartan-ng/helm/collapsible';
import { HlmDropdownMenuImports } from '@spartan-ng/helm/dropdown-menu';
import { HlmSeparator } from '@spartan-ng/helm/separator';
import { associationPhrase, joinedList, label, rolePluralLabel } from '../core/labels';
import { AssociationView, PersonView } from '../core/models';
import { SessionService } from '../core/session.service';
import { RowMenu } from '../edit/row-menu';
import { EvidencePanel, EvidenceToggle, evidenceLabel } from './evidence';
import { backingOf, relatedName, yearOf } from './person-lines';

/**
 * The person's ties to people outside the family. Lines drawn from the roles on citation names say what role they held
 * and at which event, or who held which role at the event they are about, and link to their citation. Association
 * records read from the person's side ("Employer of …", "Employed by …") and open to their citations and notes; an
 * editor adds them here and edits or deletes each from its menu. Shown when there is a line or the user can edit.
 */
@Component({
  selector: 'app-associations-rail',
  imports: [RouterLink, NgIcon, HlmButton, HlmCollapsibleImports, HlmDropdownMenuImports, HlmSeparator, EvidencePanel, EvidenceToggle, RowMenu],
  providers: [provideIcons({ lucidePlus })],
  host: { class: 'block' },
  template: `
    @if (shown()) {
      <hlm-separator class="my-5" />
      <section class="associations space-y-3">
        <header class="flex items-center justify-between gap-2">
          <h2 class="text-sm font-semibold">Associations</h2>
          @if (session.canEdit()) {
            <button hlmBtn type="button" variant="ghost" size="xs" (click)="add.emit()">
              <ng-icon name="lucidePlus" data-icon="inline-start" aria-hidden="true" />
              <span>Add association</span>
            </button>
          }
        </header>
        @if (person().associations.length > 0) {
          <ul class="divide-y divide-border/70">
            @for (line of person().associations; track lineKey(line)) {
              @if (line.kind === 'association' && line.otherPerson) {
                @let evidence = evidenceOf(line);
                <li hlmCollapsible class="association association-record py-1.5 first:pt-0 last:pb-0">
                  <div class="flex items-start gap-2">
                    <div class="min-w-0 flex-1">
                      <div class="association-text text-sm leading-snug">
                        {{ phrase(line) }}
                        <a class="font-medium no-underline hover:underline" [routerLink]="['/persons', line.otherPerson.personId]">{{ name(line.otherPerson) }}</a>
                      </div>
                      @if (evidence) {
                        <div class="meta text-xs text-muted-foreground">
                          <app-evidence-toggle [text]="evidence" />
                        </div>
                      }
                    </div>
                    @if (session.canEdit()) {
                      <app-row-menu [label]="'Actions for ' + phrase(line) + ' ' + name(line.otherPerson)" [menu]="recordMenu" [data]="{ $implicit: line }" />
                    }
                  </div>
                  @if (evidence) {
                    <app-evidence-panel [links]="line.citations" [notes]="line.untrusted.notes" [backing]="backing()" />
                  }
                </li>
              } @else {
                <li class="association py-1.5 text-sm leading-snug first:pt-0 last:pb-0">
                  @if (line.side === 'held') {
                    <a class="no-underline hover:underline" [routerLink]="['/citations', line.citationId]">{{ heldText(line) }}</a>
                  } @else {
                    <a class="no-underline hover:underline" [routerLink]="['/citations', line.citationId]">{{ pluralRole(line) }}:</a>
                    @for (name of line.names; track name.citationNameId; let last = $last) {
                      {{ ' ' }}
                      @if (name.person; as linked) {
                        <a class="font-medium no-underline hover:underline" [routerLink]="['/persons', linked.personId]">{{ nameOf(name) }}</a>
                      } @else {
                        <span>{{ nameOf(name) }}</span>
                      }@if (!last) {,}
                    }
                  }
                </li>
              }
            }
          </ul>
        } @else {
          <p class="text-xs text-muted-foreground">None recorded</p>
        }
      </section>
    }

    <ng-template #recordMenu let-line>
      <hlm-dropdown-menu class="min-w-40">
        <button hlmDropdownMenuItem type="button" (triggered)="edit.emit(line)">Edit association</button>
        <button hlmDropdownMenuItem type="button" variant="destructive" (triggered)="remove.emit(line)">Delete association</button>
      </hlm-dropdown-menu>
    </ng-template>
  `,
})
export class AssociationsRail {
  protected readonly session = inject(SessionService);
  readonly person = input.required<PersonView>();
  /** Add association was pressed. */
  readonly add = output<void>();
  /** Edit association was chosen from an association record's menu. */
  readonly edit = output<AssociationView>();
  /** Delete association was chosen from an association record's menu. */
  readonly remove = output<AssociationView>();

  protected readonly shown = computed(() => this.person().associations.length > 0 || this.session.canEdit());
  protected readonly backing = computed(() => backingOf(this.person()));
  protected readonly name = relatedName;

  /** Stable identity for an association or citation-role line so collapsible state stays with its row. */
  protected lineKey(line: AssociationView): string {
    if (line.associationId) {
      return `assoc:${line.associationId}`;
    }
    const names = line.names.map((n) => n.citationNameId).join(',');
    return `role:${line.side}:${line.citationId ?? ''}:${line.citationNameId ?? ''}:${line.role}:${names}`;
  }

  /** What an association record says before the other person's name, from this person's side. */
  protected phrase(line: AssociationView): string {
    return associationPhrase(line.role, line.side);
  }

  /** What an association record's evidence toggle says, or null when it has no citations and no notes. */
  protected evidenceOf(line: AssociationView): string | null {
    return evidenceLabel(line.citations, line.untrusted.notes);
  }

  protected pluralRole(line: AssociationView): string {
    return rolePluralLabel(line.role);
  }

  protected nameOf(name: AssociationView['names'][number]): string {
    return relatedName(name.person ?? name);
  }

  /** "Godparent at the baptism of Juan Cruz, 1914", or "Godparent in Libro 1, 1914" with no event. */
  protected heldText(line: AssociationView): string {
    const year = line.date ? `, ${yearOf(line.date)}` : '';
    if (line.eventType && line.about.length > 0) {
      return `${label(line.role)} at the ${label(line.eventType).toLowerCase()} of ${joinedList(line.about.map(relatedName))}${year}`;
    }
    return `${label(line.role)} in ${line.untrusted.sourceTitle ?? 'a citation'}${year}`;
  }
}
