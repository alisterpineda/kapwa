import { Routes } from '@angular/router';
import { Trail } from './core/trail';
import { SignedOutPage } from './core/signed-out.page';
import { sessionGuard } from './core/session.guard';
import { SearchPage } from './search/search.page';
import { PedigreePage } from './pedigree/pedigree.page';
import { EntriesPage } from './citations/entries.page';
import { NewPersonPage } from './persons/new-person.page';
import { PeoplePage } from './persons/people.page';
import { PersonPage } from './persons/person.page';
import { PlacePage } from './places/place.page';
import { PlacesPage } from './places/places.page';
import { SourcePage } from './sources/source.page';
import { SourcesPage } from './sources/sources.page';

const entryPage = () => import('./entry/entry.page').then((m) => m.EntryPage);

export const routes: Routes = [
  { path: 'signed-out', component: SignedOutPage },
  { path: '', pathMatch: 'full', component: SearchPage, canActivate: [sessionGuard] },
  {
    path: 'persons',
    component: PeoplePage,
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
    component: EntriesPage,
    canActivate: [sessionGuard],
    data: { trail: { page: 'Entries' } satisfies Trail },
  },
  {
    path: 'citations/new',
    loadComponent: entryPage,
    canActivate: [sessionGuard],
    data: { trail: { page: 'New entry' } satisfies Trail },
  },
  {
    path: 'citations/:citationId',
    loadComponent: entryPage,
    canActivate: [sessionGuard],
    data: { trail: { record: { param: 'citationId', path: 'citations' } } satisfies Trail },
  },
  {
    path: 'places',
    component: PlacesPage,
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
    component: SourcesPage,
    canActivate: [sessionGuard],
    data: { trail: { page: 'Sources' } satisfies Trail },
  },
  {
    path: 'sources/:sourceId',
    component: SourcePage,
    canActivate: [sessionGuard],
    data: { trail: { record: { param: 'sourceId', path: 'sources' } } satisfies Trail },
  },
];
