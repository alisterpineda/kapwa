import { DatePipe } from '@angular/common';
import { Component, computed, inject, linkedSignal } from '@angular/core';
import { Router } from '@angular/router';
import { HlmNativeSelect, HlmNativeSelectImports } from '@spartan-ng/helm/native-select';
import { HlmTableImports } from '@spartan-ng/helm/table';
import { ApiService } from '../core/api.service';
import { EditService, writeMessage } from '../core/edit.service';
import { FacetFilter, FacetOption } from '../core/facet-filter';
import { ColumnsMenu, ListEmpty, ListPager, ListSearch, ResetFilters, SortHeader } from '../core/list-chrome';
import { ListControllerColumn, createListController } from '../core/list-controller';
import { ListFailed } from '../core/list-failed';
import { createListLoader } from '../core/list-loader';
import { ListQuerySpec } from '../core/list-query';
import { TreePersonView, UserTableItem } from '../core/models';
import { Role, roleLabels, SessionService } from '../core/session.service';
import { Toasts } from '../core/toasts';
import { personOfHit } from '../persons/person-lines';
import { PersonSlot } from '../persons/person-slot';

/** How many users a page of the list holds. */
export const usersPageSize = 50;

/** Where the columns an admin chose are kept between visits, in this browser. */
export const usersColumnsKey = 'kapwa.users.columns';

/** The roles an admin can give, most access first, with what each is called. */
const roles = (['admin', 'editor', 'viewer', 'guest', 'none'] as const).map((value) => ({ value, label: roleLabels[value] }));

type SortKey = 'name' | 'role' | 'created';
type ColumnKey = 'role' | 'person' | 'created';

const querySpec: ListQuerySpec<SortKey, never> = {
  sorts: ['name', 'role', 'created'],
  defaultSort: 'created',
  defaultDir: 'desc',
  facets: { role: roles.map((r) => r.value) },
  filters: {},
};

const columns: ListControllerColumn<ColumnKey, SortKey>[] = [
  { key: 'role', label: 'Role', sort: 'role' },
  { key: 'person', label: 'Person', sort: null },
  { key: 'created', label: 'Created', sort: 'created' },
];

const defaultColumns: readonly ColumnKey[] = ['role', 'person', 'created'];

/**
 * The users who have signed in as a searchable, sortable, paged table, with each one's role, which an admin changes
 * here unless roles come from groups, and the person in the tree each one is, which an admin always can change.
 */
@Component({
  imports: [
    ColumnsMenu,
    DatePipe,
    FacetFilter,
    HlmNativeSelectImports,
    HlmTableImports,
    ListEmpty,
    ListFailed,
    ListPager,
    ListSearch,
    PersonSlot,
    ResetFilters,
    SortHeader,
  ],
  template: `
    @let q = ctrl.query();
    <h1 class="mb-4 text-2xl font-semibold">Users</h1>
    @if (rolesFromGroups()) {
      <p class="text-muted-foreground mb-4">Roles come from the identity provider's groups, so they are set there and shown here as they are.</p>
    }

    <div role="toolbar" aria-label="Search and filter users" class="flex flex-wrap items-center gap-2">
      <app-list-search
        inputId="users-search"
        placeholder="Search by name…"
        ariaLabel="Search users by name"
        [value]="ctrl.searchText()"
        (valueChange)="ctrl.typed($event)"
        (apply)="ctrl.applySearch()"
        (clear)="ctrl.clearSearch()"
      />
      <app-facet-filter label="Role" [options]="roleOptions()" [picked]="q.facets['role'] ?? []" (pickedChange)="ctrl.setFacet('role', $event)" />
      <app-reset-filters [shown]="ctrl.narrowed()" (reset)="ctrl.reset()" />
      <app-columns-menu
        class="ms-auto"
        [columns]="ctrl.availableColumns()"
        [shown]="ctrl.shown()"
        (toggle)="ctrl.toggleColumn($any($event))"
        (resetToDefault)="ctrl.resetColumns()"
      />
    </div>

    @let state = loaded();
    @if (state?.failed) {
      <app-list-failed class="mt-4" what="the users" (again)="list.reload()" />
    } @else if (state?.result; as list) {
      @if (list.total === 0) {
        <app-list-empty [narrowed]="ctrl.narrowed()" plural="users" (reset)="ctrl.reset()" />
      } @else {
        <div hlmTableContainer class="users mt-4 rounded-md border">
          <table hlmTable>
            <thead hlmTHead>
              <tr hlmTr>
                <th hlmTh scope="col" [attr.aria-sort]="ctrl.ariaSort('name')">
                  <app-sort-header label="Name" [active]="q.sort === 'name'" [dir]="q.dir" (sorted)="ctrl.sortBy('name')" />
                </th>
                @for (column of ctrl.shownColumns(); track column.key) {
                  <th hlmTh scope="col" [attr.aria-sort]="column.sort ? ctrl.ariaSort(column.sort) : null">
                    @if (column.sort; as sort) {
                      <app-sort-header [label]="column.label" [active]="q.sort === sort" [dir]="q.dir" (sorted)="ctrl.sortBy(sort)" />
                    } @else {
                      {{ column.label }}
                    }
                  </th>
                }
              </tr>
            </thead>
            <tbody hlmTBody>
              @for (user of users(); track user.id) {
                <tr hlmTr>
                  <td hlmTd class="font-medium whitespace-normal">{{ user.userName }}</td>
                  @for (column of ctrl.shownColumns(); track column.key) {
                    <td hlmTd>
                      @switch (column.key) {
                        @case ('role') {
                          @if (list.rolesFromGroups) {
                            {{ roleLabel(user.role) }}
                          } @else {
                            <hlm-native-select
                              class="w-40"
                              [selectId]="'role-' + user.id"
                              [attr.aria-label]="'Role of ' + user.userName"
                              [value]="user.role"
                              #picker="hlmNativeSelect"
                              (valueChange)="setRole(user, $any($event), picker)"
                            >
                              @for (role of roles; track role.value) {
                                <option hlmNativeSelectOption [value]="role.value" [selected]="role.value === user.role">{{ role.label }}</option>
                              }
                            </hlm-native-select>
                          }
                        }
                        @case ('person') {
                          <app-person-slot
                            compact
                            clearable
                            class="w-56"
                            [label]="'Person of ' + user.userName"
                            [person]="user.person"
                            (picked)="setPerson(user, personOfHit($event.hit!))"
                            (cleared)="setPerson(user, null)"
                          />
                        }
                        @case ('created') {
                          <span class="text-muted-foreground">{{ user.createdAt | date: 'mediumDate' }}</span>
                        }
                      }
                    </td>
                  }
                </tr>
              }
            </tbody>
          </table>
        </div>
        <app-list-pager [page]="list.page" [pageSize]="list.pageSize" [total]="list.total" singular="user" plural="users" (pageChange)="ctrl.goToPage($event)" />
      }
    }
  `,
})
export class UsersPage {
  private readonly api = inject(ApiService);
  private readonly edit = inject(EditService);
  private readonly session = inject(SessionService);
  private readonly router = inject(Router);
  private readonly toasts = inject(Toasts);

