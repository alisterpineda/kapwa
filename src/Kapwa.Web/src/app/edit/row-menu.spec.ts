import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { HlmDropdownMenuImports } from '@spartan-ng/helm/dropdown-menu';
import { clearOverlays, openRowMenu } from '../testing/dialog';
import { RowMenu } from './row-menu';

@Component({
  imports: [RowMenu, HlmDropdownMenuImports],
  template: `
    <app-row-menu label="Actions" [menu]="menu" [data]="{ $implicit: row() }" />
    <ng-template #menu let-row>
      <hlm-dropdown-menu><button hlmDropdownMenuItem type="button" (triggered)="taken = row">Edit</button></hlm-dropdown-menu>
    </ng-template>
  `,
})
class Host {
  readonly row = signal('first');
  taken = '';
}

describe('RowMenu', () => {
  afterEach(() => clearOverlays());

  it('acts on the row as it is now when the menu was opened before the row changed', async () => {
    const fixture = TestBed.createComponent(Host);
    await fixture.whenStable();
    openRowMenu(fixture.nativeElement)[0].click();
    expect(fixture.componentInstance.taken).toBe('first');

    fixture.componentInstance.row.set('second');
    await fixture.whenStable();
    openRowMenu(fixture.nativeElement)[0].click();
    expect(fixture.componentInstance.taken).toBe('second');
  });
});
