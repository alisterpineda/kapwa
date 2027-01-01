import { Component, computed, inject, signal } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideCamera, lucideExternalLink, lucideMap, lucidePlus, lucideTreeDeciduous, lucideWaypoints } from '@ng-icons/lucide';
import { HlmDialogService } from '@spartan-ng/helm/dialog';
import { Observable, Subject, map, of } from 'rxjs';
import type { ComponentType } from '@angular/cdk/portal';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmSeparator } from '@spartan-ng/helm/separator';
import { HlmDropdownMenuImports } from '@spartan-ng/helm/dropdown-menu';
import { HlmTabsImports } from '@spartan-ng/helm/tabs';
import { RecordActions } from '../edit/record-actions';
import { RowMenu } from '../edit/row-menu';
import { ApiService } from '../core/api.service';
import { EditService, writeMessage } from '../core/edit.service';
import { AssociationView, CoupleView, ExternalIdView, NameView, NewRelative, PersonView, PossibleMatchView, MemoTableItem } from '../core/models';
import { isDeadByOwnFacts, label } from '../core/labels';
import { SessionService } from '../core/session.service';
import { Site } from '../core/site';
import { Toasts } from '../core/toasts';
import { loadMergeableByRoute, loadOn, namePageWhenLoaded, readyValue, scrollToFragmentWhenReady } from '../core/route-load';
import { rememberOpened } from '../core/kept-records';
import { LoadFailed } from '../core/load-failed';
import { MissingRecord } from '../core/missing-record';
import { ConfirmContext, Confirmations } from '../edit/confirm-dialog';
import type { EditDialog } from '../edit/dialog-changes';
import { confirmThen, openReloadingDialog } from '../edit/open-dialog';
import { FactDialog, factContext } from '../edit/fact-dialog';
import { RelationshipDialog, relationshipContext } from '../edit/relationship-dialog';
import { PersonDetailsDialog } from './person-details-dialog';
import { PersonHeader } from './person-header';
import { PinButton } from '../core/pin-button';
import { RailNotes } from '../core/rail-notes';
import { LinkedMemos } from '../memos/linked-memos';
import { AssociationDialog } from './association-dialog';
import { AssociationsRail } from './associations-rail';
import { FamilyRail } from './family-rail';
import { LifeList } from './life-list';
import { CitationsView } from './citations-view';
import { ClosestKin, closestKin, yourWord } from './kinship-lines';
import { citationCount, factTitle, isOwnFact, personName, relatedName, writtenAs } from './person-lines';
import { PhotoDialog } from './photo-dialog';
import { NameWithParts } from './name-with-parts';
import { PersonNameDialog } from './person-name-dialog';
import { PersonAvatar } from './person-avatar';
import { PossibleMatchDialog } from './possible-match-dialog';
import { PossibleMatchesRail } from './possible-matches-rail';
import { ExternalIdDialog } from './external-id-dialog';
import { externalIdUrl } from './external-ids';
import { AddFactDialog, personFactTypes } from './add-fact-dialog';
import { CoupleFactDialog } from './couple-fact-dialog';
import { RelativeDialog } from './relative-dialog';
import { IssueNotice } from '../issues/issue-notice';

@Component({
  imports: [IssueNotice, NameWithParts, PersonAvatar, LoadFailed, MissingRecord, RouterLink, NgIcon, HlmButton, HlmDropdownMenuImports, HlmSeparator, HlmTabsImports, PinButton, RecordActions, RowMenu, PersonHeader, LifeList, CitationsView, FamilyRail, PossibleMatchesRail, AssociationsRail, RailNotes, LinkedMemos],
  providers: [provideIcons({ lucideCamera, lucideExternalLink, lucideMap, lucidePlus, lucideTreeDeciduous, lucideWaypoints })],
  templateUrl: './person.page.html',
})
export class PersonPage {
  protected readonly session = inject(SessionService);
  protected readonly site = inject(Site);
  private readonly api = inject(ApiService);
  private readonly edits = inject(EditService);
  private readonly dialogs = inject(HlmDialogService);
  private readonly confirmations = inject(Confirmations);
  private readonly toasts = inject(Toasts);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  /** Fires when a write has succeeded, or the user asks after a failed load, so the page loads again. */
  protected readonly again = new Subject<void>();

  protected readonly state = loadMergeableByRoute(
    'personId',
    (id) => this.api.person(id),
    (keptId) => void this.router.navigate(['/persons', keptId], { replaceUrl: true, queryParamsHandling: 'preserve', preserveFragment: true }),
    this.again,
  );
  protected readonly readyPerson = readyValue(this.state);

  /** The memos last read, and whose they are: a fact two people share must not show one's on the other's page. */
  private readonly keptMemos = signal<{ personId: string; memos: MemoTableItem[] } | null>(null);
  /** The memos linked to the person shown, none until they are read. */
  protected readonly memos = computed(() => {
    const kept = this.keptMemos();
    return kept && kept.personId === this.readyPerson()?.id ? kept.memos : [];
  });

