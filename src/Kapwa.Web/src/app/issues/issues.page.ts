import { HttpErrorResponse } from '@angular/common/http';
import { Component, computed, inject, linkedSignal, signal } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideX } from '@ng-icons/lucide';
import { HlmAlert } from '@spartan-ng/helm/alert';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmCheckbox } from '@spartan-ng/helm/checkbox';
import { HlmDropdownMenuImports } from '@spartan-ng/helm/dropdown-menu';
import { HlmTableImports } from '@spartan-ng/helm/table';
import { HlmToggleGroupImports } from '@spartan-ng/helm/toggle-group';
import { Observable, catchError, distinctUntilChanged, map, of, switchMap } from 'rxjs';
import { ApiService } from '../core/api.service';
import { EditService, writeMessage } from '../core/edit.service';
import { FacetFilter, FacetOption } from '../core/facet-filter';
import { ListEmpty, ListPager, ListSearch } from '../core/list-chrome';
import { createListController } from '../core/list-controller';
import { ListQuerySpec, listQueryParams } from '../core/list-query';
import { IssueListResult, IssueView } from '../core/models';
import { Toasts } from '../core/toasts';
import { RowMenu } from '../edit/row-menu';
import { issueKindLabels, issueProblem, issueRecord } from './issue-words';

export const issuesPageSize = 50;

type IssueState = 'open' | 'dismissed';

// The list sends no counts, so the options show none.
const kindOptions: FacetOption[] = Object.entries(issueKindLabels).map(([value, label]) => ({
  value,
  label,
  count: null,
}));

// The server sorts the issues itself, so the one sort is never written to the address.
const querySpec: ListQuerySpec<'kind', never> = {
  sorts: ['kind'],
  defaultSort: 'kind',
  defaultDir: 'asc',
  facets: { kind: Object.keys(issueKindLabels) },
  filters: {},
};

type Loaded = { result: IssueListResult; failed: false; dismissed: boolean } | { result: null; failed: true };

type IssueAction = 'dismiss' | 'restore' | 'make-private';

/** What each action sends, and what a toast says when it worked, for so many issues, or was refused. */
const issueActions: Record<IssueAction, { send: (edit: EditService, issues: IssueView[]) => Observable<void>; done: (count: number) => string; failed: string }> = {
  dismiss: {
    send: (edit, issues) => edit.dismissIssues(issues.map(({ key, fingerprint }) => ({ key, fingerprint }))),
    done: (count) => `${counted(count)} dismissed`,
    failed: 'Could not dismiss',
  },
  restore: {
    send: (edit, issues) => edit.restoreIssues(issues.map((issue) => issue.key)),
    done: (count) => `${counted(count)} restored`,
    failed: 'Could not restore',
  },
  'make-private': {
    send: (edit, issues) => edit.makeIssueRecordsPrivate(issues.map((issue) => issue.key)),
    // Several issues can share a record, so records are not counted.
    done: (count) => (count === 1 ? 'Made private' : `Made private: ${count} issues' records`),
    failed: 'Could not make private',
  },
};

function counted(count: number): string {
  return `${count} ${count === 1 ? 'issue' : 'issues'}`;
}

/**
 * Lists the open or the dismissed issues as a searchable, filterable, paged table, and acts on one issue from its row's
 * menu or on several ticked ones at once.
 */
