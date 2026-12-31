import { Component, computed, inject, input } from '@angular/core';
import { HlmAvatarImports } from '@spartan-ng/helm/avatar';
import { photoUrl } from '../core/api.service';
import { nameInitials, unnamedPersonName } from '../core/labels';
import { TreePersonView } from '../core/models';
import { AppTheme } from '../core/theme';
import { avatarMarble } from './avatar-marble';

export type PersonAvatarSize = 'sm' | 'default' | 'lg' | 'xl';

/**
 * A person's photo as a circle, or a deterministic marble-and-initials avatar seeded by `personId` when they have none.
 */
@Component({
  selector: 'app-person-avatar',
  imports: [HlmAvatarImports],
  host: { class: 'contents' },
  template: `
    <span
      hlmAvatar
      [size]="hlmSize()"
      [class]="size() === 'xl' ? 'size-16' : ''"
      [attr.aria-hidden]="photo() && alt() ? null : 'true'"
    >
      @if (photo(); as src) {
        <img hlmAvatarImage [src]="src" [alt]="alt()" />
      }
      <span hlmAvatarFallback class="relative overflow-hidden p-0" aria-hidden="true">
        <svg viewBox="0 0 100 100" class="absolute inset-0 size-full" aria-hidden="true">
          <defs>
            @for (pool of marble().pools; track $index) {
              <radialGradient [attr.id]="uid + '_' + $index" [attr.cx]="pool.cx + '%'" [attr.cy]="pool.cy + '%'" [attr.r]="pool.r + '%'">
                <stop offset="0%" [attr.stop-color]="pool.color" [attr.stop-opacity]="pool.opacity" />
                <stop offset="100%" [attr.stop-color]="pool.color" stop-opacity="0" />
              </radialGradient>
            }
          </defs>
          <rect width="100" height="100" [attr.fill]="marble().base" />
          @for (pool of marble().pools; track $index) {
            <rect width="100" height="100" [attr.fill]="'url(#' + uid + '_' + $index + ')'" />
          }
        </svg>
        <span class="relative font-semibold leading-none" [class]="textClass()" [style.color]="marble().ink">{{ initials() }}</span>
      </span>
    </span>
  `,
})
export class PersonAvatar {
  private static nextUid = 0;

  private readonly theme = inject(AppTheme);
  protected readonly uid = `pa${++PersonAvatar.nextUid}`;

  readonly person = input<TreePersonView | null>(null);
  readonly personId = input<string | null>(null);
  readonly photoKey = input<string | null | undefined>(null);
  readonly name = input<string | null | undefined>(null);
  readonly size = input<PersonAvatarSize>('default');
  readonly alt = input<string>('');

  private readonly resolvedId = computed(() => this.person()?.personId ?? this.personId() ?? '');
  private readonly resolvedPhotoKey = computed(() => this.person()?.photoKey ?? this.photoKey());
  private readonly resolvedName = computed(() => this.person()?.untrusted.nameAsWritten ?? this.name());

  protected readonly hlmSize = computed<'sm' | 'default' | 'lg'>(() => {
    const size = this.size();
    return size === 'xl' ? 'default' : size;
  });

  protected readonly textClass = computed(() => {
    switch (this.size()) {
      case 'sm':
        return 'text-[10px]';
      case 'default':
        return 'text-xs';
      case 'lg':
        return 'text-sm';
      case 'xl':
        return 'text-2xl';
    }
  });

  protected readonly initials = computed(() => {
    const raw = this.resolvedName();
    return nameInitials(raw === unnamedPersonName ? null : raw);
  });

  protected readonly photo = computed(() => {
    const key = this.resolvedPhotoKey();
    const id = this.resolvedId();
    return key && id ? photoUrl(id, key) : null;
  });

  protected readonly marble = computed(() => avatarMarble(this.resolvedId(), this.theme.dark()));
}