  /** The person in the tree the user has said they are, and null while they have not. */
  private readonly selfId = computed(() => this.session.user()?.personId ?? null);
  /** The person as read and who the user is; a new one each time either changes, so the relationship is read again. */
  private readonly kinAsked = computed(() => ({ person: this.readyPerson(), selfId: this.selfId() }));
  /** The closest way the person shown is related to the user, as last read, and what it was read for. */
  private readonly kinRead = loadOn<
    { person: PersonView | null; selfId: string | null },
    { person: PersonView; selfId: string; kin: ClosestKin } | null
  >(
    toObservable(this.kinAsked),
    ({ person, selfId }) =>
      person && selfId && selfId !== person.id
        ? this.api.kinship(selfId, person.id).pipe(map((view) => ({ person, selfId, kin: closestKin(view) })))
        : of(null),
    () => null,
    null,
  );
  /**
   * What the header says the person is to the user, nothing while that is read. An answer counts only for the very read
   * of the person it was asked for, so none shows on another person's page.
   */
  protected readonly kin = computed(() => {
    const { person, selfId } = this.kinAsked();
    if (!person || !selfId) {
      return null;
    }
    if (person.id === selfId) {
      return { text: 'This is you', link: null };
    }
    const read = this.kinRead();
    if (read?.person !== person || read.selfId !== selfId || !read.kin) {
      return null;
    }
    return read.kin === 'same' ? { text: 'Possibly the same person as you', link: null } : { text: yourWord(read.kin), link: read.kin.kin };
  });

  /** Whom the Relationship button compares: the user with the person shown, or that person with nobody yet when the user is not known. */
  protected readonly comparing = computed(() => {
    const { person, selfId } = this.kinAsked();
    return selfId && selfId !== person?.id ? { from: selfId, to: person?.id } : { from: person?.id, to: undefined };
  });

  private readonly viewParam = toSignal(this.route.queryParamMap, { requireSync: true });
  private readonly fragment = toSignal(this.route.fragment, { requireSync: true });
  /** Whether the facts and relationships show by citation: asked for in the address, unless the address names an element of Life. */
  protected readonly showCitations = computed(() => this.viewParam().get('view') === 'citations' && !this.fragment());

  protected readonly personName = personName;
  protected readonly label = label;
  protected readonly personFactTypes = personFactTypes;
  protected readonly writtenAs = writtenAs;
  protected readonly citationCount = citationCount;
  protected readonly externalIdUrl = externalIdUrl;

  constructor() {
    scrollToFragmentWhenReady(this.state);
    namePageWhenLoaded(this.state, 'personId', personName);
    rememberOpened('person', computed(() => this.readyPerson()?.id ?? null));
  }

  /** Shows the tab named `life` or `citations`, keeping the choice in the address and replacing the address in the history. */
  protected showView(view: string): void {
    void this.router.navigate([], {
      relativeTo: this.route,
      queryParams: { view: view === 'citations' ? 'citations' : null },
      queryParamsHandling: 'merge',
      replaceUrl: true,
    });
  }

  protected keepMemos(personId: string, memos: MemoTableItem[]): void {
    this.keptMemos.set({ personId, memos });
  }

  protected editDetails(person: PersonView): void {
    this.open(PersonDetailsDialog, { personId: person.id, sex: person.sex, notes: person.untrusted.notes });
  }

  protected addName(person: PersonView): void {
    this.open(PersonNameDialog, { personId: person.id });
  }

  protected editPhoto(person: PersonView): void {
    const deceased = isDeadByOwnFacts(person.lifeStatus);
    this.open(PhotoDialog, { personId: person.id, personName: personName(person), deceased, photo: person.photo }, 'sm:max-w-2xl');
  }

  protected editName(person: PersonView, name: NameView): void {
    this.open(PersonNameDialog, { personId: person.id, name });
  }

  protected removeName(name: NameView): void {
    this.confirm(
      { title: 'Remove name', text: `Remove the name "${name.untrusted.nameAsWritten ?? ''}" from this person?`, confirmLabel: 'Remove' },
      () => this.edits.deletePersonName(name.id),
      () => this.again.next(),
      'Could not remove the name',
    );
  }

  protected addExternalId(person: PersonView): void {
    this.open(ExternalIdDialog, { personId: person.id });
  }

  protected editExternalId(person: PersonView, externalId: ExternalIdView): void {
    this.open(ExternalIdDialog, { personId: person.id, externalId });
  }

  protected removeExternalId(externalId: ExternalIdView): void {
    this.confirm(
      { title: 'Remove external ID', text: `Remove the ${label(externalId.system)} ID ${externalId.untrusted.value} from this person?`, confirmLabel: 'Remove' },
      () => this.edits.deleteExternalId(externalId.id),
      () => this.again.next(),
      'Could not remove the external ID',
    );
  }

