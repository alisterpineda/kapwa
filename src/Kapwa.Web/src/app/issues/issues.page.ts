import { DatePipe } from '@angular/common';
import { Component, computed, effect, inject, linkedSignal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideX } from '@ng-icons/lucide';
import { HlmBadge } from '@spartan-ng/helm/badge';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmCheckbox } from '@spartan-ng/helm/checkbox';
import { HlmDropdownMenuImports } from '@spartan-ng/helm/dropdown-menu';
import { HlmTableImports } from '@spartan-ng/helm/table';
import { HlmToggleGroupImports } from '@spartan-ng/helm/toggle-group';
import { Observable } from 'rxjs';
import { ApiService } from '../core/api.service';
import { countText } from '../core/counts';
import { EditService, writeMessage } from '../core/edit.service';
import { FacetFilter, FacetOption } from '../core/facet-filter';
import { IssueUpdates } from '../core/issue-updates';
import { ListEmpty, ListPager, ListSearch } from '../core/list-chrome';
import { createListController } from '../core/list-controller';
import { ListFailed } from '../core/list-failed';
import { LoadedList, createListLoader } from '../core/list-loader';
import { ListQuerySpec, listQueryParams } from '../core/list-query';
import { IssueListResult, IssueView } from '../core/models';
import { segmentedItem, segmentedTrack } from '../core/segmented';
import { serverCode } from '../core/server-message';
import { SessionService } from '../core/session.service';
import { Toasts } from '../core/toasts';
import { RowMenu } from '../edit/row-menu';
import { issueCategoryLabels, issueKindLabels, issueProblem, issueRecord } from './issue-words';

export const issuesPageSize = 50;

type IssueState = 'open' | 'dismissed';

// The list sends no counts, so the options show none.
const optionsOf = (labels: Record<string, string>): FacetOption[] =>
  Object.entries(labels).map(([value, label]) => ({ value, label, count: null }));
const categoryOptions = optionsOf(issueCategoryLabels);
const kindOptions = optionsOf(issueKindLabels);

// The server sorts the issues itself, so the one sort is never written to the address.
const querySpec: ListQuerySpec<'kind', never> = {
  sorts: ['kind'],
  defaultSort: 'kind',
  defaultDir: 'asc',
  facets: { category: Object.keys(issueCategoryLabels), kind: Object.keys(issueKindLabels) },
  filters: {},
};

type IssueAction = 'dismiss' | 'restore' | 'make-private';

/** What each action sends, and what a toast says when it worked, for how many of the issues sent, or did nothing. */
const issueActions: Record<
  IssueAction,
  {
    send: (edit: EditService, issues: IssueView[]) => Observable<{ count: number }>;
    done: (count: number, sent: number) => string;
    failed: string;
  }
> = {
  dismiss: {
    send: (edit, issues) => edit.dismissIssues(issues.map(({ key, fingerprint }) => ({ key, fingerprint }))),
    done: (count, sent) => `${counted(count, sent)} dismissed`,
    failed: 'Could not dismiss',
  },
  restore: {
    send: (edit, issues) => edit.restoreIssues(issues.map((issue) => issue.key)),
    done: (count, sent) => `${counted(count, sent)} restored`,
    failed: 'Could not restore',
  },
  'make-private': {
    send: (edit, issues) => edit.makeIssueRecordsPrivate(issues.map((issue) => issue.key)),
    // Several issues can share a record, so records are not counted.
    done: (count, sent) => (sent === 1 ? 'Made private' : `Made private: records of ${counted(count, sent)}`),
    failed: 'Could not make private',
  },
};

/** "2 issues", or "1 of 2 issues" when the server passed over some that were no longer issues. */
function counted(count: number, sent: number): string {
  return count === sent ? countText(count, 'issue') : `${count} of ${countText(sent, 'issue')}`;
}

/**
 * Lists the open or the dismissed issues as a searchable, filterable, paged table. Whoever may edit acts on one issue
 * from its row's menu or on several ticked ones at once; a viewer only reads. It reads the list again when the issues
 * change, and says when the tree was last checked.
 */