@Component({
  imports: [
    FacetFilter,
    HlmAlert,
    HlmButton,
    HlmCheckbox,
    HlmDropdownMenuImports,
    HlmTableImports,
    HlmToggleGroupImports,
    ListEmpty,
    ListPager,
    ListSearch,
    NgIcon,
    RouterLink,
    RowMenu,
  ],
  providers: [provideIcons({ lucideX })],
  template: `
    @let q = ctrl.query();
    <header class="mb-4">
      <h1 class="text-2xl font-semibold">Issues</h1>
    </header>

    <div role="toolbar" aria-label="Search and filter issues" class="flex flex-wrap items-center gap-2">
      <app-list-search
        inputId="issues-search"
        placeholder="Search issues…"
        ariaLabel="Search issues by record and person"
        [value]="ctrl.searchText()"
        (valueChange)="ctrl.typed($event)"
        (apply)="ctrl.applySearch()"
        (clear)="ctrl.clearSearch()"
      />
      <app-facet-filter label="Kind" [options]="kindOptions" [picked]="q.facets['kind'] ?? []" (pickedChange)="ctrl.setFacet('kind', $event)" />
      @if (ctrl.narrowed()) {
        <button hlmBtn variant="ghost" size="sm" type="button" (click)="ctrl.reset()">Reset<ng-icon name="lucideX" /></button>
      }
      <hlm-toggle-group
        class="ms-auto"
        type="single"
        variant="outline"
        size="sm"
        [nullable]="false"
        [value]="issueState()"
        (valueChange)="show($any($event))"
        aria-label="Which issues to show"
      >
        <button hlmToggleGroupItem type="button" value="open">Open</button>
        <button hlmToggleGroupItem type="button" value="dismissed">Dismissed</button>
      </hlm-toggle-group>
    </div>

    @let state = loaded();
    @if (state?.failed) {
      <div hlmAlert variant="destructive" class="mt-4">Could not load the issues. Try again.</div>
    } @else if (state?.result; as list) {
      @if (list.total === 0) {
        <app-list-empty
          [narrowed]="ctrl.narrowed()"
          plural="issues"
          [none]="issueState() === 'dismissed' ? 'No dismissed issues.' : 'No issues.'"
          (reset)="ctrl.reset()"
        />
      } @else {
        @if (ticked().length; as count) {
          <div class="selection-bar mt-4 flex flex-wrap items-center gap-2">
            <span class="text-sm font-medium" aria-live="polite">{{ count }} selected</span>
            @if (dismissedShown()) {
              <button hlmBtn variant="outline" size="sm" type="button" [disabled]="busy()" (click)="act('restore', ticked())">Restore</button>
            } @else {
              <button
                hlmBtn
                variant="outline"
                size="sm"
                type="button"
                [disabled]="busy() || !allCanBePrivate()"
                (click)="act('make-private', ticked())"
              >
                Make private
              </button>
              <button hlmBtn variant="outline" size="sm" type="button" [disabled]="busy()" (click)="act('dismiss', ticked())">Dismiss</button>
            }
          </div>
        }
        <div hlmTableContainer class="issues mt-4 rounded-md border">
          <table hlmTable>
            <thead hlmTHead>
              <tr hlmTr>
                <th hlmTh scope="col" class="w-8">
                  <hlm-checkbox
                    aria-label="Select all issues on this page"
                    [checked]="allTicked()"
                    [indeterminate]="ticked().length > 0 && !allTicked()"
                    (checkedChange)="tickAll($event)"
                  />
                </th>
                <th hlmTh scope="col">Problem</th>
                <th hlmTh scope="col">Record</th>
                <th hlmTh scope="col" class="w-8"><span class="sr-only">Actions</span></th>
              </tr>
            </thead>
            <tbody hlmTBody>
              @for (issue of list.results; track issue.key) {
                @let record = recordOf(issue);
                @let problem = problemOf(issue);
                <tr hlmTr [attr.data-state]="selection().has(issue.key) ? 'selected' : null">
                  <td hlmTd>
                    <hlm-checkbox
                      [aria-label]="problem + ', ' + record.text"
                      [checked]="selection().has(issue.key)"
                      (checkedChange)="tick(issue.key, $event)"
                    />
                  </td>
                  <td hlmTd class="whitespace-normal">{{ problem }}</td>
                  <td hlmTd class="whitespace-normal">
                    <a class="font-medium no-underline hover:underline" [routerLink]="[record.path, issue.record.id]">{{ record.text }}</a>
                  </td>
                  <td hlmTd class="text-end">
                    <app-row-menu [label]="'Actions for ' + problem + ', ' + record.text" [menu]="actions" [data]="{ $implicit: issue }" />
                  </td>
                </tr>
              }
            </tbody>
          </table>
        </div>
        <app-list-pager
          [page]="list.page"
          [pageSize]="list.pageSize"
          [total]="list.total"
          singular="issue"
          plural="issues"
          (pageChange)="ctrl.goToPage($event)"
        />
      }
    }

    <ng-template #actions let-issue>
      <hlm-dropdown-menu>
        @if (dismissedShown()) {
          <button hlmDropdownMenuItem type="button" [disabled]="busy()" (triggered)="act('restore', [issue])">Restore</button>
        } @else {
          @if (issue.canMakePrivate) {
            <button hlmDropdownMenuItem type="button" [disabled]="busy()" (triggered)="act('make-private', [issue])">Make private</button>
          }
          <button hlmDropdownMenuItem type="button" [disabled]="busy()" (triggered)="act('dismiss', [issue])">Dismiss</button>
        }
      </hlm-dropdown-menu>
    </ng-template>
  `,
})
export class IssuesPage {
  private readonly api = inject(ApiService);
  private readonly edit = inject(EditService);
  private readonly toasts = inject(Toasts);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);

  protected readonly kindOptions = kindOptions;
  protected readonly problemOf = issueProblem;
  protected readonly recordOf = issueRecord;

  private readonly params = toSignal(this.route.queryParamMap, {
    initialValue: this.route.snapshot.queryParamMap,
  });

  /** Which list is shown. It is no filter: clearing the search and the filters stays on it. */
  protected readonly issueState = computed<IssueState>(() => (this.params().get('state') === 'dismissed' ? 'dismissed' : 'open'));

  protected readonly ctrl = createListController<'kind', never, never>({
    spec: querySpec,
    filterKinds: [],
    columns: [],
    defaultColumns: [],
    // No column can be hidden, so nothing is ever stored under this.
    columnsStorageKey: 'kapwa.issues.columns',
    pageSize: issuesPageSize,
    extraParams: () => stateParams(this.issueState()),
  });

  /** Bumped after an action, so the list is read again. */
  private readonly acted = signal(0);

  protected readonly loaded = toSignal(
    toObservable(
      computed(() => ({
        params: { ...this.ctrl.requestParams(), ...stateParams(this.issueState()) },
        acted: this.acted(),
      })),
    ).pipe(
      distinctUntilChanged((a, b) => JSON.stringify(a) === JSON.stringify(b)),
      switchMap(({ params }) =>
        this.api.listIssues(params).pipe(
          map((result): Loaded => ({
            result,
            failed: false,
            dismissed: params['state'] === 'dismissed',
          })),
          catchError(() => of<Loaded>({ result: null, failed: true })),
        ),
      ),
    ),
  );

  private readonly issues = computed<IssueView[]>(() => this.loaded()?.result?.results ?? []);

  /**
   * Whether the rows on screen are dismissed issues. It follows the list as loaded, since the rows of the other list
   * stay until the one just picked arrives.
   */
  protected readonly dismissedShown = computed(() => {
    const loaded = this.loaded();
    return loaded?.failed === false && loaded.dismissed;
  });

  /** The keys of the ticked rows, none each time the list loads. */
  protected readonly selection = linkedSignal<Loaded | undefined, ReadonlySet<string>>({
    source: () => this.loaded(),
    computation: () => new Set<string>(),
  });

  /** Whether an action is on its way, until it is refused or the list it changed has loaded. */
  protected readonly busy = linkedSignal<Loaded | undefined, boolean>({
    source: () => this.loaded(),
    computation: () => false,
  });

  protected readonly ticked = computed(() => this.issues().filter((issue) => this.selection().has(issue.key)));
  protected readonly allTicked = computed(() => this.issues().length > 0 && this.ticked().length === this.issues().length);
  protected readonly allCanBePrivate = computed(() => this.ticked().every((issue) => issue.canMakePrivate));

  protected tick(key: string, on: boolean): void {
    const next = new Set(this.selection());
    if (on) {
      next.add(key);
    } else {
      next.delete(key);
    }
    this.selection.set(next);
  }

  protected tickAll(on: boolean): void {
    this.selection.set(new Set(on ? this.issues().map((issue) => issue.key) : []));
  }

  /**
   * Acts on the issues and reads the list again. A refusal is said in a toast and leaves the ticks as they are, unless an
   * issue changed since it was read: the list is then read again, to show what it says now.
   */
  protected act(action: IssueAction, issues: IssueView[]): void {
    const { send, done, failed } = issueActions[action];
    this.busy.set(true);
    send(this.edit, issues).subscribe({
      next: () => {
        this.toasts.success(done(issues.length));
        this.acted.update((n) => n + 1);
      },
      error: (error: unknown) => {
        this.toasts.error(failed, writeMessage(error));
        if (error instanceof HttpErrorResponse && error.error?.code === 'issue_changed') {
          this.acted.update((n) => n + 1);
        } else {
          this.busy.set(false);
        }
      },
    });
  }

  /** Shows the other list from its first page, keeping the search and the filters. */
  protected show(state: IssueState): void {
    const query = listQueryParams({ ...this.ctrl.query(), page: 1 }, querySpec);
    void this.router.navigate([], {
      relativeTo: this.route,
      queryParams: { ...query, ...stateParams(state) },
      replaceUrl: true,
    });
  }
}

function stateParams(state: IssueState): Record<string, string> {
  return state === 'dismissed' ? { state } : {};
}
