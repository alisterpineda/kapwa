import { NgTemplateOutlet } from '@angular/common';
import { Component, inject, signal } from '@angular/core';
import type { ComponentType } from '@angular/cdk/portal';
import { HlmAlert } from '@spartan-ng/helm/alert';
import { HlmBadge } from '@spartan-ng/helm/badge';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmCardImports } from '@spartan-ng/helm/card';
import { HlmDialogService } from '@spartan-ng/helm/dialog';
import { RouterLink } from '@angular/router';
import { Observable, Subject } from 'rxjs';
import { ApiService } from '../core/api.service';
import { EditService } from '../core/edit.service';
import { CitationView, CitedConclusionView } from '../core/models';
import { CitationLinkDialog } from '../edit/citation-link-dialog';
import { ConfirmContext } from '../edit/confirm-dialog';
import { confirmThen, openEditDialog } from '../edit/open-dialog';
import { FactDialog, factContext } from '../edit/fact-dialog';
import { RelationshipDialog, relationshipContext } from '../edit/relationship-dialog';
import { kinWord, label } from '../core/labels';
import { LoadFailed } from '../core/load-failed';
import { RecordRef } from '../core/record-ref';
import { ImageViewer } from './image-viewer';
import { loadByRoute, namePageWhenLoaded, readyValue, scrollToFragmentWhenReady } from '../core/route-load';

@Component({
  imports: [LoadFailed, NgTemplateOutlet, RouterLink, ImageViewer, RecordRef, HlmAlert, HlmBadge, HlmButton, HlmCardImports],
  templateUrl: './citation.page.html',
})
export class CitationPage {
  private readonly api = inject(ApiService);
  private readonly edits = inject(EditService);
  private readonly dialogs = inject(HlmDialogService);
  /** Fires when a write has succeeded, so the page loads again. */
  protected readonly saved = new Subject<void>();

  protected readonly state = loadByRoute((params) =>
    this.api.citation(params.get('citationId') ?? ''),
    this.saved,
  );
  /** What went wrong with the last edit or remove, which have no dialog to say it in. */
  protected readonly actionMessage = signal<string | null>(null);
  protected readonly readyCitation = readyValue(this.state);

  constructor() {
    scrollToFragmentWhenReady(this.state);
    namePageWhenLoaded(this.state, 'citationId', (citation) => citation.source.untrusted.title);
  }

  protected readonly plain = label;

  protected editQuote(cite: CitedConclusionView): void {
    this.actionMessage.set(null);
    this.open(CitationLinkDialog, { linkId: cite.citationLinkId, quote: cite.untrusted.quote, note: cite.untrusted.note });
  }

  protected removeCitation(cite: CitedConclusionView): void {
    this.confirm(
      { title: 'Remove citation', text: 'Remove this citation link? The fact or relationship and the entry stay.', confirmLabel: 'Remove' },
      () => this.edits.deleteCitationLink(cite.citationLinkId),
    );
  }

  /** Opens the dialog for the fact or relationship, filled from the first person's page, which is where the page holds its values. */
  protected editConclusion(cite: CitedConclusionView): void {
    this.actionMessage.set(null);
    const personId = cite.persons[0]?.personId;
    const couldNotLoad = () => this.actionMessage.set(`The ${cite.targetType} could not be loaded, so it cannot be edited now.`);
    if (!personId) {
      couldNotLoad();
      return;
    }
    this.api.person(personId).subscribe({
      next: (person) => {
        if (cite.targetType === 'fact') {
          const fact = person.facts.find((f) => f.id === cite.targetId);
          fact ? this.open(FactDialog, factContext(fact)) : couldNotLoad();
        } else {
          const relationship = person.relationships.find((r) => r.id === cite.targetId);
          relationship ? this.open(RelationshipDialog, relationshipContext(relationship)) : couldNotLoad();
        }
      },
      error: couldNotLoad,
    });
  }

  protected removeConclusion(cite: CitedConclusionView): void {
    const fact = cite.targetType === 'fact';
    this.confirm(
      {
        title: fact ? 'Remove fact' : 'Remove relationship',
        text: `Remove this ${fact ? 'fact' : 'relationship'}? Its citation links are removed with it.`,
        confirmLabel: 'Remove',
      },
      () => (fact ? this.edits.deleteFact(cite.targetId) : this.edits.deleteRelationship(cite.targetId)),
    );
  }

  private open(component: ComponentType<unknown>, context: object): void {
    openEditDialog(this.dialogs, component, context, () => this.saved.next());
  }

  private confirm(context: ConfirmContext, action: () => Observable<unknown>): void {
    this.actionMessage.set(null);
    confirmThen(this.dialogs, context, action, () => this.saved.next(), (message) => this.actionMessage.set(message));
  }

  /** The word for a parent, in lower case, by the parent's sex. */
  protected parentWord(sex: string | null): string {
    return kinWord('parent', sex).toLowerCase();
  }

  /** The locator fields that have a value, as label and text. */
  protected locators(citation: CitationView): { label: string; value: string }[] {
    const u = citation.untrusted;
    const folio = u.folio ? (citation.folioSide ? `${u.folio} (${citation.folioSide})` : u.folio) : null;
    const rows: [string, string | null][] = [
      ['Book', u.book],
      ['Folio', folio],
      ['Entry', u.entryNumber],
      ['Film', u.film],
      ['Image', u.imageNumber],
      ['URL', u.url],
      ['Accessed', citation.accessDate],
    ];
    return rows.filter((r): r is [string, string] => !!r[1]).map(([label, value]) => ({ label, value }));
  }
}