@Component({
  imports: [
    DatePipe,
    FacetFilter,
    HlmBadge,
    HlmButton,
    HlmCheckbox,
    HlmDropdownMenuImports,
    HlmTableImports,
    HlmToggleGroupImports,
    ListEmpty,
    ListFailed,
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
      @if (loaded()?.result; as list) {
        <p class="text-sm text-muted-foreground">
          @if (list.checkedAt) {
            Last checked {{ list.checkedAt | date: 'medium' }}
          } @else {
            Not checked yet.
          }
        </p>
      }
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
      <app-facet-filter
        label="Category"
        [options]="categoryOptions"
        [picked]="q.facets['category'] ?? []"
        (pickedChange)="ctrl.setFacet('category', $event)"
      />
      <app-facet-filter label="Kind" [options]="kindOptions" [picked]="q.facets['kind'] ?? []" (pickedChange)="ctrl.setFacet('kind', $event)" />
      @if (ctrl.narrowed()) {
        <button hlmBtn variant="ghost" size="sm" type="button" (click)="ctrl.reset()">Reset<ng-icon name="lucideX" /></button>
      }
      <hlm-toggle-group
        class="ms-auto"
        [class]="segmentedTrack"
        type="single"
        size="sm"
        spacing="0.5"
        [nullable]="false"
        [value]="issueState()"
        (valueChange)="show($any($event))"
        aria-label="Which issues to show"
      >
        <button hlmToggleGroupItem [class]="segmentedItem" type="button" value="open">Open</button>
        <button hlmToggleGroupItem [class]="segmentedItem" type="button" value="dismissed">Dismissed</button>
      </hlm-toggle-group>
    </div>

    @let state = loaded();
    @if (state?.failed) {
      <app-list-failed class="mt-4" what="the issues" (again)="list.reload()" />
    } @else if (state?.result; as list) {
      @if (list.total === 0) {
        <app-list-empty
          [narrowed]="ctrl.narrowed()"
          plural="issues"
          [none]="issueState() === 'dismissed' ? 'No dismissed issues.' : 'No issues.'"
          (reset)="ctrl.reset()"
        />
      } @else {
        @if (session.canEdit() && ticked().length; as count) {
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
                @if (session.canEdit()) {
                  <th hlmTh scope="col" class="w-8">
                    <hlm-checkbox
                      aria-label="Select all issues on this page"
                      [checked]="allTicked()"
                      [indeterminate]="ticked().length > 0 && !allTicked()"
                      (checkedChange)="tickAll($event)"
                    />
                  </th>
                }
                <th hlmTh scope="col">Category</th>
                <th hlmTh scope="col">Problem</th>
                <th hlmTh scope="col">Record</th>
                @if (session.canEdit()) {
                  <th hlmTh scope="col" class="w-8"><span class="sr-only">Actions</span></th>
                }
              </tr>
            </thead>
            <tbody hlmTBody>
              @for (issue of list.results; track issue.key) {
                @let record = recordOf(issue);
                @let problem = problemOf(issue);
                <tr hlmTr [attr.data-state]="selection().has(issue.key) ? 'selected' : null">
                  @if (session.canEdit()) {
                    <td hlmTd>
                      <hlm-checkbox
                        [aria-label]="problem + ', ' + record.text"
                        [checked]="selection().has(issue.key)"
                        (checkedChange)="tick(issue.key, $event)"
                      />
                    </td>
                  }
                  <td hlmTd><span hlmBadge variant="outline">{{ categoryLabels[issue.category] }}</span></td>
                  <td hlmTd class="whitespace-normal">{{ problem }}</td>
                  <td hlmTd class="whitespace-normal">
                    <a class="font-medium no-underline hover:underline" [routerLink]="[record.path, issue.record.id]">{{ record.text }}</a>
                  </td>
                  @if (session.canEdit()) {
                    <td hlmTd class="text-end">
                      <app-row-menu [label]="'Actions for ' + problem + ', ' + record.text" [menu]="actions" [data]="{ $implicit: issue }" />
                    </td>
                  }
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
  private readonly updates = inject(IssueUpdates);
  protected readonly session = inject(SessionService);

  protected readonly categoryOptions = categoryOptions;
  protected readonly kindOptions = kindOptions;
  protected readonly categoryLabels = issueCategoryLabels;
  protected readonly problemOf = issueProblem;
  protected readonly recordOf = issueRecord;
  protected readonly segmentedTrack = segmentedTrack;
  protected readonly segmentedItem = segmentedItem;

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

  protected readonly list = createListLoader({
    params: () => ({ ...this.ctrl.requestParams(), ...stateParams(this.issueState()) }),
    load: (params) => this.api.listIssues(params),
  });
  protected readonly loaded = this.list.loaded;

  private readonly issues = computed<IssueView[]>(() => this.loaded()?.result?.results ?? []);

  /**
   * Whether the rows on screen are dismissed issues. It follows the list as loaded, since the rows of the other list
   * stay until the one just picked arrives.
   */
  protected readonly dismissedShown = computed(() => {
    const loaded = this.loaded();
    return loaded?.failed === false && loaded.params['state'] === 'dismissed';
  });

  /**
   * The keys of the ticked rows. A list read again with the same parameters keeps the ticks of the issues still on it
   * with the same values, since nobody has looked at one whose values changed; one read with others starts with none, and
   * an action that was taken clears them.
   */
  protected readonly selection = linkedSignal<LoadedList<IssueListResult> | undefined, ReadonlySet<string>>({
    source: () => this.loaded(),
    computation: (list, previous) => {
      if (!previous || !list?.result || JSON.stringify(previous.source?.params) !== JSON.stringify(list.params)) {
        return new Set<string>();
      }
      const read = new Map(previous.source?.result?.results.map((issue) => [issue.key, issue.fingerprint]));
      return new Set(
        list.result.results
          .filter((issue) => previous.value.has(issue.key) && read.get(issue.key) === issue.fingerprint)
          .map((issue) => issue.key),
      );
    },
  });

  /** Whether an action has been sent and not yet answered. */
  private sending = false;

  /** Whether an action is on its way, until it is refused or the list it changed has loaded. */
  protected readonly busy = linkedSignal<LoadedList<IssueListResult> | undefined, boolean>({
    source: () => this.loaded(),
    computation: () => this.sending,
  });

  protected readonly ticked = computed(() => this.issues().filter((issue) => this.selection().has(issue.key)));
  protected readonly allTicked = computed(() => this.issues().length > 0 && this.ticked().length === this.issues().length);
  protected readonly allCanBePrivate = computed(() => this.ticked().every((issue) => issue.canMakePrivate));

  constructor() {
    let seen = this.updates.version();
    effect(() => {
      const version = this.updates.version();
      if (version !== seen) {
        seen = version;
        this.list.reload();
      }
    });
    // Until a first check has ended there is no message to wait for, since a check that changes nothing sends none.
    effect((onCleanup) => {
      const list = this.loaded()?.result;
      if (list && list.checkedAt === null) {
        const again = setTimeout(() => this.list.reload(), 5000);
        onCleanup(() => clearTimeout(again));
      }
    });
  }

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
   * Acts on the issues and has the issues read again. The toast counts the issues acted on, and says so when there were none
   * left. A refusal is said in a toast and leaves the ticks as they are, unless an issue changed since it was read: the
   * list is then read again, to show what it says now.
   */
  protected act(action: IssueAction, issues: IssueView[]): void {
    const { send, done, failed } = issueActions[action];
    this.busy.set(true);
    this.sending = true;
    send(this.edit, issues).subscribe({
      next: ({ count }) => {
        this.sending = false;
        this.selection.set(new Set());
        if (count === 0) {
          this.toasts.error(failed, issues.length === 1 ? 'It is no longer an issue.' : 'They are no longer issues.');
        } else {
          this.toasts.success(done(count, issues.length));
        }
        this.updates.bump();
      },
      error: (error: unknown) => {
        this.sending = false;
        this.toasts.error(failed, writeMessage(error));
        if (serverCode(error) === 'issue_changed') {
          this.selection.set(new Set());
          this.updates.bump();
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
