import { Component, Injector, OnDestroy, afterNextRender, computed, effect, inject, input, linkedSignal, output, signal, viewChild } from '@angular/core';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideFileText, lucidePlus, lucideTriangleAlert, lucideX } from '@ng-icons/lucide';
import { BrnAutocomplete } from '@spartan-ng/brain/autocomplete';
import { HlmAutocompleteImports } from '@spartan-ng/helm/autocomplete';
import { HlmDialogService } from '@spartan-ng/helm/dialog';
import { HlmFieldImports } from '@spartan-ng/helm/field';
import { Subscription, forkJoin, of } from 'rxjs';
import { ApiService } from '../core/api.service';
import { formatDate } from '../core/dates';
import { EditService, writeMessage } from '../core/edit.service';
import { citationLocator } from '../core/locator';
import { CitationChanges, CitationLinkView, CitationListItem, SearchHit } from '../core/models';
import { NewCitationContext, NewCitationDialog, PersonToName } from './new-citation-dialog';
import { openEditDialog } from './open-dialog';
import { TypedSearch } from './picker-search';
import { HlmBadge } from '@spartan-ng/helm/badge';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmItemImports } from '@spartan-ng/helm/item';
import { HlmAlertImports } from '@spartan-ng/helm/alert';

let nextId = 0;

/** How many citations of each kind the list offers before anything is typed. */
const suggestionCount = 5;

/** How many sources the list offers a new citation in, once something is typed. */
const sourceCount = 3;

/**
 * The value of the row that makes a new citation in a source still to be chosen. A row that makes one in a source the
 * list offers has the source's ID after `sourceRowPrefix`; every other row's value is a citation ID.
 */
const newCitationRow = 'new-citation';
const sourceRowPrefix = 'new-citation-in:';

/** The citations a fact or tie is already cited by, from its links, each once, as the chooser shows them. */
function chosenCitations(links: CitationLinkView[]): CitationListItem[] {
  return links.filter((link, i) => links.findIndex((l) => l.citationId === link.citationId) === i).map(chosenCitation);
}

function chosenCitation(link: CitationLinkView): CitationListItem {
  return {
    citationId: link.citationId,
    sourceId: link.sourceId,
    createdAt: '',
    date: link.recordDate ?? null,
    personIds: link.personIds ?? [],
    untrusted: {
      sourceTitle: link.untrusted.sourceTitle ?? '',
      locator: link.locator?.untrusted.locator ?? null,
      names: link.untrusted.names ?? [],
    },
  };
}

/** Citations the list shows together, under a heading or none. */
interface OptionGroup {
  heading: string | null;
  items: CitationListItem[];
}

/**
 * Chooses the citations a fact or tie is cited by, starting from those its `links` cite. Before anything is typed it
 * offers the citations that name the first of `people` and the newest citations; typing searches by source title or by
 * a name a citation writes, and offers a new citation in each source whose title matches; the last row makes a new
 * citation in a source still to be chosen. The list floats over the page, so a dialog it opens in
 * does not grow or clip it. A chosen citation that does not name one of `people` says so and offers to add them to it.
 * It sends no write of the fact or tie; the dialog around it asks for `value()`, or for `changes()` to the links it
 * started from, when the user saves. Adding a person to a citation and making a new citation are saved at once, and
 * `wrote` says so.
 */
