import { Component, Injectable, inject, input } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router } from '@angular/router';
import { Subject } from 'rxjs';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmInput } from '@spartan-ng/helm/input';

/** Fires when the text already in the URL is searched for again, which the router ignores. */
@Injectable({ providedIn: 'root' })
export class SearchResubmit {
  private readonly subject = new Subject<void>();

  readonly requests = this.subject.asObservable();

  next(): void {
    this.subject.next();
  }
}

@Component({
  selector: 'app-search-box',
  imports: [HlmButton, HlmInput],
  template: `
    <form class="flex gap-2" (submit)="submit($event, box.value)">
      <label for="person-search" class="sr-only">Search persons by name</label>
      <input
        #box
        hlmInput
        id="person-search"
        type="search"
        name="q"
        placeholder="Search persons by name"
        [value]="query()"
      />
      <button hlmBtn type="submit" variant="outline" size="sm">Search</button>
    </form>
  `,
})
export class SearchBox {
  readonly treeId = input.required<string>();

  private readonly router = inject(Router);
  private readonly resubmit = inject(SearchResubmit);
  private readonly queryParams = toSignal(inject(ActivatedRoute).queryParamMap);

  protected readonly query = () => this.queryParams()?.get('q') ?? '';

  protected submit(event: Event, text: string): void {
    event.preventDefault();
    const target = this.router.createUrlTree(['/trees', this.treeId()], { queryParams: { q: text } });
    if (this.router.serializeUrl(target) === this.router.serializeUrl(this.router.parseUrl(this.router.url))) {
      this.resubmit.next();
      return;
    }
    void this.router.navigateByUrl(target);
  }
}
