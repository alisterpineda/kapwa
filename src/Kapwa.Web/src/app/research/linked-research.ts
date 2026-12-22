import { Component, computed, inject, input, output } from '@angular/core';
import { toObservable } from '@angular/core/rxjs-interop';
import { Router, RouterLink } from '@angular/router';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucidePlus } from '@ng-icons/lucide';
import { HlmAlert } from '@spartan-ng/helm/alert';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmDialogService } from '@spartan-ng/helm/dialog';
import { HlmSeparator } from '@spartan-ng/helm/separator';
import { EMPTY, Observable, expand, map, merge, reduce, switchMap, tap } from 'rxjs';
import { ApiService } from '../core/api.service';
import { ResearchNoteTableItem } from '../core/models';
import { Loaded, loadOn, readyValue } from '../core/route-load';
import { SessionService } from '../core/session.service';
import { openEditDialog } from '../edit/open-dialog';
import { ResearchNoteContext, ResearchNoteDialog } from './research-note-dialog';
import { noteMeta } from './research-lines';

/** The record whose page lists notes, as both the list's filter and the target of a new note's link. */
export type LinkedRecord = { personId: string } | { citationId: string } | { sourceId: string } | { repositoryId: string };

/** The most notes the list answers at once. */
const pageSize = 200;

/**
 * The research notes linked to one record, under a Research heading on its page, with a button for an editor to start
 * one that is linked to it. A reader sees nothing when there are none.
 */
@Component({
  selector: 'app-linked-research',
  imports: [HlmAlert, HlmButton, HlmSeparator, NgIcon, RouterLink],
  providers: [provideIcons({ lucidePlus })],
  host: { class: 'block', '[class.hidden]': '!drawn()' },
  template: `
    @if (drawn()) {
      @if (inRail()) {
        <hlm-separator class="my-5" />
      }
      <section class="research space-y-3" aria-labelledby="linked-research-heading">
        <header class="flex items-center justify-between gap-2">
          <div class="flex items-baseline gap-2">
            <h2 id="linked-research-heading" class="text-sm font-semibold">Research</h2>
            @if (notes()?.length; as count) {
              <span class="text-xs tabular-nums text-muted-foreground">{{ count }}</span>
            }
          </div>
          @if (session.canEdit()) {
            <button
              hlmBtn
              type="button"
              variant="ghost"
              size="xs"
              class="text-muted-foreground hover:text-foreground -mr-2 gap-1"
              aria-label="Add research note"
              (click)="add()"
            >
              <ng-icon name="lucidePlus" class="text-xs" aria-hidden="true" />
              <span>Add</span>
            </button>
          }
        </header>
        @if (state().status === 'failed') {
          <div hlmAlert variant="destructive">Could not load the research notes.</div>
        } @else if (!notes()?.length) {
          <p class="text-xs text-muted-foreground">No research notes yet.</p>
        } @else {
          <ul class="divide-y divide-border/70" [class]="inRail() ? '' : 'border-t border-border/70'">
            @for (note of notes(); track note.id) {
              <li class="space-y-0.5" [class]="inRail() ? 'py-2 first:pt-0' : 'py-2.5'">
                <a class="text-sm font-medium no-underline hover:underline" [routerLink]="['/research', note.id]">{{ note.untrusted.title }}</a>
                @if (noteMeta(note); as meta) {
                  <p class="text-xs text-muted-foreground">{{ meta }}</p>
                }
              </li>
            }
          </ul>
        }
      </section>
    }
  `,
})
export class LinkedResearch {
  readonly record = input.required<LinkedRecord>();
  /** Whether the section sits in a page's side rail, under a rule that parts it from the section above. */
  readonly inRail = input(false);
  /** Each emission reads the notes again, those already drawn staying until the new ones land. */
  readonly again = input<Observable<unknown>>(EMPTY);
  /** Every note linked to the record, each time they are read. */
  readonly loaded = output<ResearchNoteTableItem[]>();

  protected readonly session = inject(SessionService);
  private readonly api = inject(ApiService);
  private readonly router = inject(Router);
  private readonly dialogs = inject(HlmDialogService);

  protected readonly noteMeta = noteMeta;

  // A change of record drops the notes of the record before, while a read asked for again keeps those drawn until it answers.
  protected readonly state = loadOn<{ record: LinkedRecord; quiet: boolean }, Loaded<ResearchNoteTableItem[]>>(
    merge(
      toObservable(this.record).pipe(map((record) => ({ record, quiet: false }))),
      toObservable(this.again).pipe(
        switchMap((again) => again),
        map(() => ({ record: this.record(), quiet: true })),
      ),
    ),
    ({ record }) =>
      this.readAll(record).pipe(
        tap((notes) => this.loaded.emit(notes)),
        map((value) => ({ status: 'ready', value })),
      ),
    () => ({ status: 'failed' }),
    { status: 'loading' },
    ({ quiet }) => quiet,
  );
  protected readonly notes = readyValue(this.state);

  /** Whether there is anything to show: notes, a failure, or for an editor the button that starts the first. */
  protected readonly drawn = computed(() => {
    const { status } = this.state();
    return status === 'failed' || (status === 'ready' && (!!this.notes()?.length || this.session.canEdit()));
  });

  protected add(): void {
    const context: ResearchNoteContext = { links: [this.record()] };
    openEditDialog<string>(this.dialogs, ResearchNoteDialog, context, (id) => void this.router.navigate(['/research', id]));
  }

  /** Reads the list's pages one after another until it has as many notes as the list counts. */
  private readAll(record: LinkedRecord): Observable<ResearchNoteTableItem[]> {
    const read = (page: number) => this.api.listResearchNotes({ ...record, page: String(page), pageSize: String(pageSize) });
    return read(1).pipe(
      expand(({ page, total }) => (page * pageSize < total ? read(page + 1) : EMPTY)),
      reduce((notes: ResearchNoteTableItem[], { results }) => [...notes, ...results], []),
    );
  }
}
