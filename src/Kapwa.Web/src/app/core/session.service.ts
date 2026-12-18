import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Injectable, computed, inject, signal } from '@angular/core';
import { Router } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { ApiService } from './api.service';
import { Toasts } from './toasts';

/** What a user may do: an admin and an editor read and write, a viewer reads, and `none` waits for an admin. */
export type Role = 'admin' | 'editor' | 'viewer' | 'none';

export interface SessionUser {
  userId: string;
  userName: string;
  role: Role;
  /** The version of Kapwa the API is running, such as `0.1.0+abc1234`; absent when the API does not say. */
  version?: string;
}

@Injectable({ providedIn: 'root' })
export class SessionService {
  private readonly http = inject(HttpClient);
  private readonly api = inject(ApiService);
  private readonly router = inject(Router);
  private readonly toasts = inject(Toasts);

  readonly user = signal<SessionUser | null>(null);

  /**
   * Whether an admin has opened the tree to read without a role. It is asked only of someone who has no role to read
   * with: a visitor with no session, or a user whose role is `none`.
   */
  readonly publicAccess = signal(false);

  /** Whether the tree may be read: with a role of viewer or above, or by anyone while public access is on. */
  readonly canRead = computed(() => {
    const role = this.user()?.role;
    return role === 'viewer' || role === 'editor' || role === 'admin' || this.publicAccess();
  });

  /** Whether records may be added, changed and deleted. */
  readonly canEdit = computed(() => {
    const role = this.user()?.role;
    return role === 'editor' || role === 'admin';
  });

  readonly isAdmin = computed(() => this.user()?.role === 'admin');

  /** The signed-in user, or null when there is no session. */
  async load(): Promise<SessionUser | null> {
    let user: SessionUser | null;
    try {
      user = await firstValueFrom(this.http.get<SessionUser>('/api/auth/me'));
    } catch (error) {
      if (!(error instanceof HttpErrorResponse && error.status === 401)) {
        throw error;
      }
      user = null;
    }
    if (!user || user.role === 'none') {
      const access = await firstValueFrom(this.api.access());
      this.publicAccess.set(access.publicAccess);
    }
    this.user.set(user);
    return user;
  }

  /** Ends the session and opens the signed-out page; when that fails, the user stays where they are and a toast says so. */
  async signOut(): Promise<void> {
    try {
      await firstValueFrom(this.http.post('/api/auth/logout', null));
    } catch {
      this.toasts.error('Could not sign out. Try again.');
      return;
    }
    this.user.set(null);
    await this.router.navigateByUrl('/signed-out');
  }
}