@Component({
  selector: 'app-citation-chooser',
  imports: [HlmAlertImports, HlmItemImports, HlmButton, HlmBadge, HlmAutocompleteImports, HlmFieldImports, NgIcon],
  providers: [provideIcons({ lucideFileText, lucidePlus, lucideTriangleAlert, lucideX })],
  host: { class: 'block' },
  template: `
    <hlm-field>
      <label hlmFieldLabel [for]="inputId">Citations</label>
      @for (citation of chosen(); track citation.citationId) {
        <div hlmItem variant="outline" size="sm" [attr.data-chosen-citation]="citation.citationId">
          <div hlmItemMedia variant="icon"><ng-icon name="lucideFileText" aria-hidden="true" /></div>
          <div hlmItemContent class="min-w-0">
            <div>
              <span>{{ citation.untrusted.sourceTitle }}</span>
              @if (locator(citation); as where) {
                <span> · {{ where }}</span>
              }
            </div>
            @if (details(citation); as line) {
              <p hlmItemDescription>{{ line }}</p>
            }
          </div>
          <div hlmItemActions>
            <button
              hlmBtn
              type="button"
              variant="ghost"
              size="icon-xs"
              [attr.aria-label]="'Remove ' + citation.untrusted.sourceTitle"
              (click)="remove(citation.citationId)"
            >
              <ng-icon name="lucideX" aria-hidden="true" />
            </button>
          </div>
          @for (person of unnamed(citation); track person.id) {
            <div hlmAlert class="basis-full border-warning/30 bg-warning/10 text-warning-foreground" role="status">
              <ng-icon name="lucideTriangleAlert" aria-hidden="true" />
              <div hlmAlertTitle>This citation doesn't name {{ person.name }}.</div>
              <div hlmAlertDescription>
                <button hlmBtn type="button" variant="outline" size="xs" [disabled]="adding() !== null" (click)="addPerson(citation, person)">
                  Add {{ person.name }} to it
                </button>
              </div>
            </div>
          }
        </div>
      }
      @if (addFailed(); as text) {
        <hlm-field-error forceShow>{{ text }}</hlm-field-error>
      }
      <hlm-autocomplete autoHighlight [search]="text()" (searchChange)="onSearch($event)" (valueChange)="onChosen($event)">
        <hlm-autocomplete-input
          [inputId]="inputId"
          [placeholder]="chosen().length === 0 ? 'Search sources or the people they name' : 'Add another citation'"
          (focusin)="onOpen()"
          (click)="onOpen()"
        />
        <hlm-autocomplete-content *hlmAutocompletePortal>
          <div hlmAutocompleteList aria-label="Citations">
            @for (group of groups(); track group.heading) {
              <div hlmAutocompleteGroup>
                @if (group.heading) {
                  <div hlmAutocompleteLabel>{{ group.heading }}</div>
                }
                @for (hit of group.items; track hit.citationId) {
                  <hlm-autocomplete-item [value]="hit.citationId">
                    <div class="min-w-0 flex-1">
                      <span>{{ hit.untrusted.sourceTitle }}</span>
                      @if (locator(hit); as where) {
                        <span> · {{ where }}</span>
                      }
                      @if (named(hit); as person) {
                        <span hlmBadge variant="secondary" class="ml-1.5">names {{ person.name }}</span>
                      }
                      @if (details(hit); as line) {
                        <span class="text-muted-foreground block text-xs">{{ line }}</span>
                      }
                    </div>
                  </hlm-autocomplete-item>
                }
              </div>
            }
            @if (noMatches()) {
              <div class="text-muted-foreground px-2 py-1.5 text-sm">No citations match.</div>
            }
            @if (!pending()) {
              @for (source of sourceRows(); track source.id) {
                <hlm-autocomplete-item [value]="sourceRowPrefix + source.id" [attr.data-new-citation-in]="source.id">
                  <ng-icon name="lucidePlus" class="text-muted-foreground" aria-hidden="true" />
                  <span class="min-w-0 truncate">
                    New citation in <span class="font-medium">{{ sourceTitle(source) }}</span>
                  </span>
                </hlm-autocomplete-item>
              }
              <hlm-autocomplete-item [value]="newCitationRow">
                <ng-icon name="lucidePlus" class="text-muted-foreground" aria-hidden="true" />
                {{ sourceRows().length > 0 ? 'New citation in another source…' : 'New citation…' }}
              </hlm-autocomplete-item>
            }
          </div>
        </hlm-autocomplete-content>
      </hlm-autocomplete>
      @if (failed()) {
        <hlm-field-error forceShow>The search failed. Try again.</hlm-field-error>
      }
    </hlm-field>
  `,
})
export class CitationChooser implements OnDestroy {
  /** The people the chosen citations should name; the first is the one whose citations are suggested. */
  readonly people = input<PersonToName[]>([]);
  /** The citation links of the fact or tie being edited, whose citations are chosen to begin with. */
  readonly links = input<CitationLinkView[]>([]);
  /** Fires when the chooser has saved something itself: a person added to a citation, or a new citation. */
  readonly wrote = output<void>();

  protected readonly inputId = `citation-chooser-${nextId++}`;
  protected readonly newCitationRow = newCitationRow;
  protected readonly sourceRowPrefix = sourceRowPrefix;

  private readonly api = inject(ApiService);
  private readonly edits = inject(EditService);
  private readonly dialogs = inject(HlmDialogService);
  private readonly search = new TypedSearch<CitationListItem>((q) => this.api.citations(q, 8));
  private readonly sources = new TypedSearch<SearchHit>((q) => this.api.search(q, 'source', sourceCount));
  private readonly autocomplete = viewChild.required<BrnAutocomplete<string>>(BrnAutocomplete);

