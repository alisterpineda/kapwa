import { Component, inject, signal } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { HlmCardImports } from '@spartan-ng/helm/card';
import { ApiService, TreeSummary } from '../core/api.service';

@Component({
  imports: [RouterLink, HlmCardImports],
  template: `
    @if (trees(); as list) {
      <section hlmCard>
        <header hlmCardHeader>
          <h2 hlmCardTitle>Trees</h2>
        </header>
        <div hlmCardContent>
          @if (list.length === 0) {
            <p class="text-muted-foreground">No trees yet. Create one over MCP.</p>
          } @else {
            <ul class="divide-y divide-border">
              @for (tree of list; track tree.id) {
                <li class="py-1.5"><a class="font-medium hover:underline" [routerLink]="['/trees', tree.id]">{{ tree.name }}</a></li>
              }
            </ul>
          }
        </div>
      </section>
    }
  `,
})
export class TreeListPage {
  private readonly router = inject(Router);
  protected readonly trees = signal<TreeSummary[] | null>(null);

  constructor() {
    inject(ApiService)
      .trees()
      .subscribe((list) => {
        if (list.length === 1) {
          void this.router.navigate(['/trees', list[0].id], { replaceUrl: true });
        } else {
          this.trees.set(list);
        }
      });
  }
}