  protected readonly roles = roles;
  protected readonly personOfHit = personOfHit;

  protected readonly ctrl = createListController<SortKey, never, ColumnKey>({
    spec: querySpec,
    filterKinds: [],
    columns,
    defaultColumns,
    columnsStorageKey: usersColumnsKey,
    pageSize: usersPageSize,
  });

  protected readonly list = createListLoader({
    params: this.ctrl.requestParams,
    load: (params) => this.api.listUsers(params),
  });
  protected readonly loaded = this.list.loaded;

  /** The users of this page as loaded, with each role and person changed here since. */
  protected readonly users = linkedSignal<UserTableItem[]>(() => this.loaded()?.result?.results ?? []);

  /** Whether the identity provider's groups set the roles, as the list says. */
  protected readonly rolesFromGroups = computed(() => this.loaded()?.result?.rolesFromGroups ?? false);

  protected readonly roleOptions = computed<FacetOption[]>(() => {
    const counts = this.loaded()?.result?.facets.role;
    return roles.map((r) => ({ value: r.value, label: r.label, count: counts?.[r.value] ?? null }));
  });

  protected roleLabel(role: Role): string {
    return roleLabels[role];
  }

  protected setRole(user: UserTableItem, role: Role, picker: HlmNativeSelect): void {
    this.edit.setUserRole(user.id, role).subscribe({
      next: () => {
        this.users.update((all) => all.map((u) => (u.id === user.id ? { ...u, role } : u)));
        // An admin who gave up their own admin role may no longer be here; the start page's guard loads the new role.
        if (user.id === this.session.user()?.userId && role !== 'admin') {
          this.session.forget();
          void this.router.navigateByUrl('/');
        } else {
          // The page, its order and the role counts follow the role.
          this.list.reload();
        }
      },
      error: (error: unknown) => {
        this.toasts.error(`Could not change ${user.userName}'s role`, writeMessage(error));
        // The picker goes back to the role the user still has, which an earlier change may have set since.
        picker.writeValue(this.users().find((u) => u.id === user.id)?.role ?? user.role);
      },
    });
  }

  /** Saves who the user is as soon as it is chosen, or with null that they are nobody. */
  protected setPerson(user: UserTableItem, person: TreePersonView | null): void {
    this.edit.setUserPerson(user.id, person?.personId ?? null).subscribe({
      next: () => {
        this.users.update((all) => all.map((u) => (u.id === user.id ? { ...u, person } : u)));
        if (user.id === this.session.user()?.userId) {
          this.session.setPerson(person?.personId ?? null);
        }
        this.list.reload();
      },
      error: (error: unknown) => this.toasts.error(`Could not change ${user.userName}'s person`, writeMessage(error)),
    });
  }
}