  protected readonly text = signal('');
  /** Whether asking for the suggestions failed. */
  private readonly suggestFailed = signal(false);
  protected readonly failed = computed(() => this.search.failed() || this.sources.failed() || this.suggestFailed());
  protected readonly chosen = linkedSignal(() => chosenCitations(this.links()));
  /** The ID of the citation a person is being added to, while that write is open. */
  protected readonly adding = signal<string | null>(null);
  protected readonly addFailed = signal<string | null>(null);

  /** What the list offers before anything is typed, once it has been asked for. */
  private readonly suggestions = signal<{ naming: CitationListItem[]; recent: CitationListItem[] } | null>(null);
  private suggesting: Subscription | null = null;

  protected readonly locator = citationLocator;

  private readonly searching = computed(() => this.text().trim().length >= 2);
  /**
   * Whether a search is still to answer the text in the box. Until it does, the hits are the last search's, so the list
   * offers no row: Enter would otherwise take a hit for text no longer there, or New citation.
   */
  protected readonly pending = computed(() => {
    const text = this.text().trim();
    // A source search that failed counts as answered with no sources, so the citations found are still offered.
    return this.searching() && (this.search.answered() !== text || (!this.sources.failed() && this.sources.answered() !== text));
  });
  /** The sources whose title matches the text, each offered as a row that makes a new citation in it. */
  protected readonly sourceRows = computed<SearchHit[]>(() =>
    this.searching() && !this.pending() && this.sources.answered() === this.text().trim() ? (this.sources.hits() ?? []) : [],
  );

  protected readonly groups = computed<OptionGroup[]>(() => {
    const taken = new Set(this.chosen().map((c) => c.citationId));
    const fresh = (items: CitationListItem[]) => items.filter((item) => !taken.has(item.citationId));
    if (this.pending()) {
      return [];
    }
    if (this.searching()) {
      const hits = fresh(this.search.hits() ?? []);
      // Citations that name the person come first, each part keeping the newest-first order the server gave.
      return [{ heading: null, items: [...hits.filter((hit) => this.named(hit) !== null), ...hits.filter((hit) => this.named(hit) === null)] }];
    }
    const found = this.suggestions();
    if (found === null) {
      return [];
    }
    const naming = fresh(found.naming);
    const namingIds = new Set(naming.map((item) => item.citationId));
    const recent = fresh(found.recent).filter((item) => !namingIds.has(item.citationId));
    return [
      { heading: `Names ${this.people()[0]?.name}`, items: naming },
      { heading: 'Recent', items: recent },
    ].filter((group) => group.items.length > 0);
  });
  protected readonly noMatches = computed(
    () => this.searching() && !this.pending() && this.groups().every((group) => group.items.length === 0),
  );

  constructor() {
    // Spartan highlights the first row as the text changes, but the search answers a moment later, so until then the
    // first row is New citation. Once the hits arrive and are drawn, the first of them is highlighted, for Enter to take.
    const injector = inject(Injector);
    effect(() => {
      if (!this.searching() || this.pending()) {
        return;
      }
      afterNextRender(
        () => {
          const autocomplete = this.autocomplete();
          if (autocomplete.isExpanded()) {
            autocomplete.keyManager.setFirstItemActive();
          }
        },
        { injector },
      );
    });
  }

  /** The citations chosen, in the order they were chosen. */
  value(): { citationId: string }[] {
    return this.chosen().map((c) => ({ citationId: c.citationId }));
  }

  /**
   * The IDs of the citations chosen, sorted, for telling whether the user changed them: adding a person to one changes
   * nothing here, and removing a citation and choosing it again undoes itself.
   */
  entered(): string[] {
    return this.chosen()
      .map((c) => c.citationId)
      .sort();
  }

  /**
   * The citations chosen that `links` does not cite, and the links to citations no longer chosen: only what the user
   * changed, so that a link made elsewhere since the links were read is left alone.
   */
  changes(): CitationChanges {
    const chosen = new Set(this.chosen().map((c) => c.citationId));
    const linked = new Set(this.links().map((l) => l.citationId));
    return {
      addCitations: [...chosen].filter((id) => !linked.has(id)).map((citationId) => ({ citationId })),
      removeCitationLinkIds: this.links().filter((l) => !chosen.has(l.citationId)).map((l) => l.citationLinkId),
    };
  }

