import { Component, computed, inject, input, linkedSignal, output } from '@angular/core';
import { toObservable } from '@angular/core/rxjs-interop';
import { Router, RouterLink } from '@angular/router';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideCircleCheck, lucideCircleDot, lucideNotebookPen, lucidePlus } from '@ng-icons/lucide';
import { HlmAlertImports } from '@spartan-ng/helm/alert';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmDialogService } from '@spartan-ng/helm/dialog';
import { HlmSeparator } from '@spartan-ng/helm/separator';
import { EMPTY, Observable, expand, map, merge, reduce, switchMap, tap } from 'rxjs';
import { ApiService } from '../core/api.service';
import { label } from '../core/labels';
import { MemoTableItem } from '../core/models';
import { Loaded, loadOn, readyValue } from '../core/route-load';
import { SessionService } from '../core/session.service';
import { openEditDialog } from '../edit/open-dialog';
import { MemoContext, MemoDialog } from './memo-dialog';
import { openFirst } from './memo-lines';

/** The record whose page lists memos, as both the list's filter and the target of a new memo's link. */
export type LinkedRecord = { personId: string } | { citationId: string } | { sourceId: string } | { repositoryId: string };

/** The most memos the list answers at once. */
const pageSize = 200;

/** How many memos show before Show more is pressed, unless only one more would be hidden. */
const listedAtFirst = 5;

/**
 * The memos linked to one record, under a Memos heading on its page, with a button for an editor to start
 * one that is linked to it. Open memos come first and closed ones last, and a list of seven or more shows
 * its first five until its button shows the rest. A reader sees nothing when there are none.
 */
@Component({
  selector: 'app-linked-memos',
  imports: [HlmAlertImports, HlmButton, HlmSeparator, NgIcon, RouterLink],
  providers: [provideIcons({ lucideCircleCheck, lucideCircleDot, lucideNotebookPen, lucidePlus })],
  host: { class: 'block', '[class.hidden]': '!drawn()' },
  template: `
    @if (drawn()) {
      @if (inRail()) {
        <hlm-separator class="my-5" />
      }
      <section class="memos space-y-3" aria-labelledby="linked-memos-heading">
        <header class="flex items-center justify-between gap-2">
          <div class="flex items-baseline gap-2">
            <h2 id="linked-memos-heading" class="text-sm font-semibold">Memos</h2>
            @if (memos()?.length; as count) {
              <span class="text-xs tabular-nums text-muted-foreground">{{ count }}</span>
            }
          </div>
          @if (session.canEdit()) {
            <button
              hlmBtn
              type="button"
              variant="ghost"
              size="xs"
              class="-mr-2"
              aria-label="Add memo"
              (click)="add()"
            >
              <ng-icon name="lucidePlus" data-icon="inline-start" aria-hidden="true" />
              <span>Add</span>
            </button>
          }
        </header>
        @if (state().status === 'failed') {
          <div hlmAlert variant="destructive"><p hlmAlertDescription>Could not load the memos.</p></div>
        } @else if (!memos()?.length) {
          <p class="text-xs text-muted-foreground">No memos yet.</p>
        } @else {
          <ul>
            @for (memo of shown(); track memo.id) {
              <li class="flex items-start gap-2 py-1 first:pt-0 last:pb-0">
                @switch (memo.state) {
                  @case ('open') {
                    <ng-icon name="lucideCircleDot" class="mt-0.5 shrink-0 text-base text-primary" aria-hidden="true" />
                  }
                  @case ('closed') {
                    <ng-icon name="lucideCircleCheck" class="mt-0.5 shrink-0 text-base text-muted-foreground" aria-hidden="true" />
                  }
                  @default {
                    <ng-icon name="lucideNotebookPen" class="mt-0.5 shrink-0 text-base text-muted-foreground" aria-hidden="true" />
                  }
                }
                <div class="min-w-0 text-sm leading-snug break-words">
                  @if (memo.state; as state) {
                    <span class="sr-only">{{ label(state) }}</span>
                  }
                  <a class="no-underline hover:underline" [class.text-muted-foreground]="memo.state === 'closed'" [routerLink]="['/memos', memo.id]">{{ memo.untrusted.title }}</a>
                </div>
              </li>
            }
          </ul>
          @if (hidden()) {
            <button
              hlmBtn
              type="button"
              variant="link"
              class="h-auto p-0 text-xs font-normal text-muted-foreground hover:text-foreground"
              [attr.aria-expanded]="expanded()"
              (click)="expanded.set(!expanded())"
            >{{ expanded() ? 'Show fewer' : 'Show ' + hidden() + ' more' }}</button>
          }
        }
      </section>
    }
  `,
})
export class LinkedMemos {
  readonly record = input.required<LinkedRecord>();
  /** Whether the section sits in a page's side rail, under a rule that parts it from the section above. */
  readonly inRail = input(false);
  /** Each emission reads the memos again, those already drawn staying until the new ones land. */
  readonly again = input<Observable<unknown>>(EMPTY);
  /** Every memo linked to the record, each time they are read. */
  readonly loaded = output<MemoTableItem[]>();

