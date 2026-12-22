import type { ComponentType } from '@angular/cdk/portal';
import { Injectable, inject } from '@angular/core';
import { Router } from '@angular/router';
import { HlmDialogService } from '@spartan-ng/helm/dialog';
import { SourceContext, SourceDialog } from '../citations/source-dialog';
import { recordKinds } from '../core/record-kinds';
import { NewPersonDialog } from '../persons/new-person-dialog';
import { PlaceContext, PlaceDialog } from '../places/place-dialog';
import { RepositoryContext, RepositoryDialog } from '../repositories/repository-dialog';
import { ResearchNoteContext, ResearchNoteDialog } from '../research/research-note-dialog';
import { openEditDialog } from './open-dialog';

/** The kinds of record a dialog creates. A citation has a screen of its own, and a file is added to a source. */
export type CreatedInDialog = 'persons' | 'places' | 'sources' | 'repositories' | 'researchNotes';

/** Each kind's dialog, which closes with the new record's ID, and the context that makes it start empty. */
const dialogOf: Record<CreatedInDialog, { component: ComponentType<unknown>; context: object }> = {
  persons: { component: NewPersonDialog, context: {} },
  places: { component: PlaceDialog, context: {} satisfies PlaceContext },
  sources: { component: SourceDialog, context: { title: '', notes: null, date: null, isPrivate: false } satisfies SourceContext },
  repositories: { component: RepositoryDialog, context: {} satisfies RepositoryContext },
  researchNotes: { component: ResearchNoteDialog, context: {} satisfies ResearchNoteContext },
};

/** Creates a record from anywhere in the app: opens its kind's dialog, then the new record's page once it is saved. */
@Injectable({ providedIn: 'root' })
export class NewRecords {
  private readonly dialogs = inject(HlmDialogService);
  private readonly router = inject(Router);

  create(kind: CreatedInDialog): void {
    const { component, context } = dialogOf[kind];
    openEditDialog<string>(this.dialogs, component, context, (id) => void this.router.navigate([recordKinds[kind].path, id]));
  }
}