  ngOnDestroy(): void {
    this.search.cancel();
    this.sources.cancel();
    this.suggesting?.unsubscribe();
  }

  /** The first of `people` the citation names, or null. */
  protected named(citation: CitationListItem): PersonToName | null {
    return this.people().find((person) => citation.personIds.includes(person.id)) ?? null;
  }

  /** The people the citation does not name. */
  protected unnamed(citation: CitationListItem): PersonToName[] {
    return this.people().filter((person) => !citation.personIds.includes(person.id));
  }

  protected sourceTitle(source: SearchHit): string {
    return source.untrusted.nameAsWritten ?? '(untitled)';
  }

  /** The record date and the names the citation writes, as one line, or null when it has neither. */
  protected details(citation: CitationListItem): string | null {
    const parts = [citation.date ? formatDate(citation.date.normalized) : null, citation.untrusted.names.join(', ') || null];
    return parts.filter((part) => part !== null).join(' · ') || null;
  }

  /** Opens the list when the box is focused or clicked, so the suggestions show before anything is typed. */
  protected onOpen(): void {
    this.suggest();
    this.autocomplete().open();
  }

  protected onSearch(text: string): void {
    this.text.set(text);
    this.search.runSoon(text);
    this.sources.runSoon(text);
  }

  /** Takes the row chosen, then empties the box for the next one. */
  protected onChosen(value: string | null | undefined): void {
    if (!value) {
      return;
    }
    const typed = this.text().trim();
    const citation = this.groups()
      .flatMap((group) => group.items)
      .find((item) => item.citationId === value);
    const source = value.startsWith(sourceRowPrefix) ? this.sourceRows().find((hit) => sourceRowPrefix + hit.id === value) : undefined;
    this.autocomplete().resetValue();
    if (value === newCitationRow) {
      this.openNew(typed, null);
    } else if (source) {
      this.openNew('', { id: source.id, title: this.sourceTitle(source) });
    } else if (citation) {
      this.add(citation);
    }
  }

  protected remove(citationId: string): void {
    this.chosen.update((chosen) => chosen.filter((c) => c.citationId !== citationId));
  }

  /** Adds a name for the person to the citation, linked to them, so the citation names who the fact is about. */
  protected addPerson(citation: CitationListItem, person: PersonToName): void {
    this.adding.set(citation.citationId);
    this.addFailed.set(null);
    this.edits.addCitationName(citation.citationId, { nameAsWritten: person.name, notes: null, personId: person.id }).subscribe({
      next: () => {
        this.adding.set(null);
        this.wrote.emit();
        this.chosen.update((chosen) =>
          chosen.map((c) =>
            c.citationId === citation.citationId
              ? { ...c, personIds: [...c.personIds, person.id], untrusted: { ...c.untrusted, names: [...c.untrusted.names, person.name] } }
              : c,
          ),
        );
      },
      error: (error: unknown) => {
        this.adding.set(null);
        this.addFailed.set(writeMessage(error));
      },
    });
  }

  private add(citation: CitationListItem): void {
    this.chosen.update((chosen) => (chosen.some((c) => c.citationId === citation.citationId) ? chosen : [...chosen, citation]));
  }

  /**
   * Opens the dialog that makes a citation, over the one this chooser is in, and chooses the citation it makes. The
   * source is the one given, or one still to choose that starts from the text typed.
   */
  private openNew(typed: string, source: NewCitationContext['source']): void {
    const context: NewCitationContext = { sourceText: typed, source, people: this.people() };
    openEditDialog<CitationListItem>(
      this.dialogs,
      NewCitationDialog,
      context,
      (made) => {
        this.wrote.emit();
        this.add(made);
      },
      'sm:max-w-md',
    );
  }

  /** Asks once for the citations that name the first person and the newest citations. */
  private suggest(): void {
    if (this.suggestions() !== null || this.suggesting !== null) {
      return;
    }
    const person = this.people()[0];
    this.suggestFailed.set(false);
    this.suggesting = forkJoin({
      naming: person ? this.api.citations(null, suggestionCount, person.id) : of({ results: [], truncated: false }),
      recent: this.api.citations(null, suggestionCount),
    }).subscribe({
      next: ({ naming, recent }) => this.suggestions.set({ naming: naming.results, recent: recent.results }),
      error: () => {
        this.suggesting = null;
        this.suggestFailed.set(true);
      },
    });
  }
}
