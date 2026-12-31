import { NgTemplateOutlet } from '@angular/common';
import { Component, computed, inject, linkedSignal } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { HlmAlertImports } from '@spartan-ng/helm/alert';
import { HlmBadge } from '@spartan-ng/helm/badge';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmFieldImports } from '@spartan-ng/helm/field';
import { HlmRadioGroupImports } from '@spartan-ng/helm/radio-group';
import { HlmSeparator } from '@spartan-ng/helm/separator';
import { Subject, filter, map, merge, of, tap } from 'rxjs';
import { ApiService } from '../core/api.service';
import { EditService } from '../core/edit.service';
import { KeptRecords } from '../core/kept-records';
import { kinWord, label, sexLabel, valueText } from '../core/labels';
import { LoadFailed } from '../core/load-failed';
import { MissingRecord } from '../core/missing-record';
import {
  CoupleView,
  NameView,
  PersonMergeChoice,
  PersonMergeChoices,
  PersonMergePreview,
  PersonView,
  SearchHit,
} from '../core/models';
import { Loaded, Pair, failedLoad, loadMergeableByRoute, loadOn, namePageWhenLoaded, pairInAddress, readyValue } from '../core/route-load';
import { serverCode } from '../core/server-message';
import { SessionService } from '../core/session.service';
import { PersonPicker } from '../edit/person-picker';
import { SaveState } from '../edit/save-state';
import { NameWithParts } from './name-with-parts';
import { PersonHeader } from './person-header';
import { citationsNamingBoth, mergeSummary, tieSentences } from './merge-lines';
import { factDate, factPlace, identityLine, joinKnown, personName, relatedName } from './person-lines';
import { PersonAvatar } from './person-avatar';

/** The columns that hold the merged person on the left and the person kept on the right, one under the other on a phone. */
const mergeColumns = 'grid gap-x-8 gap-y-6 sm:grid-cols-2';

/** What a column is headed, and what each of its options is marked with where the columns stack. */
const mergedMark = 'Merged and removed';
const staysMark = 'Stays';

/** What a refused merge is answered with when one of the two is no longer as compared. */
const changedCodes = ['merge_changed', 'record_not_found', 'person_merged'];

/** Whose value of a field is kept, or `both` for the two people's notes joined. */
type Choice = PersonMergeChoice | 'both';

/** One person's value of a field, as its option shows it. */
type Shown =
  | { kind: 'text'; text: string }
  | { kind: 'notes'; text: string }
  | { kind: 'name'; name: NameView }
  | { kind: 'photo'; personId: string; key: string; name: string };

/** One field the two differ in: what is chosen until the user chooses, and each person's value. */
interface ChoiceRow {
  field: string;
  title: string;
  initial: Choice;
  options: { value: PersonMergeChoice; mark: string; shown: Shown }[];
}

/** The rows of choices for what the preview says differs, in the order the page shows them. */
function choiceRows(preview: PersonMergePreview): ChoiceRow[] {
  const { person, into, differences } = preview;
  const row = (field: string, title: string, shown: (of: PersonView) => Shown, initial: Choice = 'into'): ChoiceRow => ({
    field,
    title,
    initial,
    options: [
      { value: 'person', mark: mergedMark, shown: shown(person) },
      { value: 'into', mark: staysMark, shown: shown(into) },
    ],
  });
  const factText = (of: PersonView, id: string): Shown => {
    const fact = of.facts.find((f) => f.id === id)!;
    const text = joinKnown([factDate(fact), factPlace(fact), valueText(fact.type, fact.untrusted.value)]);
    return { kind: 'text', text: text || 'No date or place' };
  };
  const rows: ChoiceRow[] = [];
  if (differences.name) {
    rows.push(row('name', 'Name', (of) => ({ kind: 'name', name: of.names[0] })));
  }
  if (differences.sex) {
    rows.push(row('sex', 'Sex', (of) => ({ kind: 'text', text: sexLabel(of.sex) })));
  }
  if (differences.photo) {
    rows.push(row('photo', 'Photo', (of) => ({ kind: 'photo', personId: of.id, key: of.photo!.key, name: personName(of) })));
  }
  for (const { type, personFactId, intoFactId } of differences.facts) {
    rows.push(row(type, label(type), (of) => factText(of, of === person ? personFactId : intoFactId)));
  }
  if (differences.notes) {
    rows.push(row('notes', 'Notes', (of) => ({ kind: 'notes', text: of.untrusted.notes ?? '' }), 'both'));
  }
  return rows;
}

