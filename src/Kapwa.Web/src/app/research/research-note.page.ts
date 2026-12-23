import { Component, computed, inject } from '@angular/core';
import { NgTemplateOutlet } from '@angular/common';
import { Router, RouterLink } from '@angular/router';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideEllipsis, lucideLink, lucidePencil } from '@ng-icons/lucide';
import { HlmBadge } from '@spartan-ng/helm/badge';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmButtonGroup } from '@spartan-ng/helm/button-group';
import { HlmDialogService } from '@spartan-ng/helm/dialog';
import { HlmDropdownMenuImports } from '@spartan-ng/helm/dropdown-menu';
import { Subject } from 'rxjs';
import { ApiService } from '../core/api.service';
import { formatDate } from '../core/dates';
import { EditService, writeMessage } from '../core/edit.service';
import { kinWord, label } from '../core/labels';
import { LoadFailed } from '../core/load-failed';
import { ResearchNoteFactView, ResearchNoteRelationshipView, ResearchNoteView } from '../core/models';
import { loadByRoute, namePageWhenLoaded, readyValue } from '../core/route-load';
import { SessionService } from '../core/session.service';
import { Toasts } from '../core/toasts';
import { Confirmations } from '../edit/confirm-dialog';
import { confirmThen, openEditDialog, openReloadingDialog } from '../edit/open-dialog';
import { RowMenu } from '../edit/row-menu';
import { factText, joinKnown, relatedName } from '../persons/person-lines';
import { citationsByNumber, noteMeta } from './research-lines';
import { ResearchLinkDialog } from './research-link-dialog';
import { ResearchNoteDialog } from './research-note-dialog';
import { ResearchText } from './research-text';
import { IssueNotice } from '../issues/issue-notice';

/** One thing a note links to: what it is called, the page it opens, if any, and what is said under it. */
interface RailRow {
  linkId: string;
  words: string;
  route: string[] | null;
  fragment?: string;
  meta?: string;
}

interface RailSection {
  key: string;
  heading: string;
  rows: RailRow[];
}

/** A fact opens on the page of the first person it is about; one about nobody opens nothing. */
function factRow(fact: ResearchNoteFactView): RailRow {
  const [first] = fact.participants;
  return {
    linkId: fact.linkId,
    words: factText(fact),
    route: first ? ['/persons', first.personId] : null,
    fragment: `fact-${fact.factId}`,
    meta: fact.participants.map(relatedName).join(' & '),
  };
}

/** "Ana Cruz, daughter of Juan Cruz", on the child's page, over the type when not birth and the status when there is one. */
function relationshipRow({ linkId, relationshipId, relationshipType, status, parent, child }: ResearchNoteRelationshipView): RailRow {
  return {
    linkId,
    words: `${relatedName(child)}, ${kinWord('child', child.sex).toLowerCase()} of ${relatedName(parent)}`,
    route: ['/persons', child.personId],
    fragment: `relationship-${relationshipId}`,
    meta: joinKnown([relationshipType !== 'birth' ? label(relationshipType) : null, label(status)]),
  };
}

/** What a note links to besides citations, a section for each kind it has. */
function railOf(note: ResearchNoteView): RailSection[] {
  const sections: RailSection[] = [
    { key: 'people', heading: 'People', rows: note.people.map(({ linkId, person }) => ({ linkId, words: relatedName(person), route: ['/persons', person.personId] })) },
    { key: 'facts', heading: 'Facts and relationships', rows: [...note.facts.map(factRow), ...note.relationships.map(relationshipRow)] },
    { key: 'sources', heading: 'Sources', rows: note.sources.map(({ linkId, sourceId, untrusted }) => ({ linkId, words: untrusted.title, route: ['/sources', sourceId] })) },
    {
      key: 'repositories',
      heading: 'Repositories',
      rows: note.repositories.map(({ linkId, repositoryId, untrusted }) => ({ linkId, words: untrusted.name, route: ['/repositories', repositoryId] })),
    },
    {
      key: 'related',
      heading: 'Related notes',
      rows: note.notes.map((other) => ({ linkId: other.linkId, words: other.untrusted.title, route: ['/research', other.noteId], meta: noteMeta(other) })),
    },
  ];
  return sections.filter((section) => section.rows.length > 0);
}

