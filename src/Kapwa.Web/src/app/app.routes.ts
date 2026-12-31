import { Routes } from '@angular/router';
import { Trail } from './core/trail';
import { adminGuard, editGuard, fullReadGuard, readGuard, signInGuard, signedInGuard } from './core/session.guard';
import { unsavedChangesGuard } from './core/unsaved-changes.guard';
import { NotFoundPage } from './core/not-found.page';
import { WaitingPage } from './core/waiting.page';

// Only the pages that say why there is nothing to see load with the app. Every other page loads when it is first opened, which
// keeps the app within the size limits in angular.json. The citation screen is a workspace, the scan beside the form, so it
// takes the whole width.
const citationPage = () => import('./citations/citation.page').then((m) => m.CitationPage);

const pages: Routes = [
  { path: 'waiting', component: WaitingPage },
  {
    path: 'sign-in',
    loadComponent: () => import('./core/sign-in.page').then((m) => m.SignInPage),
    canActivate: [signInGuard],
    data: { trail: { page: 'Sign in' } satisfies Trail },
  },
  {
    path: '',
    pathMatch: 'full',
    loadComponent: () => import('./home/home.page').then((m) => m.HomePage),
    canActivate: [readGuard],
    data: { wide: true },
  },
  {
    path: 'persons',
    loadComponent: () => import('./persons/people.page').then((m) => m.PeoplePage),
    canActivate: [readGuard],
  },
  {
    path: 'persons/:personId',
    loadComponent: () => import('./persons/person.page').then((m) => m.PersonPage),
    canActivate: [readGuard],
    data: { trail: { record: 'personId' } satisfies Trail },
  },
  {
    path: 'persons/:personId/tree',
    loadComponent: () => import('./tree/tree.page').then((m) => m.TreePage),
    canActivate: [readGuard],
    data: { trail: { record: 'personId', view: 'Tree' } satisfies Trail, wide: true },
  },
  {
    path: 'persons/:personId/map',
    loadComponent: () => import('./persons/person-map.page').then((m) => m.PersonMapPage),
    canActivate: [readGuard],
    data: { trail: { record: 'personId', view: 'Map' } satisfies Trail, wide: true },
  },
  {
    path: 'persons/:personId/merge',
    loadComponent: () => import('./persons/merge-person.page').then((m) => m.MergePersonPage),
    canActivate: [editGuard],
    data: { trail: { record: 'personId', view: 'Merge' } satisfies Trail },
  },
  {
    path: 'persons/:personId/relationship',
    loadComponent: () => import('./persons/relationship.page').then((m) => m.RelationshipPage),
    canActivate: [readGuard],
    data: { trail: { record: 'personId', view: 'Relationship' } satisfies Trail },
  },
  {
    path: 'citations',
    loadComponent: () => import('./citations/citations.page').then((m) => m.CitationsPage),
    canActivate: [readGuard],
  },
  {
    path: 'citations/new',
    loadComponent: citationPage,
    canActivate: [editGuard],
    data: { trail: { page: 'New citation' } satisfies Trail, wide: true },
  },
  {
    path: 'citations/:citationId',
    loadComponent: citationPage,
    canActivate: [readGuard],
    data: { trail: { record: 'citationId' } satisfies Trail, wide: true },
  },
  {
    path: 'places',
    loadComponent: () => import('./places/places.page').then((m) => m.PlacesPage),
    canActivate: [readGuard],
  },
  // Before the place's own page, whose path it matches too.
  {
    path: 'places/map',
    loadComponent: () => import('./places/places-map.page').then((m) => m.PlacesMapPage),
    canActivate: [readGuard],
    data: { trail: { page: 'Places map' } satisfies Trail, wide: true },
  },
  {
    path: 'places/:placeId',
    loadComponent: () => import('./places/place.page').then((m) => m.PlacePage),
    canActivate: [readGuard],
    data: { trail: { record: 'placeId' } satisfies Trail },
  },
  {
    path: 'sources',
    loadComponent: () => import('./sources/sources.page').then((m) => m.SourcesPage),
    canActivate: [readGuard],
  },
  {
    path: 'sources/:sourceId',
    loadComponent: () => import('./sources/source.page').then((m) => m.SourcePage),
    canActivate: [readGuard],
    data: { trail: { record: 'sourceId' } satisfies Trail },
  },
  {
    path: 'repositories',
    loadComponent: () => import('./repositories/repositories.page').then((m) => m.RepositoriesPage),
    canActivate: [readGuard],
  },
  {
    path: 'repositories/:repositoryId',
    loadComponent: () => import('./repositories/repository.page').then((m) => m.RepositoryPage),
    canActivate: [readGuard],
    data: { trail: { record: 'repositoryId' } satisfies Trail },
  },
  {
    path: 'memos',
    loadComponent: () => import('./memos/memos.page').then((m) => m.MemosPage),
    canActivate: [readGuard],
  },
  {
    path: 'memos/:memoId',
    loadComponent: () => import('./memos/memo.page').then((m) => m.MemoPage),
    canActivate: [readGuard],
    data: { trail: { record: 'memoId' } satisfies Trail },
  },
  {
    path: 'issues',
    loadComponent: () => import('./issues/issues.page').then((m) => m.IssuesPage),
    canActivate: [fullReadGuard],
  },
  {
    path: 'files',
    loadComponent: () => import('./files/files.page').then((m) => m.FilesPage),
    canActivate: [readGuard],
  },
  {
    path: 'preferences',
    loadComponent: () => import('./preferences/preferences.page').then((m) => m.PreferencesPage),
    canActivate: [signedInGuard],
    data: { trail: { page: 'Preferences' } satisfies Trail },
  },
  {
    path: 'admin/users',
    loadComponent: () => import('./admin/users.page').then((m) => m.UsersPage),
    canActivate: [adminGuard],
    data: { trail: { page: 'Users' } satisfies Trail },
  },
  {
    path: 'admin/access',
    loadComponent: () => import('./admin/access.page').then((m) => m.AccessPage),
    canActivate: [adminGuard],
    data: { trail: { page: 'Access' } satisfies Trail },
  },
  {
    path: 'admin/system',
    loadComponent: () => import('./admin/system.page').then((m) => m.SystemPage),
    canActivate: [adminGuard],
    data: { trail: { page: 'System' } satisfies Trail },
  },
  { path: 'admin/public-access', redirectTo: 'admin/access' },
  { path: 'signed-out', redirectTo: 'sign-in' },
  // Matches every other address, so it stays last. The guard loads the session, without which there is no sidebar.
  { path: '**', component: NotFoundPage, canActivate: [readGuard], data: { trail: { page: 'Page not found' } satisfies Trail } },
];

/** The pages, each one asking before it is left with something unsaved. A redirect shows no page to leave. */
export const routes: Routes = pages.map((route) =>
  route.redirectTo === undefined ? { ...route, canDeactivate: [unsavedChangesGuard] } : route,
);
