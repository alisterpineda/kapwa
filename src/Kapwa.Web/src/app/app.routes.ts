import { Routes } from '@angular/router';
import { Trail } from './core/trail';
import { SignedOutPage } from './core/signed-out.page';
import { sessionGuard } from './core/session.guard';
import { CitationPage } from './citations/citation.page';
import { NewEntryPage } from './citations/new-entry.page';
import { SearchPage } from './search/search.page';
import { PedigreePage } from './pedigree/pedigree.page';
import { NewPersonPage } from './persons/new-person.page';
import { PersonPage } from './persons/person.page';
import { PlacePage } from './places/place.page';
import { PlacesPage } from './places/places.page';

export const routes: Routes = [
  { path: 'signed-out', component: SignedOutPage },
  { path: '', pathMatch: 'full', component: SearchPage, canActivate: [sessionGuard] },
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
    path: 'citations/new',
    component: NewEntryPage,
    canActivate: [sessionGuard],
    data: { trail: { page: 'New entry' } satisfies Trail },
  },
  {
    path: 'citations/:citationId',
    component: CitationPage,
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
];
