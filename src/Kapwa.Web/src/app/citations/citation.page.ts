import { NgTemplateOutlet } from '@angular/common';
import { Component, inject, signal } from '@angular/core';
import type { ComponentType } from '@angular/cdk/portal';
import { HlmAlert } from '@spartan-ng/helm/alert';
import { HlmBadge } from '@spartan-ng/helm/badge';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmCardImports } from '@spartan-ng/helm/card';
import { HlmDialogService } from '@spartan-ng/helm/dialog';
import { HlmDropdownMenuImports } from '@spartan-ng/helm/dropdown-menu';
import { RowMenu } from '../edit/row-menu';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { toSignal } from '@angular/core/rxjs-interop';
import { Observable, Subject, map } from 'rxjs';
import { ApiService } from '../core/api.service';
import { EditService } from '../core/edit.service';
import { CitationView, CitedConclusionView, EntryNameView } from '../core/models';
import { CitationLinkDialog } from '../edit/citation-link-dialog';
import { ConfirmContext } from '../edit/confirm-dialog';
import { confirmThen, openEditDialog } from '../edit/open-dialog';
import { FactDialog, factContext } from '../edit/fact-dialog';
import { RelationshipDialog, relationshipContext } from '../edit/relationship-dialog';
import { writeMessage } from '../core/edit.service';
import { kinWord, label } from '../core/labels';
import { locatorParts } from '../core/locator';
import { LoadFailed } from '../core/load-failed';
import { RecordRef } from '../core/record-ref';
import { AddFactDialog } from './add-fact-dialog';
import { EntryPerson } from './entry-person-select';
import { AddRelationshipDialog } from './add-relationship-dialog';
import { CitationDialog } from './citation-dialog';
import { EntryNameDialog } from './entry-name-dialog';
import { LinkNameDialog } from './link-name-dialog';
import { SourceDialog } from './source-dialog';
import { ImageViewer } from './image-viewer';
import { loadByRoute, namePageWhenLoaded, readyValue, scrollToFragmentWhenReady } from '../core/route-load';

@Component({
  imports: [LoadFailed, NgTemplateOutlet, RouterLink, ImageViewer, RecordRef, HlmAlert, HlmBadge, HlmButton, HlmCardImports, HlmDropdownMenuImports, RowMenu],
  templateUrl: './citation.page.html',
})
export class CitationPage {
  private readonly api = inject(ApiService);
  private readonly edits = inject(EditService);
  private readonly dialogs = inject(HlmDialogService);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  /** Whether the new entry page sent the user here because its image was refused. */
  protected readonly imageFailed = toSignal(this.route.queryParamMap.pipe(map((params) => params.get('imageFailed') === '1')), {
    initialValue: false,
  });
  /** Fires when a write has succeeded, so the page loads again. */
  protected readonly saved = new Subject<void>();

  protected readonly state = loadByRoute((params) =>
    this.api.citation(params.get('citationId') ?? ''),
    this.saved,
  );
  /** What went wrong with the last edit or remove, which have no dialog to say it in. */
  protected readonly actionMessage = signal<string | null>(null);
  /** Why the last image upload was refused. */
  protected readonly uploadMessage = signal<string | null>(null);
  protected readonly uploading = signal(false);
  protected readonly readyCitation = readyValue(this.state);

  constructor() {
    scrollToFragmentWhenReady(this.state);
    namePageWhenLoaded(this.state, 'citationId', (citation) => citation.source.untrusted.title);
  }

  protected readonly plain = label;

  protected editEntry(citation: CitationView): void {
    this.open(CitationDialog, { citation });
  }

  protected editSource(citation: CitationView): void {
    const source = citation.source;
    this.open(SourceDialog, { sourceId: source.id, title: source.untrusted.title, notes: source.untrusted.notes });
  }

  protected addName(citation: CitationView): void {
    this.open(EntryNameDialog, { citationId: citation.id });
  }

  protected editName(citation: CitationView, name: EntryNameView): void {
    this.open(EntryNameDialog, { citationId: citation.id, name });
  }

  protected linkName(name: EntryNameView): void {
    this.open(LinkNameDialog, { entryNameId: name.id });
  }

  protected unlinkName(name: EntryNameView): void {
    this.actionMessage.set(null);
    this.edits.unlinkEntryName(name.id).subscribe({
      next: () => this.saved.next(),
      error: (error: unknown) => this.actionMessage.set(writeMessage(error)),
    });
  }

  protected removeName(name: EntryNameView): void {
    this.confirm(
      { title: 'Remove name', text: 'Remove this name from the entry? The person it is linked to stays.', confirmLabel: 'Remove' },
      () => this.edits.deleteEntryName(name.id),
    );
  }

  /** Uploads the chosen file to the entry and loads the page again, or says why it was refused. */
  protected uploadImage(citation: CitationView, event: Event): void {
    const input = event.target as HTMLInputElement;
    const file = input.files?.item(0);
    if (!file || this.uploading()) {
      return;
    }
    this.uploadMessage.set(null);
    this.uploading.set(true);
    this.edits.uploadMedia(citation.id, file).subscribe({
      next: () => {
        this.uploading.set(false);
        input.value = '';
        if (this.imageFailed()) {
          // The entry has its image now, so the address stops saying it has none.
          void this.router.navigate([], { relativeTo: this.route, queryParams: { imageFailed: null }, queryParamsHandling: 'merge', replaceUrl: true });
        }
        this.saved.next();
      },
      error: (error: unknown) => {
        this.uploading.set(false);
        input.value = '';
        this.uploadMessage.set(writeMessage(error));
      },
    });
  }

  /** The people the entry's linked names stand for, each once, in the order the names are listed. */
  protected people(citation: CitationView): EntryPerson[] {
    const seen = new Set<string>();
    const people: EntryPerson[] = [];
    for (const name of citation.names) {
      if (name.person && !seen.has(name.person.personId)) {
        seen.add(name.person.personId);
        people.push({ personId: name.person.personId, name: name.person.untrusted.nameAsWritten ?? name.person.personId });
      }
    }
    return people;
  }

  protected addFact(citation: CitationView): void {
    this.open(AddFactDialog, { citationId: citation.id, people: this.people(citation) });
  }

  protected addRelationship(citation: CitationView): void {
    this.open(AddRelationshipDialog, { citationId: citation.id, people: this.people(citation) });
  }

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
    this.actionMessage.set(null);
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
    const rest: [string, string | null][] = [
      ['URL', u.url],
      ['Accessed', citation.accessDate],
    ];
    return [
      ...locatorParts({ ...u, folioSide: citation.folioSide }),
      ...rest.filter((r): r is [string, string] => !!r[1]).map(([label, value]) => ({ label, value })),
    ];
  }
}
