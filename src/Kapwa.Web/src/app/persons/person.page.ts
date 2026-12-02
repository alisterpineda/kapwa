import { Component, inject } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { ApiService } from '../core/api.service';
import { PersonView } from '../core/models';
import { loadByRoute, readyValue, scrollToFragmentWhenReady } from '../core/route-load';
import { RecordRef } from '../core/record-ref';
import { CitationList } from './citation-list';

@Component({
  imports: [RouterLink, RecordRef, CitationList],
  templateUrl: './person.page.html',
})
export class PersonPage {
  private readonly api = inject(ApiService);
  private readonly params = toSignal(inject(ActivatedRoute).paramMap);

  protected readonly treeId = () => this.params()?.get('treeId') ?? '';
  protected readonly state = loadByRoute((params) =>
    this.api.person(params.get('treeId') ?? '', params.get('personId') ?? ''),
  );
  protected readonly readyPerson = readyValue(this.state);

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