  protected readonly session = inject(SessionService);
  private readonly api = inject(ApiService);
  private readonly router = inject(Router);
  private readonly dialogs = inject(HlmDialogService);

  protected readonly label = label;

  // A change of record drops the memos of the record before, while a read asked for again keeps those drawn until it answers.
  protected readonly state = loadOn<{ record: LinkedRecord; quiet: boolean }, Loaded<MemoTableItem[]>>(
    merge(
      toObservable(this.record).pipe(map((record) => ({ record, quiet: false }))),
      toObservable(this.again).pipe(
        switchMap((again) => again),
        map(() => ({ record: this.record(), quiet: true })),
      ),
    ),
    ({ record }) =>
      this.readAll(record).pipe(
        tap((memos) => this.loaded.emit(memos)),
        map((value) => ({ status: 'ready', value })),
      ),
    () => ({ status: 'failed' }),
    { status: 'loading' },
    ({ quiet }) => quiet,
  );
  protected readonly memos = readyValue(this.state);
  /** The memos in the order the section lists them. */
  protected readonly ordered = computed(() => openFirst(this.memos() ?? []));

  /** Whether a long list shows whole. Another record's list starts short again. */
  protected readonly expanded = linkedSignal<LinkedRecord, boolean>({ source: this.record, computation: () => false });
  /** How many memos a short list leaves out: none when only one would be. */
  protected readonly hidden = computed(() => {
    const past = this.ordered().length - listedAtFirst;
    return past > 1 ? past : 0;
  });
  protected readonly shown = computed(() =>
    this.expanded() || !this.hidden() ? this.ordered() : this.ordered().slice(0, listedAtFirst),
  );

  /** Whether there is anything to show: memos, a failure, or for an editor the button that starts the first. */
  protected readonly drawn = computed(() => {
    const { status } = this.state();
    return status === 'failed' || (status === 'ready' && (!!this.memos()?.length || this.session.canEdit()));
  });

  protected add(): void {
    const context: MemoContext = { links: [this.record()] };
    openEditDialog<string>(this.dialogs, MemoDialog, context, (id) => void this.router.navigate(['/memos', id]));
  }

  /** Reads the list's pages one after another until it has as many memos as the list counts. */
  private readAll(record: LinkedRecord): Observable<MemoTableItem[]> {
    const read = (page: number) => this.api.listMemos({ ...record, page: String(page), pageSize: String(pageSize) });
    return read(1).pipe(
      expand(({ page, total }) => (page * pageSize < total ? read(page + 1) : EMPTY)),
      reduce((memos: MemoTableItem[], { results }) => [...memos, ...results], []),
    );
  }
}
