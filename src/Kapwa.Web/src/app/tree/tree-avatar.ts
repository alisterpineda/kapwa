import { Component, input } from '@angular/core';
import { TreePersonView } from '../core/models';
import { PersonAvatar } from '../persons/person-avatar';

/** A person's photo in the tree, or their deterministic marble-and-initials avatar when they have none, in a box or, larger, in its card. */
@Component({
  selector: 'app-tree-avatar',
  imports: [PersonAvatar],
  host: { class: 'contents' },
  template: `
    <app-person-avatar
      [personId]="person().personId"
      [photoKey]="person().photoKey"
      [name]="person().untrusted.nameAsWritten"
      [size]="size()"
    />
  `,
})
export class TreeAvatar {
  readonly person = input.required<TreePersonView>();
  readonly size = input<'default' | 'lg'>('default');
}
