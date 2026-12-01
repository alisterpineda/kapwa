import { Component, inject, signal } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { ApiService, TreeSummary } from '../core/api.service';

@Component({
  imports: [RouterLink],
  template: `
    @if (trees(); as list) {
      @if (list.length === 0) {
        <p>No trees yet. Create one over MCP.</p>
      } @else {
        <ul>
          @for (tree of list; track tree.id) {
            <li><a [routerLink]="['/trees', tree.id]">{{ tree.name }}</a></li>
          }
        </ul>
      }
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
