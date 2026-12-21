import { Component, computed, input } from '@angular/core';
import { HlmAvatarImports } from '@spartan-ng/helm/avatar';
import { photoUrl } from '../core/api.service';
import { nameInitials } from '../core/labels';
import { TreePersonView } from '../core/models';

/** A person's photo in the tree, or their initials when they have none, in a box or, larger, in its card. */
@Component({
  selector: 'app-tree-avatar',
  imports: [HlmAvatarImports],
  host: { class: 'contents' },
  template: `
    <span hlmAvatar [size]="size()" aria-hidden="true">
      @if (photo(); as src) {
        <img hlmAvatarImage [src]="src" alt="" />
      }
      <span hlmAvatarFallback class="font-medium {{ size() === 'lg' ? 'text-sm' : 'text-xs' }}">{{ initials() }}</span>
    </span>
  `,
})
export class TreeAvatar {
  readonly person = input.required<TreePersonView>();
  readonly size = input<'default' | 'lg'>('default');

  protected readonly initials = computed(() => nameInitials(this.person().untrusted.nameAsWritten));
  protected readonly photo = computed(() => {
    const { personId, photoKey } = this.person();
    return photoKey ? photoUrl(personId, photoKey) : null;
  });
}
