import { Component, computed, inject } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { ApiService } from '../core/api.service';
import { PersonView } from '../core/models';
import { loadByRoute, scrollToFragmentWhenReady } from '../core/route-load';
import { SupportList } from './support-list';

@Component({
  imports: [RouterLink, SupportList],
  templateUrl: './person.page.html',
})
export class PersonPage {
  private readonly api = inject(ApiService);
  private readonly params = toSignal(inject(ActivatedRoute).paramMap);

  protected readonly treeId = () => this.params()?.get('treeId') ?? '';
  protected readonly state = loadByRoute((params) =>
    this.api.person(params.get('treeId') ?? '', params.get('personId') ?? ''),
  );
  protected readonly readyPerson = computed(() => {
    const state = this.state();
    return state.status === 'ready' ? state.value : null;
  });

  constructor() {
    scrollToFragmentWhenReady(this.state);
  }

  protected factDate(fact: PersonView['facts'][number]): string | null {
    return fact.date?.normalized ?? fact.untrusted.dateAsWritten;
  }

  protected factPlace(fact: PersonView['facts'][number]): string | null {
    return fact.place?.untrusted.name ?? fact.untrusted.placeAsWritten;
  }
}
