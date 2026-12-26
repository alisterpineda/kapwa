import type { ComponentType } from '@angular/cdk/portal';
import { SourceContext, SourceDialog } from '../citations/source-dialog';
import { MemoContext, MemoDialog } from '../memos/memo-dialog';
import { NewPersonDialog } from '../persons/new-person-dialog';
import { PlaceContext, PlaceDialog } from '../places/place-dialog';
import { RepositoryContext, RepositoryDialog } from '../repositories/repository-dialog';
import type { EditDialog } from './dialog-changes';
import type { CreatedInDialog } from './new-records';

/** Each kind's dialog, which closes with the new record's ID, and the context that makes it start empty. */
export const newRecordDialogs: Record<CreatedInDialog, { component: ComponentType<EditDialog>; context: object }> = {
  persons: { component: NewPersonDialog, context: {} },
  places: { component: PlaceDialog, context: {} satisfies PlaceContext },
  sources: { component: SourceDialog, context: { title: '', notes: null, date: null, isPrivate: false } satisfies SourceContext },
  repositories: { component: RepositoryDialog, context: {} satisfies RepositoryContext },
  memos: { component: MemoDialog, context: {} satisfies MemoContext },
};
