import { Component, computed, inject, viewChild } from '@angular/core';
import { ApiService } from '../core/api.service';
import { EditService } from '../core/edit.service';
import { ListFailed } from '../core/list-failed';
import { loadOnOpen } from '../core/route-load';
import { PersonChoiceCard } from '../preferences/person-choice-card';

/** The card where an admin chooses the person whose family the home page starts from. */
@Component({
  selector: 'app-starting-person-card',
  imports: [ListFailed, PersonChoiceCard],
  host: { class: 'block' },
  template: `
    @if (settings.state(); as current) {
      @if (current.status === 'failed') {
        <app-list-failed what="the starting person" (again)="settings.reload()" />
      } @else if (current.status === 'ready') {
        <app-person-choice-card heading="Starting person" [given]="current.value.startingPerson" [save]="save">
          The home page starts from this person's family for anyone who has not said who they are. Someone who died long ago shows to everyone; a living person may be hidden from guests and the public.
        </app-person-choice-card>
      }
    }
  `,
})
export class StartingPersonCard {
  private readonly api = inject(ApiService);
  private readonly edit = inject(EditService);

  protected readonly settings = loadOnOpen(() => this.api.adminHome());
  private readonly choice = viewChild(PersonChoiceCard);
  /** Whether the card holds a choice not yet saved. */
  readonly dirty = computed(() => this.choice()?.dirty() ?? false);

  protected readonly save = (personId: string | null) => this.edit.setStartingPerson(personId);
}