/** The comparison with the person chosen, `none` while none is chosen. */
type Comparison = { status: 'none' } | Loaded<PersonMergePreview>;

/** A preview that found nobody to merge into: the person chosen is not in the tree, or was merged into another. */
function failedComparison(error: unknown): Comparison {
  return serverCode(error) === 'person_merged' ? { status: 'missing' } : failedLoad(error);
}

/**
 * Merges the person in the address into another: the one chosen is named by `into` in the query, the two show side by
 * side, and the user is warned about what the merge removes and chooses what to keep of each field they differ in. A
 * merge refused because one of them changed reads both again, which starts the choices anew.
 */
@Component({
  imports: [
    HlmAlertImports,
    HlmBadge,
    HlmButton,
    HlmFieldImports,
    HlmRadioGroupImports,
    HlmSeparator,
    LoadFailed,
    MissingRecord,
    NameWithParts,
    NgTemplateOutlet,
    PersonAvatar,
    PersonHeader,
    PersonPicker,
    RouterLink,
  ],
  template: `
    @switch (state().status) {
      @case ('missing') {
        <div class="space-y-3">
          <app-missing-record kind="persons" />
          <ng-container [ngTemplateOutlet]="refusal" />
        </div>
      }
      @case ('failed') {
        <div class="space-y-3">
          <app-load-failed (again)="again.next()" />
          <ng-container [ngTemplateOutlet]="refusal" />
        </div>
      }
      @case ('ready') {
        @if (ready(); as person) {
          <div class="space-y-6">
            <h1 class="text-2xl font-semibold tracking-tight leading-tight">Merge {{ personName(person) }} into another person</h1>

            @switch (comparison().status) {
              @case ('none') {
                <app-person-picker class="block max-w-md" [describes]="false" [except]="person.id" (picked)="choose($event)" />
              }
              @case ('missing') {
                <div class="flex flex-wrap items-center gap-3">
                  <p class="text-sm">The person you chose is no longer in the tree.</p>
                  <button hlmBtn type="button" variant="outline" size="sm" (click)="choose(null)">Choose someone else</button>
                </div>
              }
              @case ('failed') {
                <div hlmAlert variant="destructive"><p hlmAlertDescription>The comparison could not be loaded. Try again.</p></div>
                <button hlmBtn type="button" variant="outline" size="sm" (click)="choose(null)">Choose someone else</button>
              }
              @case ('ready') {
                @if (preview(); as preview) {
                  <div class="flex flex-wrap items-center gap-3">
                    <p class="into text-sm">Into: <span class="font-medium">{{ personName(preview.into) }}</span></p>
                    <button hlmBtn type="button" variant="outline" size="sm" (click)="choose(null)">Choose someone else</button>
                  </div>
                  <div [class]="columns">
                    @for (side of sides(); track side.person.id) {
                      <section class="merge-person min-w-0 space-y-3 border-t border-border pt-4" [attr.aria-label]="side.mark">
                        <span hlmBadge [variant]="side.stays ? 'secondary' : 'outline'">{{ side.mark }}</span>
                        <div class="flex items-start gap-4">
                          <app-person-avatar [personId]="side.person.id" [photoKey]="side.person.photo?.key" [name]="personName(side.person)" size="xl" [alt]="'Photo of ' + personName(side.person)" />
                          <div class="min-w-0 space-y-1">
                            <h2 class="text-lg font-semibold leading-tight">{{ personName(side.person) }}</h2>
                            <app-person-header class="block space-y-0.5" [person]="side.person" />
                            @if (identityLine(side.person); as text) {
                              <p class="identity text-sm text-muted-foreground">{{ text }}</p>
                            }
                            @for (couple of side.person.couples; track $index) {
                              <p class="couple text-sm text-muted-foreground">{{ coupleLine(side.person, couple) }}</p>
                            }
                          </div>
                        </div>
                      </section>
                    }
                  </div>

                  @if (ties().length > 0 || namedBoth().length > 0) {
                    <div hlmAlert class="check-first border-warning/30 bg-warning/10 text-warning-foreground" role="status">
                      <h2 hlmAlertTitle>Check before merging</h2>
                      <div hlmAlertDescription class="text-warning-foreground [&_p:not(:last-child)]:mb-1">
                        @for (tie of ties(); track $index) {
                          <p class="whitespace-pre-line break-words">{{ tie }}</p>
                        }
                        @for (citation of namedBoth(); track citation.citationId) {
                          <p class="break-words">
                            Both are named in <a [routerLink]="['/citations', citation.citationId]">{{ citation.text }}</a>, which suggests
                            they are two people.
                          </p>
                        }
                      </div>
                    </div>
                  }

                  @if (rows().length > 0) {
                    <hlm-separator />
                    <div class="space-y-5">
                      <h2 class="text-lg font-semibold leading-tight">Choose what to keep</h2>
                      @for (row of rows(); track row.field) {
                        <fieldset hlmFieldSet>
                          <legend hlmFieldLegend variant="label" [id]="'merge-' + row.field + '-label'">{{ row.title }}</legend>
                          <hlm-radio-group
                            [class]="columns"
                            [name]="'merge-' + row.field"
                            [attr.aria-labelledby]="'merge-' + row.field + '-label'"
                            [value]="chosen(row)"
                            (valueChange)="keep(row.field, $any($event))"
                          >
                            @for (option of row.options; track option.value) {
                              <hlm-field orientation="horizontal" class="min-w-0">
                                <hlm-radio [value]="option.value" [inputId]="'merge-' + row.field + '-' + option.value">
                                  <hlm-radio-indicator indicator />
                                </hlm-radio>
                                <hlm-field-content class="min-w-0">
                                  <label hlmFieldLabel class="min-w-0 flex-col items-start gap-1 font-normal break-words" [for]="'merge-' + row.field + '-' + option.value">
                                    <span class="text-xs text-muted-foreground sm:sr-only">{{ option.mark }}</span>
                                    @switch (option.shown.kind) {
                                      @case ('text') {
                                        <span>{{ $any(option.shown).text }}</span>
                                      }
                                      @case ('notes') {
                                        <span class="whitespace-pre-line">{{ $any(option.shown).text }}</span>
                                      }
                                      @case ('name') {
                                        <app-name-with-parts [name]="$any(option.shown).name" />
                                      }
                                      @case ('photo') {
                                        @let photo = $any(option.shown);
                                        <app-person-avatar [personId]="photo.personId" [photoKey]="photo.key" [name]="photo.name" size="xl" [alt]="'Photo of ' + photo.name" />
                                      }
                                    }
                                  </label>
                                </hlm-field-content>
                              </hlm-field>
                            }
                            @if (row.field === 'notes') {
                              <hlm-field orientation="horizontal" class="sm:col-span-2">
                                <hlm-radio value="both" inputId="merge-notes-both"><hlm-radio-indicator indicator /></hlm-radio>
                                <label hlmFieldLabel class="font-normal" for="merge-notes-both">Keep both</label>
                              </hlm-field>
                            }
                          </hlm-radio-group>
                        </fieldset>
                      }
                    </div>
                  }

                  <ng-container [ngTemplateOutlet]="refusal" />
                  <hlm-separator />
                  <div class="flex flex-wrap items-center justify-between gap-3">
                    <p class="summary text-sm text-muted-foreground">{{ summary() }}</p>
                    <div class="ml-auto flex gap-2">
                      <a hlmBtn variant="outline" [routerLink]="['/persons', preview.person.id]">Cancel</a>
                      <button hlmBtn type="button" [disabled]="write().saving()" (click)="merge(preview)">Merge</button>
                    </div>
                  </div>
                }
              }
            }
            @if (comparison().status !== 'ready') {
              <ng-container [ngTemplateOutlet]="refusal" />
            }
          </div>
        }
      }
    }

    <ng-template #refusal>
      @if (write().message(); as message) {
        <div hlmAlert variant="destructive"><p hlmAlertDescription>{{ message }}</p></div>
      }
    </ng-template>
  `,
})
export class MergePersonPage {
  private readonly api = inject(ApiService);
  private readonly edits = inject(EditService);
  private readonly kept = inject(KeptRecords);
  private readonly session = inject(SessionService);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  /**
   * Fires when a merge was refused because one of the two changed, so both are read again while what shows stays, and
   * when the user asks after the person failed to load.
   */
  protected readonly again = new Subject<void>();

