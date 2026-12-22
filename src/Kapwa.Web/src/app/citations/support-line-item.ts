import { Component, computed, inject, input, output } from '@angular/core';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmDropdownMenuImports } from '@spartan-ng/helm/dropdown-menu';
import { HlmFieldImports } from '@spartan-ng/helm/field';
import { SessionService } from '../core/session.service';
import { RowMenu } from '../edit/row-menu';
import { RemovedMarker } from './removed-marker';
import { SupportLine } from './supports';

/**
 * One fact or relationship the citation supports, as a line in words with what can be done with it. A line the tree holds
 * opens its dialog, a stored one can be unlinked and put back, and one the save adds can be dropped, or edited when it is
 * new. A viewer sees the words alone.
 */
@Component({
  selector: 'app-support-line',
  imports: [HlmButton, HlmDropdownMenuImports, HlmFieldImports, RemovedMarker, RowMenu],
  host: { class: 'grid min-w-0 gap-1' },
  template: `
    <div class="flex items-start gap-2" data-support [attr.id]="line().anchor ? 'link-' + line().citationLinkId : null">
      @if (line().unlinked) {
        <app-removed-marker [text]="unlinkedText()" (undo)="unlinkChanged.emit(false)" />
      } @else {
        <p class="min-w-0 flex-1">
          @if (opens()) {
            <button hlmBtn variant="link" type="button" class="text-foreground h-auto p-0 text-left font-normal whitespace-normal" (click)="opened.emit()">{{ line().text }}</button>
          } @else {
            {{ line().text }}
          }
          @if (unsaved()) {
            &ngsp;<span class="text-muted-foreground">· {{ line().state === 'new' ? 'new' : 'newly linked' }}</span>
          }
          @if (line().state === 'stored' && line().otherCitations > 0) {
            &ngsp;<span class="text-muted-foreground">· also in {{ line().otherCitations }} other {{ line().otherCitations === 1 ? 'citation' : 'citations' }}</span>
          }
        </p>
        @if (session.canEdit() && (line().citationLinkId !== null || unsaved())) {
          <app-row-menu class="-my-1" [label]="'Actions for ' + line().text" [menu]="unsaved() ? unsavedMenu : storedMenu" [data]="{ $implicit: line() }" />
        }
      }
    </div>
    @if (problem(); as text) {
      <hlm-field-error forceShow>{{ text }}</hlm-field-error>
    }

    <ng-template #unsavedMenu>
      <hlm-dropdown-menu class="min-w-40">
        @if (line().state === 'new') {
          <button hlmDropdownMenuItem type="button" (triggered)="edited.emit()">Edit</button>
        }
        <button hlmDropdownMenuItem type="button" (triggered)="removed.emit()">Remove</button>
      </hlm-dropdown-menu>
    </ng-template>

    <ng-template #storedMenu>
      <hlm-dropdown-menu class="min-w-40">
        <button hlmDropdownMenuItem type="button" (triggered)="unlinkChanged.emit(true)">Unlink from this citation</button>
      </hlm-dropdown-menu>
    </ng-template>
  `,
})
export class SupportLineItem {
  protected readonly session = inject(SessionService);

  readonly line = input.required<SupportLine>();
  /** What blocks a save on the line, shown under it, or null when nothing does or its own boxes show it. */
  readonly problem = input<string | null>(null);
  /** The line was clicked, to edit the fact or relationship the tree holds. */
  readonly opened = output<void>();
  /** The boxes of a new line were asked for. */
  readonly edited = output<void>();
  /** A line the save would add was dropped. */
  readonly removed = output<void>();
  /** The stored line was unlinked from the citation (true), or put back. */
  readonly unlinkChanged = output<boolean>();

  /** Whether the line is one the page's save adds: a new fact or relationship, or one linked here. */
  protected readonly unsaved = computed(() => this.line().state === 'new' || this.line().state === 'linked');
  /** Whether the line opens a dialog: it stands for a fact or relationship the tree holds, and the user may edit it. */
  protected readonly opens = computed(() => {
    const { state, targetId, personId } = this.line();
    return this.session.canEdit() && (state === 'stored' || state === 'linked') && targetId !== null && personId !== null;
  });
  /** What an unlinked line reads: unlinking never deletes the fact or relationship, so it says what stays. */
  protected readonly unlinkedText = computed(() => {
    const { state, text, onlyHere } = this.line();
    return state === 'deleted' ? `${text}: unlinked` : `${text}: unlinked, still in the tree${onlyHere ? ' with no citation' : ''}`;
  });
}
