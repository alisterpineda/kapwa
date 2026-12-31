import {
  Component,
  DestroyRef,
  afterRenderEffect,
  computed,
  effect,
  inject,
  signal,
  untracked,
  viewChild,
} from '@angular/core';
import { Subscription } from 'rxjs';
import { NgIcon, provideIcons } from '@ng-icons/core';
import {
  lucideArrowRight,
  lucideBook,
  lucideFileText,
  lucideFolder,
  lucideLandmark,
  lucideMapPin,
  lucideNotebookPen,
  lucidePlus,
  lucideSearch,
  lucideUsers,
} from '@ng-icons/lucide';
import { Router } from '@angular/router';
import { BrnDialogState } from '@spartan-ng/brain/dialog';
import { BrnCommand } from '@spartan-ng/brain/command';
import { HlmCommandImports } from '@spartan-ng/helm/command';
import { HlmSpinner } from '@spartan-ng/helm/spinner';
import { ApiService } from '../core/api.service';
import { formatDate } from '../core/dates';
import { shownFileName } from '../core/files';
import { unnamedPersonName } from '../core/labels';
import { SearchAllResult } from '../core/models';
import { SessionService } from '../core/session.service';
import { RecordKind, issuesPage, recordKinds } from '../core/record-kinds';
import { CreatedInDialog, NewRecords } from '../edit/new-records';

/** One thing the palette does without searching: it opens a page, or the dialog that creates a kind of record. */
type PaletteAction = {
  label: string;
  icon: 'lucidePlus' | 'lucideArrowRight';
  /** Whether the action writes, so that it is offered only to someone who may edit. */
  writes?: boolean;
  /** Whether the action leads to what only a full reader is told, so that it is offered only to someone who reads everything. */
  readsAll?: boolean;
  /** The kind of record the action lists, so that it is offered only to someone who is given any. */
  lists?: RecordKind;
} & ({ path: string } | { creates: CreatedInDialog });

/** The kinds a search finds, in the order their groups are listed, each as the sidebar names and draws it. */
const kinds = (
  ['persons', 'citations', 'memos', 'places', 'sources', 'repositories', 'files'] as const
).map((key) => ({
  key,
  ...recordKinds[key],
}));

/** The actions, in the order they are listed: adding a record, then going to each list page. */
const actions: readonly PaletteAction[] = [
  { label: 'New person', icon: 'lucidePlus', creates: 'persons', writes: true },
  { label: 'New citation', icon: 'lucidePlus', path: '/citations/new', writes: true },
  { label: 'New place', icon: 'lucidePlus', creates: 'places', writes: true },
  { label: 'New source', icon: 'lucidePlus', creates: 'sources', writes: true },
  { label: 'New repository', icon: 'lucidePlus', creates: 'repositories', writes: true },
  { label: 'New memo', icon: 'lucidePlus', creates: 'memos', writes: true },
  ...kinds.flatMap((kind): PaletteAction[] => [
    { label: `Go to ${kind.label}`, icon: 'lucideArrowRight', path: kind.path, lists: kind.key },
    ...(kind.key === 'memos' ? [{ label: `Go to ${issuesPage.label}`, icon: 'lucideArrowRight', path: issuesPage.path, readsAll: true } as const] : []),
  ]),
];

/** How long typing must pause before the text is searched, and how few characters are worth searching. */
const pauseMs = 300;
const minLength = 2;
/** How many hits each group lists. */
const perGroup = 5;

/** One hit as the palette lists it. */
interface HitRow {
  id: string;
  first: string;
  second: string | null;
}

/** One kind's hits, ready to list. */
interface HitGroup {
  key: RecordKind;
  label: string;
  icon: string;
  rows: HitRow[];
  /** Whether the kind has more hits than the group lists, which its list page shows. */
  truncated: boolean;
  /** The kind's list page. */
  path: string;
}

/** The answer to one text, or null when the search failed. */
interface Answer {
  term: string;
  result: SearchAllResult | null;
}