  // A person merged already is not the one this page was opened to merge, so it goes to the page of the person kept.
  protected readonly state = loadMergeableByRoute(
    'personId',
    (id) => this.api.person(id),
    (keptId) => void this.router.navigate(['/persons', keptId], { replaceUrl: true }),
    this.again,
  );
  protected readonly ready = readyValue(this.state);

  private readonly params = toSignal(this.route.paramMap, { requireSync: true });
  private readonly query = toSignal(this.route.queryParamMap, { requireSync: true });
  /** Whom to compare: the person of the address once loaded, and the one chosen; null while either is wanting. */
  private readonly pair = pairInAddress(this.ready, 'personId', 'into');

  protected readonly comparison = loadOn<{ pair: Pair | null; quiet: boolean }, Comparison>(
    merge(
      toObservable(this.pair).pipe(map((pair) => ({ pair, quiet: false }))),
      this.again.pipe(
        map(() => ({ pair: this.pair(), quiet: true })),
        filter(({ pair }) => pair !== null),
      ),
    ),
    ({ pair }) =>
      pair
        ? this.api.mergePreview(pair.id, pair.chosenId).pipe(map((value): Comparison => ({ status: 'ready', value })))
        : of<Comparison>({ status: 'none' }),
    failedComparison,
    { status: 'loading' },
    ({ quiet }) => quiet,
  );
  protected readonly preview = computed(() => {
    const comparison = this.comparison();
    return comparison.status === 'ready' ? comparison.value : null;
  });
  protected readonly sides = computed(() => {
    const preview = this.preview();
    return preview
      ? [
          { person: preview.person, mark: mergedMark, stays: false },
          { person: preview.into, mark: staysMark, stays: true },
        ]
      : [];
  });

