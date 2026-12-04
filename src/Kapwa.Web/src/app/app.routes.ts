import { Routes } from '@angular/router';
import { Trail } from './core/trail';
import { SignedOutPage } from './core/signed-out.page';
import { sessionGuard } from './core/session.guard';
import { SearchPage } from './search/search.page';
import { PedigreePage } from './pedigree/pedigree.page';
import { NewPersonPage } from './persons/new-person.page';
import { PersonPage } from './persons/person.page';
import { PlacePage } from './places/place.page';
import { RepositoryPage } from './repositories/repository.page';
import { SourcePage } from './sources/source.page';

// The citation screen and the list pages, which carry the table, load when first opened.
const citationPage = () => import('./citations/citation.page').then((m) => m.CitationPage);

export const routes: Routes = [
  { path: 'signed-out', component: SignedOutPage },
  { path: '', pathMatch: 'full', component: SearchPage, canActivate: [sessionGuard] },
  {
    path: 'persons',
    loadComponent: () => import('./persons/people.page').then((m) => m.PeoplePage),
    canActivate: [sessionGuard],
    data: { trail: { page: 'People' } satisfies Trail },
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
    data: { trail: { record: { param: 'personId', path: 'persons' } } satisfies Trail },
  },
  {
    path: 'persons/:personId/pedigree',
    component: PedigreePage,
    canActivate: [sessionGuard],
    data: { trail: { record: { param: 'personId', path: 'persons' }, view: 'Pedigree' } satisfies Trail },
  },
  {
    path: 'citations',
    loadComponent: () => import('./citations/citations.page').then((m) => m.CitationsPage),
    canActivate: [sessionGuard],
    data: { trail: { page: 'Citations' } satisfies Trail },
  },
  {
    path: 'citations/new',
    loadComponent: citationPage,
    canActivate: [sessionGuard],
    data: { trail: { page: 'New citation' } satisfies Trail },
  },
  {
    path: 'citations/:citationId',
    loadComponent: citationPage,
    canActivate: [sessionGuard],
    data: { trail: { record: { param: 'citationId', path: 'citations' } } satisfies Trail },
  },
  {
    path: 'places',
    loadComponent: () => import('./places/places.page').then((m) => m.PlacesPage),
    canActivate: [sessionGuard],
    data: { trail: { page: 'Places' } satisfies Trail },
  },
  {
    path: 'places/:placeId',
    component: PlacePage,
    canActivate: [sessionGuard],
    data: { trail: { record: { param: 'placeId', path: 'places' } } satisfies Trail },
  },
  {
    path: 'sources',
    loadComponent: () => import('./sources/sources.page').then((m) => m.SourcesPage),
    canActivate: [sessionGuard],
    data: { trail: { page: 'Sources' } satisfies Trail },
  },
  {
    path: 'sources/:sourceId',
    component: SourcePage,
    canActivate: [sessionGuard],
    data: { trail: { record: { param: 'sourceId', path: 'sources' } } satisfies Trail },
  },
  {
    path: 'repositories',
    loadComponent: () => import('./repositories/repositories.page').then((m) => m.RepositoriesPage),
    canActivate: [sessionGuard],
    data: { trail: { page: 'Repositories' } satisfies Trail },
  },
  {
    path: 'repositories/:repositoryId',
    component: RepositoryPage,
    canActivate: [sessionGuard],
    data: { trail: { record: { param: 'repositoryId', path: 'repositories' } } satisfies Trail },
  },
];