/** One research note: its text, the citations the text cites by number, and everything else it links to. */
@Component({
  imports: [IssueNotice, LoadFailed, NgTemplateOutlet, RouterLink, NgIcon, HlmBadge, HlmButton, HlmButtonGroup, HlmDropdownMenuImports, ResearchText, RowMenu],
  providers: [provideIcons({ lucideEllipsis, lucideLink, lucidePencil })],
  template: `
    @switch (state().status) {
      @case ('missing') {
        <p class="text-sm text-muted-foreground">No such research note.</p>
      }
      @case ('failed') {
        <app-load-failed />
      }
      @case ('ready') {
        @if (ready(); as note) {
          <header class="mb-6 flex flex-wrap items-start justify-between gap-x-6 gap-y-4 border-b border-border pb-5">
            <div class="min-w-0 flex-1 space-y-1.5">
              <div class="flex flex-wrap items-center gap-x-2.5 gap-y-1">
                <h1 class="text-2xl font-semibold tracking-tight leading-tight">{{ note.untrusted.title }}</h1>
                @if (note.isPrivate) {
                  <span hlmBadge variant="secondary">Private</span>
                }
              </div>
              @if (note.state || note.date) {
                <p class="flex flex-wrap items-center gap-2 text-xs text-muted-foreground">
                  @if (note.state) {
                    <span hlmBadge variant="outline">{{ label(note.state) }}</span>
                  }
                  @if (note.date) {
                    <span class="tabular-nums">{{ formatDate(note.date) }}</span>
                  }
                </p>
              }
            </div>
            @if (session.canEdit()) {
              <div hlmButtonGroup class="shrink-0">
                <button hlmBtn type="button" variant="outline" size="sm" class="gap-1.5" (click)="edit(note)">
                  <ng-icon name="lucidePencil" class="text-xs" aria-hidden="true" />
                  <span>Edit</span>
                </button>
                <button hlmBtn type="button" variant="outline" size="sm" class="gap-1.5" (click)="addLink(note)">
                  <ng-icon name="lucideLink" class="text-xs" aria-hidden="true" />
                  <span>Add link</span>
                </button>
                <button
                  hlmBtn
                  type="button"
                  variant="outline"
                  size="icon-sm"
                  class="row-menu"
                  [attr.aria-label]="'More actions for ' + note.untrusted.title"
                  [hlmDropdownMenuTrigger]="noteMenu"
                  align="end"
                >
                  <ng-icon name="lucideEllipsis" />
                </button>
              </div>
            }
          </header>
          <app-issue-notice type="research_note" [recordId]="note.id" class="mb-6 block" />

          <div [class]="rail().length > 0 ? 'grid gap-8 lg:grid-cols-[minmax(0,1fr)_19rem]' : 'max-w-3xl'">
            <div class="min-w-0 space-y-8">
              @if (note.untrusted.text; as text) {
                <app-research-text [text]="text" [citations]="note.citations" />
              }

              @if (citations().length > 0) {
                <section class="cited space-y-3" aria-labelledby="note-citations-heading">
                  <header class="flex items-baseline gap-2">
                    <h2 id="note-citations-heading" class="text-sm font-semibold">Citations</h2>
                    <span class="text-xs tabular-nums text-muted-foreground">{{ citations().length }}</span>
                  </header>
                  <ul class="divide-y divide-border/70 border-t border-border/70">
                    @for (citation of citations(); track citation.linkId) {
                      <li class="flex items-start gap-2 py-2.5">
                        <span class="number w-8 shrink-0 text-sm tabular-nums text-muted-foreground">[{{ citation.number }}]</span>
                        <div class="min-w-0 flex-1 space-y-0.5">
                          <a class="text-sm font-medium no-underline hover:underline" [routerLink]="['/citations', citation.citationId]">{{ citation.untrusted.sourceTitle }}</a>
                          @if (citation.untrusted.locator; as locator) {
                            <p class="text-xs text-muted-foreground">{{ locator }}</p>
                          }
                        </div>
                        @if (citation.recordDate; as dated) {
                          <span class="shrink-0 text-xs tabular-nums text-muted-foreground">{{ formatDate(dated.normalized) }}</span>
                        }
                        <ng-container *ngTemplateOutlet="linkActions; context: { $implicit: citation.linkId, name: citation.untrusted.sourceTitle }" />
                      </li>
                    }
                  </ul>
                </section>
              }
            </div>

            @if (rail().length > 0) {
              <aside class="rail min-w-0 space-y-6 border-t border-border pt-6 lg:border-t-0 lg:border-l lg:pt-0 lg:pl-6">
                @for (section of rail(); track section.key) {
                  <section class="space-y-2" [class]="section.key" [attr.aria-labelledby]="'note-' + section.key + '-heading'">
                    <h2 [id]="'note-' + section.key + '-heading'" class="text-sm font-semibold">{{ section.heading }}</h2>
                    <ul class="divide-y divide-border/70">
                      @for (row of section.rows; track row.linkId) {
                        <li class="flex items-start gap-2 py-2 first:pt-0">
                          <div class="min-w-0 flex-1 space-y-0.5">
                            @if (row.route; as route) {
                              <a class="text-sm font-medium no-underline hover:underline" [routerLink]="route" [fragment]="row.fragment">{{ row.words }}</a>
                            } @else {
                              <span class="text-sm font-medium">{{ row.words }}</span>
                            }
                            @if (row.meta) {
                              <p class="text-xs text-muted-foreground">{{ row.meta }}</p>
                            }
                          </div>
                          <ng-container *ngTemplateOutlet="linkActions; context: { $implicit: row.linkId, name: row.words }" />
                        </li>
                      }
                    </ul>
                  </section>
                }
              </aside>
            }
          </div>
        }
      }
    }

    <ng-template #linkActions let-linkId let-name="name">
      @if (session.canEdit()) {
        <app-row-menu class="-my-1" [label]="'Actions for the link to ' + name" [menu]="linkMenu" [data]="{ $implicit: linkId }" />
      }
    </ng-template>

    <ng-template #linkMenu let-linkId>
      <hlm-dropdown-menu class="min-w-40">
        <button hlmDropdownMenuItem type="button" variant="destructive" (triggered)="removeLink(linkId)">Remove link</button>
      </hlm-dropdown-menu>
    </ng-template>

    <ng-template #noteMenu>
      <hlm-dropdown-menu class="min-w-52">
        <button hlmDropdownMenuItem type="button" variant="destructive" (triggered)="remove()">Delete research note</button>
      </hlm-dropdown-menu>
    </ng-template>
  `,
})
export class ResearchNotePage {
  protected readonly session = inject(SessionService);
  private readonly api = inject(ApiService);
  private readonly router = inject(Router);
  private readonly edits = inject(EditService);
  private readonly dialogs = inject(HlmDialogService);
  private readonly confirmations = inject(Confirmations);
  private readonly toasts = inject(Toasts);
  /** Fires when a write has succeeded, so the page loads again. */
  private readonly saved = new Subject<void>();