  protected readonly rows = computed(() => {
    const preview = this.preview();
    return preview ? choiceRows(preview) : [];
  });
  protected readonly ties = computed(() => {
    const preview = this.preview();
    return preview ? tieSentences(preview) : [];
  });
  protected readonly namedBoth = computed(() => {
    const preview = this.preview();
    return preview ? citationsNamingBoth(preview) : [];
  });
  protected readonly summary = computed(() => {
    const preview = this.preview();
    return preview ? mergeSummary(preview) : '';
  });
  /** What the user chose of each field, by the field; empty again for each preview. */
  private readonly choices = linkedSignal<PersonMergePreview | null, Record<string, Choice>>({
    source: this.preview,
    computation: () => ({}),
  });

  private readonly address = computed(() => `${this.params().get('personId')} ${this.query().get('into')}`);
  /** The merge being sent or refused, which is forgotten once the address names other people. */
  protected readonly write = computed(() => {
    this.address();
    return new SaveState();
  });

  protected readonly columns = mergeColumns;
  protected readonly personName = personName;
  protected readonly identityLine = identityLine;

  constructor() {
    namePageWhenLoaded(this.state, 'personId', personName);
  }

  /** What a column says of one couple: "Wife of Josef Weber". */
  protected coupleLine(person: PersonView, couple: CoupleView): string {
    return `${kinWord(couple.relation, person.sex)} of ${relatedName(couple.person)}`;
  }

  /** What is kept of a row's field: the user's choice, else what the row starts at. */
  protected chosen(row: ChoiceRow): Choice {
    return this.choices()[row.field] ?? row.initial;
  }

  protected keep(field: string, choice: Choice): void {
    this.choices.update((choices) => ({ ...choices, [field]: choice }));
  }

  /** Merges as compared and chosen, and goes to the person kept. */
  protected merge(preview: PersonMergePreview): void {
    const body = { intoPersonId: preview.into.id, fingerprint: preview.fingerprint, choices: this.sent(preview) };
    const request = this.edits.mergePerson(preview.person.id, body).pipe(
      tap({
        next: () => {
          this.followSelf(preview);
          this.kept.rereadPins();
        },
        error: (error: unknown) => {
          if (changedCodes.includes(serverCode(error) ?? '')) {
            this.again.next();
          }
        },
      }),
    );
    this.write().run(request, () => void this.router.navigate(['/persons', preview.into.id]));
  }

  /** When the person merged away is the one the user said they are, the session now names the person kept. */
  private followSelf(preview: PersonMergePreview): void {
    this.session.user.update((user) => (user?.personId === preview.person.id ? { ...user, personId: preview.into.id } : user));
  }

  /** The choices as the merge takes them, holding only the fields the two differ in. */
  private sent(preview: PersonMergePreview): PersonMergeChoices {
    const chosen = new Map(this.rows().map((row) => [row.field, this.chosen(row)]));
    const { facts } = preview.differences;
    const one = (field: string) => chosen.get(field) as PersonMergeChoice | undefined;
    return {
      name: one('name'),
      sex: one('sex'),
      photo: one('photo'),
      notes: chosen.get('notes'),
      personFactTypes: facts.length > 0 ? facts.map((f) => f.type).filter((type) => chosen.get(type) === 'person') : undefined,
    };
  }

  /** Puts the person chosen in the address, or takes out the one there. */
  protected choose(hit: SearchHit | null): void {
    void this.router.navigate([], { relativeTo: this.route, queryParams: { into: hit?.id ?? null } });
  }
}
