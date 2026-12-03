import { Component, inject, input, output, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { HlmAlert } from '@spartan-ng/helm/alert';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmDialogService } from '@spartan-ng/helm/dialog';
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
  imports: [RouterLink, HlmAlert, HlmButton],
  template: `
    @if (citations().length > 0) {
      <ul class="citations ml-4 mt-1 space-y-0.5 border-l border-border pl-3 text-sm">
        @for (c of citations(); track c.citationLinkId) {
          <li [attr.data-link]="c.citationLinkId">
            <a class="hover:underline" [routerLink]="['/citations', c.citationId]" [fragment]="'link-' + c.citationLinkId">
              {{ c.untrusted.sourceTitle }}
            </a>
            @if (c.untrusted.quote) {
              <i>"{{ c.untrusted.quote }}"</i>
            }
            @if (c.untrusted.note) {
              <span class="text-muted-foreground">{{ c.untrusted.note }}</span>
            }
            @if (editable()) {
              <span class="ml-2 inline-flex gap-1">
                <button hlmBtn type="button" variant="outline" size="sm" (click)="edit(c)">Edit</button>
                <button hlmBtn type="button" variant="outline" size="sm" (click)="remove(c)">Remove</button>
              </span>
            }
          </li>
        }
      </ul>
      @if (message(); as text) {
        <div hlmAlert variant="destructive" role="alert" class="mt-2">{{ text }}</div>
      }
    }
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