  protected readonly state = loadByRoute((params) => this.api.researchNote(params.get('noteId') ?? ''), this.saved);
  protected readonly ready = readyValue(this.state);
  protected readonly citations = computed(() => citationsByNumber(this.ready()));
  /** The rail's sections, each only when it has rows. */
  protected readonly rail = computed(() => {
    const note = this.ready();
    return note ? railOf(note) : [];
  });

  protected readonly label = label;
  protected readonly formatDate = formatDate;

  constructor() {
    namePageWhenLoaded(this.state, 'noteId', (note) => note.untrusted.title);
  }

  protected edit(note: ResearchNoteView): void {
    openEditDialog<string>(this.dialogs, ResearchNoteDialog, { note }, () => this.saved.next());
  }

  protected addLink(note: ResearchNoteView): void {
    openReloadingDialog(this.dialogs, ResearchLinkDialog, { noteId: note.id }, () => this.saved.next());
  }

  /** Removes the link alone, leaving what it linked to; a refusal shows in a toast. */
  protected removeLink(linkId: string): void {
    this.edits.removeResearchNoteLink(this.ready()!.id, linkId).subscribe({
      next: () => this.saved.next(),
      error: (error: unknown) => this.toasts.error('Could not remove the link', writeMessage(error)),
    });
  }

  /** Asks, then deletes the note and opens the list; a refusal shows in a toast. */
  protected remove(): void {
    // Read here and not from the menu's data, since the menu holds on to the note it first opened with.
    const note = this.ready();
    if (!note) {
      return;
    }
    confirmThen(
      this.confirmations,
      { title: 'Delete research note', text: `Delete ${note.untrusted.title}? What it links to stays.`, confirmLabel: 'Delete' },
      () => this.edits.deleteResearchNote(note.id),
      () => void this.router.navigateByUrl('/research'),
      (message) => this.toasts.error('Could not delete the research note', message),
    );
  }
}
