import { Routes } from '@angular/router';
import { Trail } from './core/trail';
import { SignedOutPage } from './core/signed-out.page';
import { sessionGuard } from './core/session.guard';
import { SearchPage } from './search/search.page';
import { NewPersonPage } from './persons/new-person.page';
import { PersonPage } from './persons/person.page';
import { PlacePage } from './places/place.page';
import { RepositoryPage } from './repositories/repository.page';
import { SourcePage } from './sources/source.page';

// The citation screen and the list pages, which carry the table, load when first opened. The citation screen is a
// workspace, the scan beside the form, so it takes the whole width.
const citationPage = () => import('./citations/citation.page').then((m) => m.CitationPage);

export const routes: Routes = [
  { path: 'signed-out', component: SignedOutPage },
  { path: '', pathMatch: 'full', component: SearchPage, canActivate: [sessionGuard] },
  {
    path: 'persons',
    loadComponent: () => import('./persons/people.page').then((m) => m.PeoplePage),
    canActivate: [sessionGuard],
  },
  {
    path: 'persons/new',
    component: NewPersonPage,
    canActivate: [sessionGuard],
    data: { trail: { page: 'New person' } satisfies Trail },
  },
  {
    path: 'persons/:personId',
    component: PersonPage,
    canActivate: [sessionGuard],
    data: { trail: { record: 'personId' } satisfies Trail },
  },
  {
    path: 'persons/:personId/tree',
    loadComponent: () => import('./tree/tree.page').then((m) => m.TreePage),
    canActivate: [sessionGuard],
    data: { trail: { record: 'personId', view: 'Tree' } satisfies Trail, wide: true },
  },
  // The tree was the pedigree until it grew descendants; old links still work.
  { path: 'persons/:personId/pedigree', redirectTo: 'persons/:personId/tree' },
  {
    path: 'citations',
    loadComponent: () => import('./citations/citations.page').then((m) => m.CitationsPage),
    canActivate: [sessionGuard],
  },
  {
    path: 'citations/new',
    loadComponent: citationPage,
    canActivate: [sessionGuard],
    data: { trail: { page: 'New citation' } satisfies Trail, wide: true },
  },
  {
    path: 'citations/:citationId',
    loadComponent: citationPage,
    canActivate: [sessionGuard],
    data: { trail: { record: 'citationId' } satisfies Trail, wide: true },
  },
  {
    path: 'places',
    loadComponent: () => import('./places/places.page').then((m) => m.PlacesPage),
    canActivate: [sessionGuard],
  },
  {
    path: 'places/:placeId',
    component: PlacePage,
    canActivate: [sessionGuard],
    data: { trail: { record: 'placeId' } satisfies Trail },
  },
  {
    path: 'sources',
    loadComponent: () => import('./sources/sources.page').then((m) => m.SourcesPage),
    canActivate: [sessionGuard],
  },
  {
    path: 'sources/:sourceId',
    component: SourcePage,
    canActivate: [sessionGuard],
    data: { trail: { record: 'sourceId' } satisfies Trail },
  },
  {
    path: 'repositories',
    loadComponent: () => import('./repositories/repositories.page').then((m) => m.RepositoriesPage),
    canActivate: [sessionGuard],
  },
  {
    path: 'repositories/:repositoryId',
    component: RepositoryPage,
    canActivate: [sessionGuard],
    data: { trail: { record: 'repositoryId' } satisfies Trail },
  },
  {
    path: 'files',
    loadComponent: () => import('./files/files.page').then((m) => m.FilesPage),
    canActivate: [sessionGuard],
  },
];
