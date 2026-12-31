import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { HttpTestingController } from '@angular/common/http/testing';
import { AccessView } from '../core/models';
import { Role, SessionService, SessionUser } from '../core/session.service';
import { pendingRequest } from './http';

/**
 * Signs a user with the role in, for a spec that draws a page without the route guard, which would otherwise load the
 * session. An editor sees every control that changes a record; a viewer and a guest see none. `personId` is the person in the tree
 * the user has said they are, when they have.
 */
export function signInAs(role: Role, personId?: string): void {
  TestBed.inject(SessionService).user.set({ userId: 'u1', userName: role, role, personId });
}

/** A session opened with a shared password, whose browser keeps what the server keeps for an account. */
export const sharedPassword: SessionUser = { userId: null, userName: null, role: 'viewer', sharedPassword: true };

/**
 * Answers one session check for someone with no session. `access` is what differs from an instance that is closed to the
 * public and has no way to sign in.
 */
export async function answerNoSession(http: HttpTestingController, access: Partial<AccessView> = {}): Promise<void> {
  (await pendingRequest(http, '/api/auth/me')).flush(null, { status: 401, statusText: 'Unauthorized' });
  const closed: AccessView = { publicAccess: false, sourceFiles: false, memos: false, sharedPasswords: false, accountSignIn: false };
  (await pendingRequest(http, '/api/access')).flush({ ...closed, ...access });
}

/** Stands in for the sign-in page, with no guard, so that nothing asks again who the user is. */
@Component({ template: '<p>sign-in page</p>' })
export class SignInStandInPage {}
