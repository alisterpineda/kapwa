import { Component, input } from '@angular/core';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideUserRound } from '@ng-icons/lucide';
import { HlmAvatarImports } from '@spartan-ng/helm/avatar';
import { photoUrl } from '../core/api.service';

/** A person's photo as a circle, or an empty avatar when they have none. */
@Component({
  selector: 'app-person-photo',
  imports: [HlmAvatarImports, NgIcon],
  providers: [provideIcons({ lucideUserRound })],
  host: { class: 'contents' },
  template: `
    <span hlmAvatar class="size-16">
      @if (photo(); as photo) {
        <img hlmAvatarImage [src]="photoUrl(personId(), photo.key)" [alt]="'Photo of ' + name()" />
      }
      <span hlmAvatarFallback><ng-icon name="lucideUserRound" class="text-2xl" aria-hidden="true" /></span>
    </span>
  `,
})
export class PersonPhoto {
  readonly personId = input.required<string>();
  readonly photo = input.required<{ key: string } | null | undefined>();
  readonly name = input.required<string>();

  protected readonly photoUrl = photoUrl;
}
