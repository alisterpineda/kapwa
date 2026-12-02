import { Routes } from '@angular/router';
import { Trail } from './core/trail';
import { SignedOutPage } from './core/signed-out.page';
import { sessionGuard } from './core/session.guard';
import { CitationPage } from './citations/citation.page';
import { SearchPage } from './search/search.page';
import { PedigreePage } from './pedigree/pedigree.page';
import { PersonPage } from './persons/person.page';
import { TreeListPage } from './trees/tree-list.page';

export const routes: Routes = [
  { path: 'signed-out', component: SignedOutPage },
  { path: '', pathMatch: 'full', component: TreeListPage, canActivate: [sessionGuard] },
  { path: 'trees/:treeId', component: SearchPage, canActivate: [sessionGuard] },
  {
    path: 'trees/:treeId/persons/:personId',
    component: PersonPage,
    canActivate: [sessionGuard],
    data: { trail: { record: { param: 'personId', path: 'persons' } } satisfies Trail },
  },
  {
    path: 'trees/:treeId/persons/:personId/pedigree',
    component: PedigreePage,
    canActivate: [sessionGuard],
    data: { trail: { record: { param: 'personId', path: 'persons' }, view: 'Pedigree' } satisfies Trail },
  },
  {
    path: 'trees/:treeId/citations/:citationId',
    component: CitationPage,
    canActivate: [sessionGuard],
    data: { trail: { record: { param: 'citationId', path: 'citations' } } satisfies Trail },
  },
];
