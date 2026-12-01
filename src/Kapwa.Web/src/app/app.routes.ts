import { Routes } from '@angular/router';
import { SignedOutPage } from './core/signed-out.page';
import { sessionGuard } from './core/session.guard';
import { TreeListPage } from './trees/tree-list.page';
import { TreePlaceholderPage } from './trees/tree-placeholder.page';

export const routes: Routes = [
  { path: 'signed-out', component: SignedOutPage },
  { path: '', pathMatch: 'full', component: TreeListPage, canActivate: [sessionGuard] },
  { path: 'trees/:treeId', component: TreePlaceholderPage, canActivate: [sessionGuard] },
];
