import { Component, inject, input, output, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { HlmAlert } from '@spartan-ng/helm/alert';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmDialogService } from '@spartan-ng/helm/dialog';
import { HlmDropdownMenuImports } from '@spartan-ng/helm/dropdown-menu';
import { RowMenu } from '../edit/row-menu';
import { EditService } from '../core/edit.service';
import { CitationLinkView } from '../core/models';
import { CitationLinkDialog } from '../edit/citation-link-dialog';
import { confirmThen, openEditDialog } from '../edit/open-dialog';

/**
 * The entries a fact or relationship cites, each linking to its place on the citation page. When `editable`, each
 * link can be edited or removed, and `changed` fires once the server has saved the change.
 */
@Component({
  selector: 'app-citation-list',
  imports: [RouterLink, HlmAlert, HlmButton, HlmDropdownMenuImports, RowMenu],
  template: `
    @if (citations().length > 0) {
      <ul class="citations ml-4 mt-1 space-y-0.5 border-l border-border pl-3 text-sm">
        @for (c of citations(); track c.citationLinkId) {
          <li class="flex items-start gap-2" [attr.data-link]="c.citationLinkId">
            <div class="min-w-0 flex-1">
            <a class="hover:underline" [routerLink]="['/citations', c.citationId]" [fragment]="'link-' + c.citationLinkId">
              {{ c.untrusted.sourceTitle }}
            </a>
            @if (c.untrusted.quote) {
              <i>"{{ c.untrusted.quote }}"</i>
            }
            @if (c.untrusted.note) {
              <span class="text-muted-foreground">{{ c.untrusted.note }}</span>
            }
            </div>
            @if (editable()) {
              <app-row-menu label="Actions for this citation" [menu]="linkMenu" [data]="{ $implicit: c }" />
            }
          </li>
        }
      </ul>
      @if (message(); as text) {
        <div hlmAlert variant="destructive" role="alert" class="mt-2">{{ text }}</div>
      }
    }
    <ng-template #linkMenu let-c>
      <hlm-dropdown-menu class="min-w-40">
        <button hlmDropdownMenuItem type="button" (triggered)="edit(c)">Edit quote</button>
        <button hlmDropdownMenuItem type="button" variant="destructive" (triggered)="remove(c)">Remove citation</button>
      </hlm-dropdown-menu>
    </ng-template>
  `,
})
export class CitationList {
  private readonly dialogs = inject(HlmDialogService);
  private readonly edits = inject(EditService);

  readonly citations = input.required<CitationLinkView[]>();
  readonly editable = input(false);
  readonly changed = output<void>();

  /** What went wrong with the last remove, which has no dialog to say it in. */
  protected readonly message = signal<string | null>(null);

  protected edit(link: CitationLinkView): void {
    openEditDialog(
      this.dialogs,
      CitationLinkDialog,
      { linkId: link.citationLinkId, quote: link.untrusted.quote, note: link.untrusted.note },
      () => this.changed.emit(),
    );
  }

  protected remove(link: CitationLinkView): void {
    this.message.set(null);
    confirmThen(
      this.dialogs,
      {
        title: 'Remove citation',
        text: `Remove the citation of "${link.untrusted.sourceTitle ?? ''}" from this record? The entry stays.`,
        confirmLabel: 'Remove',
      },
      () => this.edits.deleteCitationLink(link.citationLinkId),
      () => this.changed.emit(),
      (message) => this.message.set(message),
    );
  }
}