/** The rows of every kind that has a hit, as the palette lists them. */
function hitGroups(result: SearchAllResult): HitGroup[] {
  const rowsOf: Record<RecordKind, HitRow[]> = {
    persons: result.persons.results.map((hit) => ({
      id: hit.id,
      first: hit.untrusted.nameAsWritten ?? unnamedPersonName,
      second: null,
    })),
    citations: result.citations.results.map((citation) => {
      const names = citation.untrusted.names.join(', ');
      const title = citation.untrusted.sourceTitle;
      const date = citation.date ? formatDate(citation.date.normalized) : '';
      const second = names ? [date, title].filter((part) => part !== '').join(' · ') : date;
      return { id: citation.citationId, first: names || title, second: second || null };
    }),
    memos: result.memos.results.map((hit) => ({
      id: hit.id,
      first: hit.untrusted.nameAsWritten ?? '',
      second: null,
    })),
    places: result.places.results.map((hit) => ({
      id: hit.id,
      first: hit.untrusted.nameAsWritten ?? '',
      second: hit.untrusted.parentNames?.length ? hit.untrusted.parentNames.join(', ') : null,
    })),
    sources: result.sources.results.map((hit) => ({ id: hit.id, first: hit.untrusted.nameAsWritten ?? '', second: null })),
    repositories: result.repositories.results.map((hit) => ({
      id: hit.id,
      first: hit.untrusted.nameAsWritten ?? '',
      second: null,
    })),
    files: result.files.results.map((hit) => ({
      id: hit.id,
      first: shownFileName(hit.untrusted.nameAsWritten),
      second: hit.untrusted.sourceTitle || null,
    })),
  };
  return kinds
    .map((kind) => ({
      key: kind.key,
      label: kind.label,
      icon: kind.icon,
      rows: rowsOf[kind.key],
      truncated: result[kind.key].truncated,
      path: kind.path,
    }))
    .filter((group) => group.rows.length > 0);
}

/** The prefix of an action row's value, which tells it from a row that lists a hit. */
const actionPrefix = 'action:';

/**
 * Keeps every row that is not an action, and an action whose label contains the text, ignoring case. A row that lists a
 * hit is never hidden: the hits are what the search found, not what the text matches.
 */
const keepsRow = (value: string, search: string): boolean => {
  if (!value.startsWith(actionPrefix)) {
    return true;
  }
  return value.slice(actionPrefix.length).toLowerCase().includes(search.trim().toLowerCase());
};

/**
 * The quick jump palette: a dialog with a search input, opened from the header or with Cmd+K or Ctrl+K, and closed by
 * the same keys. It opens with an empty input, even when it was closed with text typed. It lists the actions, which
 * open a page or the dialog for a new record, and the text typed hides those whose label does not contain it. Above them it lists what the text finds
 * in every kind, a few hits each, and a group with more hits than it lists offers to view them all on its list page.
 */
@Component({
  selector: 'app-command-palette',
  imports: [HlmCommandImports, HlmSpinner, NgIcon],
  providers: [
    provideIcons({
      lucideArrowRight,
      lucideBook,
      lucideFileText,
      lucideFolder,
      lucideLandmark,
      lucideMapPin,
      lucideNotebookPen,
      lucidePlus,
      lucideSearch,
      lucideUsers,
    }),
  ],
  host: { '(document:keydown)': 'onKeydown($event)' },
  template: `
    <hlm-command-dialog
      title="Search"
      description="Search the tree and jump to a result"
      dialogContentClass="w-[min(36rem,calc(100vw-2rem))]"
      [state]="opened() ? 'open' : 'closed'"
      (stateChange)="onStateChange($event)"
    >
      <hlm-command [search]="term()" [filter]="keepsRow" (searchChange)="term.set($event)">
        <hlm-command-input placeholder="Search…" />
        <hlm-command-list>
          @switch (state()) {
            @case ('loading') {
              <p class="flex items-center gap-2 text-muted-foreground px-3 py-2 text-sm">
                <hlm-spinner aria-hidden="true" />
                <span>Searching…</span>
              </p>
            }
            @case ('failed') {
              <p class="text-muted-foreground px-3 py-2 text-sm">The search failed. Try again.</p>
            }
            @case ('empty') {
              <p class="text-muted-foreground px-3 py-2 text-sm">Nothing matches.</p>
            }
          }
          @for (group of groups(); track group.key) {
            <hlm-command-group>
              <hlm-command-group-label>{{ group.label }}</hlm-command-group-label>
              @for (row of group.rows; track row.id) {
                <button hlmCommandItem [value]="group.key + ':' + row.id" (selected)="chooseHit(group.key, row.id)">
                  <ng-icon [name]="group.icon" aria-hidden="true" />
                  <span class="flex min-w-0 flex-col text-start">
                    <span class="truncate">{{ row.first }}</span>
                    @if (row.second) {
                      <span class="text-muted-foreground truncate text-xs">{{ row.second }}</span>
                    }
                  </span>
                </button>
              }
              @if (group.truncated) {
                <button hlmCommandItem [value]="'all:' + group.key" (selected)="viewAll(group)">
                  <ng-icon name="lucideSearch" aria-hidden="true" />
                  <span>View all in {{ group.label }}</span>
                </button>
              }
            </hlm-command-group>
          }
          <hlm-command-group>
            <hlm-command-group-label>Actions</hlm-command-group-label>
            @for (action of actions(); track action.label) {
              <button hlmCommandItem [value]="actionPrefix + action.label" (selected)="choose(action)">
                <ng-icon [name]="action.icon" aria-hidden="true" />
                <span>{{ action.label }}</span>
              </button>
            }
          </hlm-command-group>
        </hlm-command-list>
      </hlm-command>
    </hlm-command-dialog>
  `,
})
export class CommandPalette {
  protected readonly opened = signal(false);
  /** What the input holds. */
  protected readonly term = signal('');
  private readonly session = inject(SessionService);
  /**
   * The actions the session may use: adding a record goes to someone who may edit, the issues to someone who reads
   * everything, and a list page to someone who is given records of its kind.
   */
  protected readonly actions = computed(() =>
    actions.filter(
      (action) =>
        (!action.writes || this.session.canEdit()) &&
        (!action.readsAll || this.session.readsAll()) &&
        (!action.lists || this.session.readsKind(action.lists)),
    ),
  );
  protected readonly keepsRow = keepsRow;
  protected readonly actionPrefix = actionPrefix;

