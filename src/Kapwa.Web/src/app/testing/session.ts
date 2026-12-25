import { TestBed } from '@angular/core/testing';
import { Role, SessionService } from '../core/session.service';

/**
 * Signs a user with the role in, for a spec that draws a page without the route guard, which would otherwise load the
 * session. An editor sees every control that changes a record; a viewer and a guest see none. `personId` is the person in the tree
 * the user has said they are, when they have.
 */
export function signInAs(role: Role, personId?: string): void {
  TestBed.inject(SessionService).user.set({ userId: 'u1', userName: role, role, personId });
}
