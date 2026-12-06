import { Component, inject, input, output, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { HlmAlert } from '@spartan-ng/helm/alert';
import { HlmDialogService } from '@spartan-ng/helm/dialog';
import { HlmDropdownMenuImports } from '@spartan-ng/helm/dropdown-menu';
import { RowMenu } from '../edit/row-menu';
import { EditService } from '../core/edit.service';
import { CitationLinkView } from '../core/models';
import { CitationLinkDialog, CitationLinkText } from '../edit/citation-link-dialog';
import { confirmThen, openEditDialog } from '../edit/open-dialog';

/** A change the server has saved to a citation link: its new words, or its removal. */
export type CitationLinkChange = { linkId: string } & ({ removed: true } | ({ removed: false } & CitationLinkText));

/**
 * The citation links of a fact or relationship, each linking to its place on the citation page. When `editable`, each
 * link can be edited or removed, and `changed` fires with the change once the server has saved it.
 */
@Component({
  selector: 'app-citation-list',
  imports: [RouterLink, HlmAlert, HlmDropdownMenuImports, RowMenu],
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
              <app-row-menu label="Actions for this citation link" [menu]="linkMenu" [data]="{ $implicit: c }" />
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
        <button hlmDropdownMenuItem type="button" variant="destructive" (triggered)="remove(c)">Remove citation link</button>
      </hlm-dropdown-menu>
    </ng-template>
  `,
})
export class CitationList {
  private readonly dialogs = inject(HlmDialogService);
  private readonly edits = inject(EditService);

  readonly citations = input.required<CitationLinkView[]>();
  readonly editable = input(false);
  readonly changed = output<CitationLinkChange>();

  /** What went wrong with the last remove, which has no dialog to say it in. */
  protected readonly message = signal<string | null>(null);

  protected edit(link: CitationLinkView): void {
    openEditDialog<CitationLinkText>(
      this.dialogs,
      CitationLinkDialog,
      { linkId: link.citationLinkId, quote: link.untrusted.quote, note: link.untrusted.note },
      (text) => this.changed.emit({ linkId: link.citationLinkId, removed: false, ...text }),
    );
  }

  protected remove(link: CitationLinkView): void {
    this.message.set(null);
    confirmThen(
      this.dialogs,
      {
        title: 'Remove citation link',
        text: `Remove the citation link to "${link.untrusted.sourceTitle ?? ''}" from this record? The citation stays.`,
        confirmLabel: 'Remove',
      },
      () => this.edits.deleteCitationLink(link.citationLinkId),
      () => this.changed.emit({ linkId: link.citationLinkId, removed: true }),
      (message) => this.message.set(message),
    );
  }
}