  private readonly router = inject(Router);
  private readonly newRecords = inject(NewRecords);
  private readonly api = inject(ApiService);
  private readonly command = viewChild(BrnCommand);

  /** The text searched for: what the input holds, without the space around it. */
  private readonly trimmed = computed(() => this.term().trim());
  private readonly answer = signal<Answer | null>(null);
  private timer: ReturnType<typeof setTimeout> | undefined;
  private request: Subscription | undefined;

  /** Where the search for the text stands; an answer for other text counts as none. */
  protected readonly state = computed<'idle' | 'loading' | 'failed' | 'empty' | 'found'>(() => {
    const term = this.trimmed();
    if (term.length < minLength) {
      return 'idle';
    }
    const answer = this.answer();
    if (answer === null || answer.term !== term) {
      return 'loading';
    }
    if (answer.result === null) {
      return 'failed';
    }
    return hitGroups(answer.result).length === 0 ? 'empty' : 'found';
  });

  protected readonly groups = computed<HitGroup[]>(() => {
    const answer = this.answer();
    return this.state() === 'found' && answer?.result ? hitGroups(answer.result) : [];
  });

  constructor() {
    effect(() => {
      const term = this.trimmed();
      untracked(() => this.searchAfterPause(term));
    });
    // The command activates a row as the text changes, but the hits arrive later, so once they are drawn the first of
    // them becomes the active row, for Enter to take. The key manager reads the active row, so it is called untracked:
    // otherwise moving to another row would run this again and go back to the first.
    afterRenderEffect(() => {
      const keys = this.command()?.keyManager;
      if (this.state() === 'found') {
        untracked(() => keys?.setFirstItemActive());
      }
    });
    inject(DestroyRef).onDestroy(() => this.stopSearching());
  }

  private stopSearching(): void {
    clearTimeout(this.timer);
    this.request?.unsubscribe();
    this.timer = undefined;
    this.request = undefined;
  }

  private searchAfterPause(term: string): void {
    this.stopSearching();
    this.answer.set(null);
    if (term.length < minLength) {
      return;
    }
    this.timer = setTimeout(() => {
      this.request = this.api.searchAll(term, perGroup).subscribe({
        next: (result) => this.answer.set({ term, result }),
        error: () => this.answer.set({ term, result: null }),
      });
    }, pauseMs);
  }

  open(): void {
    this.opened.set(true);
  }

  protected onStateChange(state: BrnDialogState): void {
    this.opened.set(state === 'open');
    if (state !== 'open') {
      this.term.set('');
    }
  }

  protected chooseHit(key: RecordKind, id: string): void {
    const path = kinds.find((kind) => kind.key === key)!.path;
    if (key === 'files') {
      void this.router.navigate([path], { queryParams: { q: this.trimmed(), file: id } });
    } else {
      void this.router.navigate([path, id]);
    }
    this.onStateChange('closed');
  }

  /** Opens the group's list page with the text as its search, for the hits the group leaves out. */
  protected viewAll(group: HitGroup): void {
    void this.router.navigate([group.path], { queryParams: { q: this.trimmed() } });
    this.onStateChange('closed');
  }

  /**
   * Opens the action's page or dialog. Enter chooses the command's active row even when the text has hidden it, as it does while
   * the hits are still to come, so a hidden action does nothing.
   */
  protected choose(action: PaletteAction): void {
    if (!keepsRow(actionPrefix + action.label, this.term())) {
      return;
    }
    this.onStateChange('closed');
    if ('creates' in action) {
      void this.newRecords.create(action.creates);
    } else {
      void this.router.navigate([action.path]);
    }
  }

  protected onKeydown(event: KeyboardEvent): void {
    if ((event.metaKey || event.ctrlKey) && event.key.toLowerCase() === 'k') {
      event.preventDefault();
      if (this.opened()) {
        this.onStateChange('closed');
      } else {
        this.open();
      }
    }
  }
}
