import { Routes } from '@angular/router';
import { SignedOutPage } from './core/signed-out.page';
import { sessionGuard } from './core/session.guard';
import { CitationPage } from './citations/citation.page';
import { PersonPage } from './persons/person.page';
import { TreeListPage } from './trees/tree-list.page';
import { TreePlaceholderPage } from './trees/tree-placeholder.page';

export const routes: Routes = [
  { path: 'signed-out', component: SignedOutPage },
  { path: '', pathMatch: 'full', component: TreeListPage, canActivate: [sessionGuard] },
  { path: 'trees/:treeId', component: TreePlaceholderPage, canActivate: [sessionGuard] },
  { path: 'trees/:treeId/persons/:personId', component: PersonPage, canActivate: [sessionGuard] },
  { path: 'trees/:treeId/citations/:citationId', component: CitationPage, canActivate: [sessionGuard] },
];
