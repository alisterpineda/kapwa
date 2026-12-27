import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Injectable, computed, inject, signal } from '@angular/core';
import { Router } from '@angular/router';
import { Observable, firstValueFrom, tap } from 'rxjs';
import { ApiService } from './api.service';
import { BrowserLocation } from './browser-location';
import { readBrowserSelf } from './browser-self';
import { ReadsView } from './models';
import { RecordKind } from './record-kinds';
import { Toasts } from './toasts';

/** What a user may do: an admin and an editor read and write, a viewer and a guest read, and `none` waits for an admin. */
export type Role = 'admin' | 'editor' | 'viewer' | 'guest' | 'none';

/** What each role is called on screen. */
export const roleLabels: Record<Role, string> = {
  admin: 'Admin',
  editor: 'Editor',
  viewer: 'Viewer',
  guest: 'Guest',
  none: 'No access',
};

export interface SessionUser {
  /** Null, as the name is, in a session opened with a shared password, which has no user. */
  userId: string | null;
  userName: string | null;
  role: Role;
  /** Whether the session was opened with a shared password. */
  sharedPassword?: boolean;
  /** The ID of the person in the tree the user has said they are; null or absent while they have not. */
  personId?: string | null;
  /** The version of Kapwa the API is running, such as `0.1.0+abc1234`; absent when the API does not say. */
  version?: string;
}

@Injectable({ providedIn: 'root' })
export class SessionService {
  private readonly http = inject(HttpClient);
  private readonly api = inject(ApiService);
  private readonly router = inject(Router);
  private readonly toasts = inject(Toasts);
  private readonly location = inject(BrowserLocation);

  readonly user = signal<SessionUser | null>(null);

  /**
   * Whether there is a shared password to sign in with. It is asked along with `publicAccess`, and only then.
   */
  readonly sharedPasswords = signal(false);

  /** Whether there is an identity provider to sign in with an account. It is asked along with `publicAccess`, and only then. */
  readonly accountSignIn = signal(false);

  /**
   * Whether an admin has opened the tree to read without a role. It is asked only of someone who has no role to read
   * with: someone with no session, or a user whose role is `none`.
   */
  readonly publicAccess = signal(false);

  /** Whether the tree may be read: with a role of guest or above, or by anyone while public access is on. */
  readonly canRead = computed(() => {
    const role = this.user()?.role;
    return role === 'guest' || role === 'viewer' || role === 'editor' || role === 'admin' || this.publicAccess();
  });

  /** Whether records may be added, changed and deleted. */
  readonly canEdit = computed(() => {
    const role = this.user()?.role;
    return role === 'editor' || role === 'admin';
  });

  /**
   * Whether the reader is given all the tree holds, private records, living people and issues included, whatever the
   * access settings are.
   */
  readonly readsAll = computed(() => this.user()?.role === 'viewer' || this.canEdit());

  /** Whether the server gives the reader source files and memos, as it last said. */
  private readonly reads = signal<ReadsView>({ sourceFiles: true, memos: true });

  /**
   * Whether the reader is given records of the kind at all, so that a list of them is worth offering. A viewer, an
   * editor and an admin are given every kind.
   */
  readsKind(kind: RecordKind): boolean {
    if (this.readsAll()) {
      return true;
    }
    switch (kind) {
      case 'files':
        return this.reads().sourceFiles;
      case 'memos':
        return this.reads().memos;
      default:
        return true;
    }
  }

  readonly isAdmin = computed(() => this.user()?.role === 'admin');

  /** Remembers which person in the tree the user has said they are, or with null that they are none, once that is saved. */
  setPerson(personId: string | null): void {
    this.user.update((user) => user && { ...user, personId });
  }

  /** Whether `user` is what the server last answered, with no reason since to doubt it. */
  private known = false;

  /** Whether the server has said who the user is, so that a page can be let open without asking again. */
  get remembered(): boolean {
    return this.known;
  }

  /**
   * Has the next page opened ask the server who the user is, for when the answer may have changed: a request was
   * refused, or the user comes back to the tab, having perhaps signed out in another. While public access is on, a
   * request made after that is not refused, only answered as for the public.
   */
  forget(): void {
    this.known = false;
  }

  /** Asks the server who is signed in and remembers the answer: the user, or null when there is no session. */
  async load(): Promise<SessionUser | null> {
    let user: (SessionUser & ReadsView) | null;
    // Who the reader is, as this browser keeps it. The server answers with it for a shared password's session alone.
    const personId = readBrowserSelf();
    try {
      user = await firstValueFrom(this.http.get<SessionUser & ReadsView>('/api/auth/me', { params: personId ? { personId } : {} }));
    } catch (error) {
      if (!(error instanceof HttpErrorResponse && error.status === 401)) {
        throw error;
      }
      user = null;
    }
    let reads: ReadsView;
    if (!user || user.role === 'none') {
      const access = await firstValueFrom(this.api.access());
      this.publicAccess.set(access.publicAccess);
      this.sharedPasswords.set(access.sharedPasswords);
      this.accountSignIn.set(access.accountSignIn);
      reads = access;
    } else {
      reads = user;
    }
    this.reads.set({ sourceFiles: reads.sourceFiles, memos: reads.memos });
    this.user.set(user);
    this.known = true;
    return user;
  }

  /** Opens a session with a shared password. A refusal, such as for a wrong one, errors and opens none. */
  signInWithPassword(password: string): Observable<void> {
    return this.http.post<void>('/api/auth/shared-password', { password }).pipe(tap(() => this.forget()));
  }

  /**
   * Ends the session and opens the sign-in page, marking the navigation so that the page says the user is signed out; when
   * the session could not be ended, the user stays where they are and a toast says so. When the page cannot be opened, as
   * when a newer build no longer has its file, the browser loads it afresh, so that what the user was reading never stays
   * on the screen.
   */
  async signOut(): Promise<void> {
    try {
      await firstValueFrom(this.http.post('/api/auth/logout', null));
    } catch {
      this.toasts.error('Could not sign out. Try again.');
      return;
    }
    this.user.set(null);
    this.forget();
    try {
      await this.router.navigateByUrl('/sign-in', { info: { signedOut: true } });
    } catch {
      this.location.assign('/sign-in');
    }
  }
}
