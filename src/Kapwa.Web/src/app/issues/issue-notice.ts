import { Component, computed, inject, input } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideTriangleAlert } from '@ng-icons/lucide';
import { HlmAlertImports } from '@spartan-ng/helm/alert';
import { catchError, map, of, startWith, switchMap } from 'rxjs';
import { ApiService } from '../core/api.service';
import { countText } from '../core/counts';
import { IssueUpdates } from '../core/issue-updates';
import { IssueView } from '../core/models';
import { SessionService } from '../core/session.service';
import { issueSentence } from './issue-words';

/**
 * What is wrong with the record whose page it is on, with links to the other records involved. It only says: nothing is
 * dismissed or changed from here. Only whoever reads everything is told.
 */
@Component({
  selector: 'app-issue-notice',
  imports: [HlmAlertImports, NgIcon, RouterLink],
  providers: [provideIcons({ lucideTriangleAlert })],
  // With nothing to say it takes no room, not even a gap in a grid.
  host: { class: 'empty:hidden' },
  template: `
    @if (shown(); as notice) {
      <div hlmAlert role="status">
        <ng-icon name="lucideTriangleAlert" aria-hidden="true" />
        <div hlmAlertTitle>{{ notice.title }}</div>
        <div hlmAlertDescription>
          <ul class="list-disc ps-4">
            @for (issue of notice.issues; track issue.key) {
              <li>@for (part of issue.sentence; track $index) {@if (part.link) {<a [routerLink]="part.link">{{ part.text }}</a>} @else {<ng-container>{{ part.text }}</ng-container>}}</li>
            }
          </ul>
        </div>
      </div>
    }
  `,
})
export class IssueNotice {
  private readonly api = inject(ApiService);
  private readonly session = inject(SessionService);

  /** What kind of record the page shows. */
  readonly type = input.required<IssueView['record']['type']>();
  readonly recordId = input.required<string>();

  /** The record whose issues are asked for, or null for whoever does not read everything. */
  private readonly record = computed(() => (this.session.readsAll() ? { type: this.type(), id: this.recordId() } : null));

  private readonly version$ = toObservable(inject(IssueUpdates).version);

  // Another record drops what was read at once, while a read of the same one again keeps it until the answer is in.
  private readonly answer = toSignal(
    toObservable(this.record).pipe(
      switchMap((record) =>
        record === null
          ? of(null)
          : this.version$.pipe(
              switchMap(() => this.read(record)),
              startWith(null),
            ),
      ),
    ),
    { initialValue: null },
  );

  protected readonly shown = computed(() => {
    const answer = this.answer();
    if (!answer || answer.total === 0) {
      return null;
    }
    return {
      title: countText(answer.total, 'issue'),
      issues: answer.results.map((issue) => ({ key: issue.key, sentence: issueSentence(issue, answer.record) })),
    };
  });

  /** The issues that show on the record's page, or null when they could not be read. */
  private read(record: IssueView['record']) {
    return this.api.listIssues({ recordType: record.type, recordId: record.id, pageSize: '200' }).pipe(
      map((list) => ({ ...list, record })),
      catchError(() => of(null)),
    );
  }
}