  /** Puts a name first by sending the full order of the person's names with it at the front. */
  protected makePreferred(person: PersonView, name: NameView): void {
    const ids = [name.id, ...person.names.filter((n) => n.id !== name.id).map((n) => n.id)];
    this.sendOrder(this.edits.orderPersonNames(person.id, ids));
  }

  /** Puts a fact first among the person's own facts of its type, the others after it in their current order. */
  protected makeFactPreferred(person: PersonView, fact: Fact): void {
    const others = person.facts.filter((f) => f.type === fact.type && f.id !== fact.id && isOwnFact(person, f));
    this.sendOrder(this.edits.orderPersonFacts(person.id, [fact.id, ...others.map((f) => f.id)]));
  }

  /** Sends a new order, reloading the page when it is taken and saying in a toast why when it is refused. */
  private sendOrder(request: Observable<void>): void {
    request.subscribe({
      next: () => this.again.next(),
      error: (error: unknown) => this.toasts.error('Could not change the order', writeMessage(error)),
    });
  }

  protected addFact(person: PersonView, type: string): void {
    this.open(AddFactDialog, { personId: person.id, personName: personName(person), type });
  }

  protected addRelative(person: PersonView, relation: NewRelative['relation']): void {
    this.open(RelativeDialog, { personId: person.id, relation, personName: personName(person) });
  }

  protected addCoupleFact(person: PersonView, couple: CoupleView, type: string): void {
    this.open(CoupleFactDialog, {
      personId: person.id,
      otherPersonId: couple.person.personId,
      names: `${personName(person)} and ${relatedName(couple.person)}`,
      type,
    });
  }

  protected addAssociation(person: PersonView): void {
    this.open(AssociationDialog, { personId: person.id, personName: personName(person) });
  }

  protected editAssociation(person: PersonView, association: AssociationView): void {
    this.open(AssociationDialog, { personId: person.id, personName: personName(person), association });
  }

  protected deleteAssociation(association: AssociationView): void {
    const associationId = association.associationId;
    if (associationId === null) {
      return;
    }
    this.confirm(
      { title: 'Delete association', text: 'Delete this association? Its citation links are deleted with it.', confirmLabel: 'Delete' },
      () => this.edits.deleteAssociation(associationId),
      () => this.again.next(),
      'Could not delete the association',
    );
  }

  protected addPossibleMatch(person: PersonView): void {
    this.open(PossibleMatchDialog, { personId: person.id, personName: personName(person) });
  }

  protected editPossibleMatch(person: PersonView, match: PossibleMatchView): void {
    this.open(PossibleMatchDialog, { personId: person.id, personName: personName(person), match });
  }

  /** Opens the merge of the other person of a match into the one shown: the merge page removes the one in its path. */
  protected mergeMatched(person: PersonView, match: PossibleMatchView): void {
    void this.router.navigate(['/persons', match.otherPerson.personId, 'merge'], { queryParams: { into: person.id } });
  }

  protected deletePossibleMatch(person: PersonView, match: PossibleMatchView): void {
    this.confirm(
      {
        title: 'Delete possible match',
        text: `Delete the possible match between ${personName(person)} and ${relatedName(match.otherPerson)}? Both people stay as they are.`,
        confirmLabel: 'Delete',
      },
      () => this.edits.deletePossibleMatch(match.id),
      () => this.again.next(),
      'Could not delete the possible match',
    );
  }

  protected editFact(person: PersonView, fact: Fact): void {
    this.open(FactDialog, factContext(fact, factTitle(person, fact), person.id));
  }

  protected editRelationship(person: PersonView, rel: PersonView['relationships'][number]): void {
    this.open(RelationshipDialog, relationshipContext(rel, { id: person.id, name: personName(person) }));
  }

  protected merge(person: PersonView): void {
    void this.router.navigate(['/persons', person.id, 'merge']);
  }

  protected deletePerson(person: PersonView): void {
    this.confirm(
      {
        title: 'Delete person',
        text: 'This deletes the person with their names, external IDs and possible matches, the facts, relationships and associations they are on and those rows\' citation links. Names in citations that point at them are unlinked and stay in their citations.',
        confirmLabel: 'Delete person',
      },
      () => this.edits.deletePerson(person.id),
      () => void this.router.navigateByUrl('/persons'),
      'Could not delete the person',
    );
  }

  private open(component: ComponentType<EditDialog>, context: object, width?: string): void {
    openReloadingDialog(this.dialogs, component, context, () => this.again.next(), width);
  }

  /** Asks, then runs the action; a refusal shows in a toast under `failedTitle`, since there is no dialog to say it in. */
  private confirm(context: ConfirmContext, action: () => Observable<unknown>, done: () => void, failedTitle: string): void {
    confirmThen(this.confirmations, context, action, done, (message) => this.toasts.error(failedTitle, message));
  }
}

type Fact = PersonView['facts'][number];
