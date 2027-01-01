import { Component, computed, inject, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucidePlus } from '@ng-icons/lucide';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmCollapsibleImports } from '@spartan-ng/helm/collapsible';
import { HlmDropdownMenuImports } from '@spartan-ng/helm/dropdown-menu';
import { HlmSeparator } from '@spartan-ng/helm/separator';
import { PersonView, PossibleMatchView } from '../core/models';
import { SessionService } from '../core/session.service';
import { RowMenu } from '../edit/row-menu';
import { EvidencePanel, EvidenceToggle, evidenceLabel } from './evidence';
import { joinKnown, lifeYears, relatedName } from './person-lines';
import { TiedName } from './tied-name';

/**
 * Whom the person may be the same as. Each row gives the other person's name, struck through once the match is disproven,
 * then their life years and whether the match is disproven or not followed in the Tree, and opens to its notes. An editor
 * adds one here, and edits, merges or deletes each from its menu. Shown when there is a match or the user can edit.
 */
@Component({
  selector: 'app-possible-matches-rail',
  imports: [RouterLink, NgIcon, HlmButton, HlmCollapsibleImports, HlmDropdownMenuImports, HlmSeparator, EvidencePanel, EvidenceToggle, RowMenu, TiedName],
  providers: [provideIcons({ lucidePlus })],
  host: { class: 'block' },
  template: `
    @if (shown()) {
      <hlm-separator class="my-5" />
      <section class="possible-matches space-y-3">
        <header class="flex items-center justify-between gap-2">
          <h2 class="text-sm font-semibold">Possibly the same person</h2>
          @if (session.canEdit()) {
            <button hlmBtn type="button" variant="ghost" size="xs" aria-label="Add a possible match" (click)="add.emit()">
              <ng-icon name="lucidePlus" data-icon="inline-start" aria-hidden="true" />
              <span>Add</span>
            </button>
          }
        </header>
        @if (person().possibleMatches.length > 0) {
          <ul class="divide-y divide-border/70">
            @for (match of person().possibleMatches; track match.id) {
              @let meta = metaOf(match);
              @let evidence = evidenceOf(match);
              <li hlmCollapsible class="possible-match py-1.5 first:pt-0 last:pb-0">
                <div class="flex items-start gap-2">
                  <div class="min-w-0 flex-1">
                    <div class="text-sm leading-snug">
                      <a class="font-medium no-underline hover:underline" [routerLink]="['/persons', match.otherPerson.personId]"><app-tied-name [person]="match.otherPerson" [status]="match.status" /></a>
                    </div>
                    @if (meta || evidence) {
                      <div class="meta text-xs text-muted-foreground">
                        {{ meta }}
                        @if (evidence) {
                          {{ meta ? ' · ' : '' }}<app-evidence-toggle [text]="evidence" />
                        }
                      </div>
                    }
                  </div>
                  @if (session.canEdit()) {
                    <app-row-menu [label]="'Actions for the possible match with ' + name(match.otherPerson)" [menu]="matchMenu" [data]="{ $implicit: match }" />
                  }
                </div>
                @if (evidence) {
                  <app-evidence-panel [links]="[]" [notes]="match.untrusted.notes" />
                }
              </li>
            }
          </ul>
        } @else {
          <p class="text-xs text-muted-foreground">None recorded</p>
        }
      </section>
    }

    <ng-template #matchMenu let-match>
      <hlm-dropdown-menu class="min-w-40">
        <button hlmDropdownMenuItem type="button" (triggered)="edit.emit(match)">Edit</button>
        <button hlmDropdownMenuItem type="button" (triggered)="merge.emit(match)">Merge into this person…</button>
        <button hlmDropdownMenuItem type="button" variant="destructive" (triggered)="remove.emit(match)">Delete</button>
      </hlm-dropdown-menu>
    </ng-template>
  `,
})
export class PossibleMatchesRail {
  protected readonly session = inject(SessionService);
  readonly person = input.required<PersonView>();
  /** Add was pressed. */
  readonly add = output<void>();
  /** Edit was chosen from a match's menu. */
  readonly edit = output<PossibleMatchView>();
  /** Merge into this person was chosen from a match's menu. */
  readonly merge = output<PossibleMatchView>();
  /** Delete was chosen from a match's menu. */
  readonly remove = output<PossibleMatchView>();

  protected readonly shown = computed(() => this.person().possibleMatches.length > 0 || this.session.canEdit());
  protected readonly name = relatedName;

  /** A match's second line before its notes: the other person's life years, then what sets it apart from a followed one. */
  protected metaOf(match: PossibleMatchView): string {
    return joinKnown([lifeYears(match.otherPerson.life), match.status === 'disproven' ? 'disproven' : match.followed ? null : 'not followed in the Tree']);
  }

  /** What a match's toggle says, or null when it has no notes. */
  protected evidenceOf(match: PossibleMatchView): string | null {
    return evidenceLabel([], match.untrusted.notes);
  }
}
